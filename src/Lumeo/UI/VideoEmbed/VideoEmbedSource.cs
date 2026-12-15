using System.Text.RegularExpressions;

namespace Lumeo;

/// <summary>
/// Turns a caller-supplied address into something <see cref="VideoEmbed"/> may render. Only absolute
/// <c>http</c>/<c>https</c> URLs without credentials are accepted, so <c>javascript:</c>, <c>data:</c>,
/// <c>file:</c>, protocol-relative and relative values all resolve to <see cref="VideoEmbedKind.None"/>.
/// <para>Rules, first match wins: YouTube (<c>watch?v=</c>, <c>youtu.be/</c>, <c>/embed/</c>, <c>/shorts/</c>, <c>/live/</c>, youtube-nocookie)
/// becomes a <c>youtube-nocookie.com/embed/ID</c> iframe and Vimeo (<c>vimeo.com/ID</c>, <c>player.vimeo.com/video/ID</c>) a
/// <c>player.vimeo.com/video/ID</c> iframe (always https, even for an http source); a path ending in a video file extension
/// (mp4, webm, ogg, ogv, m4v, mov) becomes a <c>&lt;video&gt;</c>; an https address on an opted-in host (exact or subdomain)
/// becomes an iframe the component sandboxes; everything else renders nothing. Unknown hosts are never framed by default.</para>
/// </summary>
internal static class VideoEmbedSource
{
    private static readonly Regex YouTubeId = new(@"^[A-Za-z0-9_-]{6,20}$", RegexOptions.Compiled);
    private static readonly Regex VimeoId = new(@"^\d{1,12}$", RegexOptions.Compiled);
    private static readonly Regex VimeoHash = new(@"^[0-9a-fA-F]{6,20}$", RegexOptions.Compiled);
    private static readonly Regex AllowedHostShape = new(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$", RegexOptions.Compiled);
    private static readonly Regex FileExt = new(@"\.(?:mp4|webm|ogg|ogv|m4v|mov)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex StartTime = new(@"^(?:(?<s>\d{1,6})s?|(?:(?<h>\d{1,3})h)?(?:(?<m>\d{1,4})m)?(?:(?<s2>\d{1,6})s)?)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static VideoEmbedResult Parse(string? src, bool autoPlay = false, IReadOnlyCollection<string>? allowedHosts = null)
    {
        if (string.IsNullOrWhiteSpace(src)) return VideoEmbedResult.None;
        if (!Uri.TryCreate(src.Trim(), UriKind.Absolute, out var uri)) return VideoEmbedResult.None;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return VideoEmbedResult.None;
        if (!string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrEmpty(uri.Host)) return VideoEmbedResult.None;

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var query = ParseQuery(uri.Query);

        // YouTube
        string? youtubeId = null;
        if (host == "youtu.be")
        {
            youtubeId = segments.Length > 0 ? segments[0] : null;
        }
        else if (host is "youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtube-nocookie.com")
        {
            if (segments.Length >= 2 && segments[0] is "embed" or "shorts" or "live" or "v")
                youtubeId = segments[1];
            else if (segments.Length == 1 && segments[0] == "watch")
                query.TryGetValue("v", out youtubeId);
        }
        // A known YouTube host with an unrecognised path is not a video address; never fall through to <video>.
        if (youtubeId is null && host is "youtu.be" or "youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtube-nocookie.com")
            return VideoEmbedResult.None;
        if (youtubeId is not null)
        {
            if (!YouTubeId.IsMatch(youtubeId)) return VideoEmbedResult.None;
            var q = new List<string>();
            var start = ReadStart(query);
            if (start > 0) q.Add($"start={start}");
            q.Add("rel=0");
            if (autoPlay) { q.Add("autoplay=1"); q.Add("mute=1"); q.Add("playsinline=1"); }
            return new VideoEmbedResult(VideoEmbedKind.Iframe, $"https://www.youtube-nocookie.com/embed/{youtubeId}?{string.Join("&", q)}", "youtube");
        }

        // Vimeo
        string? vimeoId = null, vimeoHash = null;
        if (host == "player.vimeo.com" && segments.Length >= 2 && segments[0] == "video")
            vimeoId = segments[1];
        else if (host == "vimeo.com" && segments.Length >= 1)
        {
            // /123, /123/abcdef (unlisted), /channels/name/123, /groups/name/videos/123
            var idx = Array.FindIndex(segments, s => VimeoId.IsMatch(s));
            if (idx >= 0 && (idx == 0 || segments[0] is "channels" or "groups" or "album" or "showcase"))
            {
                vimeoId = segments[idx];
                if (idx + 1 < segments.Length && VimeoHash.IsMatch(segments[idx + 1])) vimeoHash = segments[idx + 1];
            }
        }
        if (host is "vimeo.com" or "player.vimeo.com")
        {
            if (vimeoId is null || !VimeoId.IsMatch(vimeoId)) return VideoEmbedResult.None;
            if (vimeoHash is null && query.TryGetValue("h", out var h) && VimeoHash.IsMatch(h)) vimeoHash = h;
            var q = new List<string>();
            if (vimeoHash is not null) q.Add($"h={vimeoHash}");
            if (autoPlay) { q.Add("autoplay=1"); q.Add("muted=1"); q.Add("playsinline=1"); }
            return new VideoEmbedResult(VideoEmbedKind.Iframe, $"https://player.vimeo.com/video/{vimeoId}" + (q.Count > 0 ? "?" + string.Join("&", q) : ""), "vimeo");
        }

        // Direct video file on any host -> <video>. Unknown hosts are never framed by default.
        if (FileExt.IsMatch(uri.AbsolutePath))
            return new VideoEmbedResult(VideoEmbedKind.Video, uri.AbsoluteUri, "file");

        // Opt-in: other embed providers, https only, always sandboxed by the component.
        if (uri.Scheme == Uri.UriSchemeHttps && IsAllowedHost(uri.Host, allowedHosts))
            return new VideoEmbedResult(VideoEmbedKind.Iframe, uri.AbsoluteUri, "embed");

        return VideoEmbedResult.None;
    }

    private static bool IsAllowedHost(string host, IReadOnlyCollection<string>? allowedHosts)
    {
        if (allowedHosts is null || allowedHosts.Count == 0) return false;
        host = host.ToLowerInvariant().TrimEnd('.');
        foreach (var raw in allowedHosts)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var allowed = raw.Trim().ToLowerInvariant().TrimEnd('.');
            if (allowed.StartsWith("*.")) allowed = allowed[2..];
            if (allowed.Length == 0 || !AllowedHostShape.IsMatch(allowed)) continue;
            if (host == allowed || host.EndsWith("." + allowed, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = part.IndexOf('=');
            if (i <= 0) continue;
            d.TryAdd(Uri.UnescapeDataString(part[..i]), Uri.UnescapeDataString(part[(i + 1)..]));
        }
        return d;
    }

    // t=90, t=90s, t=1h2m3s, start=90 -> seconds; anything else -> 0.
    private static int ReadStart(Dictionary<string, string> query)
    {
        if (!query.TryGetValue("start", out var raw) && !query.TryGetValue("t", out raw)) return 0;
        var m = StartTime.Match(raw.Trim());
        if (!m.Success || raw.Trim().Length == 0) return 0;
        long total;
        if (m.Groups["s"].Success) total = long.Parse(m.Groups["s"].Value);
        else
        {
            total = (m.Groups["h"].Success ? long.Parse(m.Groups["h"].Value) * 3600 : 0)
                  + (m.Groups["m"].Success ? long.Parse(m.Groups["m"].Value) * 60 : 0)
                  + (m.Groups["s2"].Success ? long.Parse(m.Groups["s2"].Value) : 0);
        }
        return (int)Math.Clamp(total, 0, 360000);
    }
}

internal enum VideoEmbedKind { None, Iframe, Video }

internal readonly record struct VideoEmbedResult(VideoEmbedKind Kind, string? Url, string? Provider)
{
    public static VideoEmbedResult None => new(VideoEmbedKind.None, null, null);
}
