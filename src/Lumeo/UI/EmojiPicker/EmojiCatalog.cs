using System.Reflection;
using System.Text;

namespace Lumeo;

/// <summary>One emoji of the built-in catalog.</summary>
internal sealed record EmojiEntry(string Emoji, string Name, string[] Keywords, bool SupportsSkinTone)
{
    internal string NameLower { get; } = Name.ToLowerInvariant();
}

/// <summary>A group of emoji (smileys, flags, ...). <see cref="Id"/> is one of <see cref="EmojiCatalog.CategoryIds"/>.</summary>
internal sealed record EmojiCategory(string Id, IReadOnlyList<EmojiEntry> Items);

/// <summary>
/// The emoji set behind <see cref="EmojiPicker"/>: the fully-qualified emoji of Unicode's public emoji list
/// (up to Emoji 15.1, country flags included, subdivision flags excluded) with their English CLDR names and
/// keywords. The data is one ~100 KB UTF-8 literal (<c>EmojiCatalog.Data.cs</c>, produced by
/// <c>tools/emoji-data/generate.mjs</c>; a plain source file, so it travels with the component when the CLI
/// copies it) and is parsed once, on first use, so apps that never open a picker pay nothing.
/// </summary>
internal static partial class EmojiCatalog
{
    internal static readonly string[] CategoryIds =
        { "smileys", "people", "nature", "food", "travel", "activities", "objects", "symbols", "flags" };

    private const int FirstToneModifier = 0x1F3FB;
    private const int LastToneModifier = 0x1F3FF;
    private const char VariationSelector16 = '️';

    private static readonly Lazy<Data> _data = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    internal static IReadOnlyList<EmojiCategory> Categories => _data.Value.Categories;

    internal static int Count => _data.Value.All.Count;

    /// <summary>The catalog entry for an emoji, ignoring variation selectors and a skin tone; null when unknown.</summary>
    internal static EmojiEntry? Find(string emoji)
    {
        if (string.IsNullOrEmpty(emoji)) return null;
        return _data.Value.ByKey.TryGetValue(NormalizeKey(emoji), out var e) ? e : null;
    }

    /// <summary>Skin tone (1 light .. 5 dark) carried by an emoji string, or 0 when it has none.</summary>
    internal static int ToneOf(string emoji)
    {
        foreach (var r in emoji.EnumerateRunes())
            if (IsToneModifier(r.Value)) return r.Value - FirstToneModifier + 1;
        return 0;
    }

    /// <summary>
    /// The emoji with the given skin tone (1..5) applied, or the emoji unchanged when tone is 0 or the emoji has no
    /// tone variants. The modifier follows the first code point, which is how every tone-capable emoji of the
    /// catalog is built (the generator verifies all five variants exist).
    /// </summary>
    internal static string ApplyTone(EmojiEntry entry, int tone)
    {
        if (tone < 1 || tone > 5 || !entry.SupportsSkinTone) return entry.Emoji;
        var first = Rune.GetRuneAt(entry.Emoji, 0);
        var rest = entry.Emoji.AsSpan(first.Utf16SequenceLength);
        if (rest.Length > 0 && rest[0] == VariationSelector16) rest = rest[1..];
        return string.Concat(first.ToString(), char.ConvertFromUtf32(FirstToneModifier + tone - 1), rest.ToString());
    }

    /// <summary>
    /// Entries matching every whitespace separated token of <paramref name="query"/> against the English name and
    /// keywords, best matches first (name word prefix, name substring, exact keyword, keyword substring).
    /// </summary>
    internal static IReadOnlyList<EmojiEntry> Search(string query, int limit)
    {
        var tokens = (query ?? "").Trim().ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return Array.Empty<EmojiEntry>();

        var scored = new List<(EmojiEntry Entry, int Score, int Order)>();
        var order = 0;
        foreach (var e in _data.Value.All)
        {
            var total = 0;
            var ok = true;
            foreach (var t in tokens)
            {
                var s = ScoreToken(e, t);
                if (s < 0) { ok = false; break; }
                total += s;
            }
            if (ok) scored.Add((e, total, order));
            order++;
        }

        return scored.OrderBy(x => x.Score).ThenBy(x => x.Order).Take(limit).Select(x => x.Entry).ToList();
    }

    private static int ScoreToken(EmojiEntry e, string token)
    {
        var name = e.NameLower;
        if (name == token) return 0;
        if (name.StartsWith(token, StringComparison.Ordinal) || name.Contains(" " + token, StringComparison.Ordinal)) return 1;
        if (name.Contains(token, StringComparison.Ordinal)) return 2;
        var best = -1;
        foreach (var k in e.Keywords)
        {
            if (k == token) return 3;
            if (best < 0 && k.Contains(token, StringComparison.Ordinal)) best = 4;
        }
        return best;
    }

    private static bool IsToneModifier(int cp) => cp >= FirstToneModifier && cp <= LastToneModifier;

    // Lookup key: no variation selectors, no skin tone modifiers.
    private static string NormalizeKey(string emoji)
    {
        var sb = new StringBuilder(emoji.Length);
        foreach (var r in emoji.EnumerateRunes())
        {
            if (r.Value == VariationSelector16 || IsToneModifier(r.Value)) continue;
            sb.Append(r.ToString());
        }
        return sb.ToString();
    }

    private sealed record Data(IReadOnlyList<EmojiCategory> Categories, IReadOnlyList<EmojiEntry> All, Dictionary<string, EmojiEntry> ByKey);

    private static Data Load()
    {
        using var reader = new StringReader(Encoding.UTF8.GetString(RawUtf8));

        var categories = new List<EmojiCategory>();
        var all = new List<EmojiEntry>();
        var byKey = new Dictionary<string, EmojiEntry>(StringComparer.Ordinal);
        string? currentId = null;
        var current = new List<EmojiEntry>();

        void Flush()
        {
            if (currentId is not null && current.Count > 0) categories.Add(new EmojiCategory(currentId, current.ToArray()));
            current = new List<EmojiEntry>();
        }

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0) continue;
            if (line[0] == '@') { Flush(); currentId = line[1..]; continue; }

            var f = line.Split('\t');
            if (f.Length < 3) continue;
            var keywords = f[2].Length == 0 ? Array.Empty<string>() : f[2].Split('|');
            var entry = new EmojiEntry(f[0], f[1], keywords, f.Length > 3 && f[3] == "s");
            current.Add(entry);
            all.Add(entry);
            byKey[NormalizeKey(entry.Emoji)] = entry;
        }
        Flush();

        return new Data(categories, all, byKey);
    }
}
