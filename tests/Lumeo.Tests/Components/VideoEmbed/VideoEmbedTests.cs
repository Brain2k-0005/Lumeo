using Bunit;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.VideoEmbedTests;

public class VideoEmbedSourceTests
{
    private const string Yt = "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?rel=0";

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ&feature=share")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("http://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=abc")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ")]
    [InlineData("  https://youtu.be/dQw4w9WgXcQ  ")]
    [InlineData("HTTPS://YOUTU.BE/dQw4w9WgXcQ")]
    public void YouTube_Forms_Become_Nocookie_Embed(string src)
    {
        var r = VideoEmbedSource.Parse(src);
        Assert.Equal(VideoEmbedKind.Iframe, r.Kind);
        Assert.Equal(Yt, r.Url);
        Assert.Equal("youtube", r.Provider);
    }

    [Theory]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=90", "start=90")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=90s", "start=90")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=1m30s", "start=90")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=1h2m3s", "start=3723")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ?start=12", "start=12")]
    public void YouTube_Start_Time_Is_Carried(string src, string expected)
    {
        Assert.Contains(expected, VideoEmbedSource.Parse(src).Url);
    }

    [Theory]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=abc")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=-5")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=1x")]
    public void YouTube_Garbage_Start_Time_Is_Dropped(string src)
    {
        Assert.Equal(Yt, VideoEmbedSource.Parse(src).Url);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch")]
    [InlineData("https://www.youtube.com/watch?v=")]
    [InlineData("https://www.youtube.com/watch?v=a\"onload=alert(1)")]
    [InlineData("https://www.youtube.com/embed/ab")]
    [InlineData("https://www.youtube.com/embed/../../evil")]
    [InlineData("https://youtu.be/")]
    public void YouTube_Bad_Ids_Render_Nothing(string src)
    {
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse(src).Kind);
    }

    [Fact]
    public void YouTube_AutoPlay_Adds_Autoplay_And_Mute()
    {
        var url = VideoEmbedSource.Parse("https://youtu.be/dQw4w9WgXcQ", autoPlay: true).Url!;
        Assert.Contains("autoplay=1", url);
        Assert.Contains("mute=1", url);
        Assert.DoesNotContain("autoplay", VideoEmbedSource.Parse("https://youtu.be/dQw4w9WgXcQ").Url);
    }

    [Theory]
    [InlineData("https://vimeo.com/76979871")]
    [InlineData("https://www.vimeo.com/76979871")]
    [InlineData("https://player.vimeo.com/video/76979871")]
    [InlineData("https://vimeo.com/channels/staffpicks/76979871")]
    public void Vimeo_Forms_Become_Player_Embed(string src)
    {
        var r = VideoEmbedSource.Parse(src);
        Assert.Equal(VideoEmbedKind.Iframe, r.Kind);
        Assert.Equal("https://player.vimeo.com/video/76979871", r.Url);
        Assert.Equal("vimeo", r.Provider);
    }

    [Theory]
    [InlineData("https://vimeo.com/76979871/abcdef1234", "?h=abcdef1234")]
    [InlineData("https://vimeo.com/76979871?h=abcdef1234", "?h=abcdef1234")]
    [InlineData("https://player.vimeo.com/video/76979871?h=abcdef1234", "?h=abcdef1234")]
    public void Vimeo_Unlisted_Hash_Is_Kept(string src, string expected)
    {
        Assert.EndsWith(expected, VideoEmbedSource.Parse(src).Url);
    }

    [Fact]
    public void Vimeo_AutoPlay_Adds_Autoplay_And_Muted()
    {
        var url = VideoEmbedSource.Parse("https://vimeo.com/76979871", autoPlay: true).Url!;
        Assert.Contains("autoplay=1", url);
        Assert.Contains("muted=1", url);
    }

    [Theory]
    [InlineData("https://vimeo.com/")]
    [InlineData("https://vimeo.com/someuser")]
    [InlineData("https://player.vimeo.com/video/abc")]
    [InlineData("https://player.vimeo.com/other/123")]
    public void Vimeo_Without_A_Numeric_Id_Renders_Nothing(string src)
    {
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse(src).Kind);
    }

    [Theory]
    [InlineData("https://cdn.example.com/a/clip.mp4")]
    [InlineData("https://cdn.example.com/a/clip.WEBM")]
    [InlineData("https://cdn.example.com/a/clip.ogg")]
    [InlineData("https://cdn.example.com/a/clip.ogv")]
    [InlineData("https://cdn.example.com/a/clip.m4v")]
    [InlineData("https://cdn.example.com/a/clip.mov?token=abc")]
    [InlineData("http://example.com/clip.mp4")]
    public void Video_Files_Use_A_Video_Element(string src)
    {
        var r = VideoEmbedSource.Parse(src);
        Assert.Equal(VideoEmbedKind.Video, r.Kind);
        Assert.StartsWith("http", r.Url);
    }

    [Theory]
    [InlineData("https://player.example.com/v/123")]
    [InlineData("https://embed.example.com/abc")]
    [InlineData("https://example.com/embed/abc")]
    [InlineData("https://example.com/videos/player/abc")]
    [InlineData("https://example.com/stream/abc")]
    [InlineData("https://example.com/hls/master")]
    [InlineData("http://example.com/embed/abc")]
    public void Unknown_Hosts_Without_A_Video_Extension_Render_Nothing(string src)
    {
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse(src).Kind);
        // an empty allow-list changes nothing
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse(src, false, Array.Empty<string>()).Kind);
    }

    [Theory]
    [InlineData("https://player.example.com/v/123", "player.example.com")]
    [InlineData("https://eu.player.example.com/v/123", "player.example.com")]
    [InlineData("https://PLAYER.Example.com/v/123", "player.example.com")]
    [InlineData("https://player.example.com/v/123", "Player.Example.com")]
    [InlineData("https://player.example.com/v/123", "*.example.com")]
    [InlineData("https://example.com/embed/9", "example.com")]
    public void Allow_Listed_Https_Hosts_Become_Embed_Iframes(string src, string allowed)
    {
        var r = VideoEmbedSource.Parse(src, false, new[] { allowed });
        Assert.Equal(VideoEmbedKind.Iframe, r.Kind);
        Assert.Equal("embed", r.Provider);
        Assert.StartsWith("https://", r.Url);
    }

    [Theory]
    [InlineData("https://notexample.com/v/1", "example.com")]
    [InlineData("https://example.com.evil.test/v/1", "example.com")]
    [InlineData("https://evil.test/?u=example.com", "example.com")]
    [InlineData("https://example.com/v/1", "")]
    [InlineData("https://example.com/v/1", "  ")]
    [InlineData("https://example.com/v/1", "com")]
    [InlineData("https://example.com/v/1", "exa mple.com")]
    [InlineData("https://example.com/v/1", "example.com/v")]
    public void Allow_List_Is_A_Strict_Host_Match(string src, string allowed)
    {
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse(src, false, new[] { allowed }).Kind);
    }

    [Fact]
    public void Allow_Listed_Http_Iframes_Are_Rejected_Not_Framed()
    {
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse("http://player.example.com/v/1", false, new[] { "example.com" }).Kind);
    }

    [Fact]
    public void Allow_List_Does_Not_Override_Dangerous_Schemes_Or_Providers()
    {
        var hosts = new[] { "example.com", "youtube.com" };
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse("javascript:alert(1)//example.com", false, hosts).Kind);
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse("data:text/html,example.com", false, hosts).Kind);
        Assert.Equal("youtube", VideoEmbedSource.Parse("https://youtube.com/watch?v=dQw4w9WgXcQ", false, hosts).Provider);
    }

    [Theory]
    [InlineData("http://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("http://youtu.be/dQw4w9WgXcQ")]
    [InlineData("http://vimeo.com/76979871")]
    [InlineData("http://player.vimeo.com/video/76979871")]
    public void Http_Provider_Sources_Become_Https_Embeds(string src)
    {
        var r = VideoEmbedSource.Parse(src);
        Assert.Equal(VideoEmbedKind.Iframe, r.Kind);
        Assert.StartsWith("https://", r.Url);
    }

    [Fact]
    public void A_Video_File_On_An_Allow_Listed_Host_Is_Still_A_Video()
    {
        Assert.Equal(VideoEmbedKind.Video, VideoEmbedSource.Parse("https://example.com/a.mp4", false, new[] { "example.com" }).Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("data:video/mp4;base64,AAAA")]
    [InlineData("file:///c:/clip.mp4")]
    [InlineData("ftp://example.com/clip.mp4")]
    [InlineData("blob:https://example.com/abc")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("//example.com/clip.mp4")]
    [InlineData("/clip.mp4")]
    [InlineData("clip.mp4")]
    [InlineData("not a url")]
    [InlineData("https://user:pass@example.com/clip.mp4")]
    [InlineData("https://")]
    public void Unsafe_Or_Invalid_Sources_Render_Nothing(string? src)
    {
        var r = VideoEmbedSource.Parse(src);
        Assert.Equal(VideoEmbedKind.None, r.Kind);
        Assert.Null(r.Url);
    }

    [Theory]
    [InlineData("https://youtube.com.evil.test/embed/dQw4w9WgXcQ")]
    [InlineData("https://notvimeo.com/76979871")]
    [InlineData("https://evil-youtu.be/dQw4w9WgXcQ")]
    public void Lookalike_Hosts_Are_Not_Treated_As_Platforms(string src)
    {
        Assert.Equal(VideoEmbedKind.None, VideoEmbedSource.Parse(src).Kind);
    }
}

public class VideoEmbedTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public VideoEmbedTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.VideoEmbed> Render(Action<ComponentParameterCollectionBuilder<L.VideoEmbed>> p) => _ctx.Render<L.VideoEmbed>(p);

    [Fact]
    public void YouTube_Renders_Lazy_Iframe_With_Default_Title_And_Referrer_Policy()
    {
        var frame = Render(p => p.Add(x => x.Src, "https://youtu.be/dQw4w9WgXcQ")).Find("iframe");
        Assert.StartsWith("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", frame.GetAttribute("src"));
        Assert.Equal("lazy", frame.GetAttribute("loading"));
        Assert.Equal("Video player", frame.GetAttribute("title"));
        Assert.Equal("strict-origin-when-cross-origin", frame.GetAttribute("referrerpolicy"));
        Assert.True(frame.HasAttribute("allowfullscreen"));
        Assert.False(frame.HasAttribute("sandbox"));
    }

    [Fact]
    public void Title_Overrides_Default()
    {
        Assert.Equal("Product tour", Render(p => p.Add(x => x.Src, "https://vimeo.com/76979871").Add(x => x.Title, "Product tour")).Find("iframe").GetAttribute("title"));
    }

    [Fact]
    public void AllowFullscreen_False_Removes_The_Attribute()
    {
        var frame = Render(p => p.Add(x => x.Src, "https://youtu.be/dQw4w9WgXcQ").Add(x => x.AllowFullscreen, false)).Find("iframe");
        Assert.False(frame.HasAttribute("allowfullscreen"));
    }

    [Fact]
    public void Allow_Attribute_Is_Trimmed_To_Playback_Needs()
    {
        var allow = Render(p => p.Add(x => x.Src, "https://youtu.be/dQw4w9WgXcQ")).Find("iframe").GetAttribute("allow");
        Assert.Equal("autoplay; encrypted-media; picture-in-picture; fullscreen", allow);
        foreach (var dropped in new[] { "clipboard-write", "web-share", "gyroscope", "accelerometer" })
            Assert.DoesNotContain(dropped, allow);
    }

    [Fact]
    public void Fullscreen_Permission_Follows_AllowFullscreen()
    {
        var allow = Render(p => p.Add(x => x.Src, "https://youtu.be/dQw4w9WgXcQ").Add(x => x.AllowFullscreen, false)).Find("iframe").GetAttribute("allow");
        Assert.Equal("autoplay; encrypted-media; picture-in-picture", allow);
    }

    [Fact]
    public void AutoPlay_Adds_Autoplay_Param_To_The_Url()
    {
        var frame = Render(p => p.Add(x => x.Src, "https://youtu.be/dQw4w9WgXcQ").Add(x => x.AutoPlay, true)).Find("iframe");
        Assert.Contains("autoplay=1", frame.GetAttribute("src"));
    }

    [Fact]
    public void Unknown_Host_Renders_Nothing_By_Default()
    {
        var cut = Render(p => p.Add(x => x.Src, "https://player.example.com/embed/1"));
        Assert.Empty(cut.FindAll("iframe"));
        Assert.Empty(cut.FindAll("video"));
    }

    [Fact]
    public void Allow_Listed_Host_Renders_A_Sandboxed_Iframe()
    {
        var frame = Render(p => p
            .Add(x => x.Src, "https://player.example.com/embed/1")
            .Add(x => x.AllowedEmbedHosts, new[] { "example.com" })).Find("iframe");
        Assert.Equal("https://player.example.com/embed/1", frame.GetAttribute("src"));
        var sandbox = frame.GetAttribute("sandbox")!;
        Assert.Equal("allow-scripts allow-same-origin allow-presentation", sandbox);
        Assert.DoesNotContain("top-navigation", sandbox);
        Assert.DoesNotContain("popups", sandbox);
        Assert.DoesNotContain("forms", sandbox);
        Assert.Equal("lazy", frame.GetAttribute("loading"));
        Assert.Equal("strict-origin-when-cross-origin", frame.GetAttribute("referrerpolicy"));
    }

    [Fact]
    public void Allow_Listed_Http_Host_Renders_Nothing()
    {
        var cut = Render(p => p
            .Add(x => x.Src, "http://player.example.com/embed/1")
            .Add(x => x.AllowedEmbedHosts, new[] { "example.com" }));
        Assert.Empty(cut.FindAll("iframe"));
    }

    [Fact]
    public void Http_Youtube_Source_Frames_The_Https_Embed()
    {
        Assert.StartsWith("https://www.youtube-nocookie.com/embed/", Render(p => p.Add(x => x.Src, "http://youtu.be/dQw4w9WgXcQ")).Find("iframe").GetAttribute("src"));
    }

    [Fact]
    public void Direct_File_Renders_Video_With_Controls_And_No_Autoplay_By_Default()
    {
        var video = Render(p => p.Add(x => x.Src, "https://cdn.example.com/a.mp4")).Find("video");
        Assert.Equal("https://cdn.example.com/a.mp4", video.GetAttribute("src"));
        Assert.True(video.HasAttribute("controls"));
        Assert.True(video.HasAttribute("playsinline"));
        Assert.False(video.HasAttribute("autoplay"));
        Assert.False(video.HasAttribute("muted"));
    }

    [Fact]
    public void Direct_File_AutoPlay_Is_Muted_And_Inline()
    {
        var video = Render(p => p.Add(x => x.Src, "https://cdn.example.com/a.mp4").Add(x => x.AutoPlay, true)).Find("video");
        Assert.True(video.HasAttribute("autoplay"));
        Assert.True(video.HasAttribute("muted"));
        Assert.True(video.HasAttribute("playsinline"));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("https://unknown.example.test/watch/42")]
    [InlineData("")]
    [InlineData(null)]
    public void Unsafe_Src_Renders_Empty_Frame_Only(string? src)
    {
        var cut = Render(p => p.Add(x => x.Src, src));
        Assert.Empty(cut.FindAll("iframe"));
        Assert.Empty(cut.FindAll("video"));
        Assert.Equal("none", cut.Find("[data-slot='video-embed']").GetAttribute("data-kind"));
        Assert.DoesNotContain("javascript", cut.Markup);
    }

    [Theory]
    [InlineData("16/9", "aspect-ratio: 16 / 9")]
    [InlineData("4/3", "aspect-ratio: 4 / 3")]
    [InlineData("1", "aspect-ratio: 1")]
    [InlineData("2.39/1", "aspect-ratio: 2.39 / 1")]
    [InlineData("auto; background:red", "aspect-ratio: 16 / 9")]
    [InlineData("0/0", "aspect-ratio: 16 / 9")]
    [InlineData("", "aspect-ratio: 16 / 9")]
    public void AspectRatio_Is_Validated(string ratio, string expected)
    {
        var root = Render(p => p.Add(x => x.Src, "https://youtu.be/dQw4w9WgXcQ").Add(x => x.AspectRatio, ratio)).Find("[data-slot='video-embed']");
        Assert.Equal(expected, root.GetAttribute("style"));
    }

    [Fact]
    public void Class_And_Style_Merge_On_The_Wrapper()
    {
        var root = Render(p => p
            .Add(x => x.Src, "https://youtu.be/dQw4w9WgXcQ")
            .Add(x => x.Class, "rounded-xl")
            .AddUnmatched("style", "max-width: 40rem")).Find("[data-slot='video-embed']");
        Assert.Contains("rounded-xl", root.ClassName);
        Assert.Contains("w-full", root.ClassName);
        Assert.Equal("aspect-ratio: 16 / 9; max-width: 40rem", root.GetAttribute("style"));
    }
}
