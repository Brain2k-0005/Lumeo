using System.Globalization;
using System.Text;

namespace Lumeo;

/// <summary>
/// Word-level diff behind <see cref="RewriteDiff"/>. Text is split into tokens (words, whitespace runs,
/// single punctuation or symbol characters), the tokens are diffed with the same Myers routine
/// <see cref="DiffViewer"/> uses for lines, and changes that touch each other (or are separated only by
/// white space) are grouped into one replacement.
/// </summary>
internal static class RewriteDiffEngine
{
    /// <summary>Above this many tokens on either side the diff is not attempted: the whole text becomes one change.</summary>
    internal const int MaxTokens = 5000;

    /// <summary>One run of the result. For unchanged text <see cref="Original"/> equals <see cref="Suggestion"/>.</summary>
    internal readonly record struct Part(string Original, string Suggestion, bool IsChange);

    /// <summary>Splits text into words, white-space runs and single punctuation characters. Joining the tokens gives the text back.</summary>
    internal static List<string> Tokenize(string? text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(text)) return tokens;

        var i = 0;
        while (i < text.Length)
        {
            var start = i;
            Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var len);
            i += len;

            if (Rune.IsWhiteSpace(rune))
            {
                while (i < text.Length)
                {
                    Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out var l);
                    if (!Rune.IsWhiteSpace(r)) break;
                    i += l;
                }
            }
            else if (IsWordRune(rune))
            {
                while (i < text.Length)
                {
                    Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out var l);
                    if (IsWordRune(r) || r.Value == 0x200D)
                    {
                        i += l;
                    }
                    else if (IsApostrophe(r) && i + l < text.Length)
                    {
                        Rune.DecodeFromUtf16(text.AsSpan(i + l), out var after, out var al);
                        if (!IsWordRune(after)) break;
                        i += l + al; // don't, l'été, ana’s
                    }
                    else break;
                }
            }
            else
            {
                // A single symbol; combining marks, variation selectors, skin tones, joined emoji and flags stay with it.
                if (rune.Value is >= 0x1F1E6 and <= 0x1F1FF && i < text.Length)
                {
                    Rune.DecodeFromUtf16(text.AsSpan(i), out var second, out var sl);
                    if (second.Value is >= 0x1F1E6 and <= 0x1F1FF) i += sl;
                }
                while (i < text.Length)
                {
                    Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out var l);
                    if (IsMark(r) || r.Value is >= 0x1F3FB and <= 0x1F3FF) i += l;
                    else if (r.Value == 0x200D)
                    {
                        i += l;
                        if (i < text.Length)
                        {
                            Rune.DecodeFromUtf16(text.AsSpan(i), out _, out var jl);
                            i += jl;
                        }
                    }
                    else break;
                }
            }

            tokens.Add(text.Substring(start, i - start));
        }
        return tokens;
    }

    /// <summary>
    /// Diffs the two texts. The parts, concatenated by <see cref="Part.Original"/>, give the original;
    /// concatenated by <see cref="Part.Suggestion"/>, the suggestion. Identical texts give one unchanged part,
    /// two empty texts give none.
    /// </summary>
    internal static List<Part> Diff(string? original, string? suggestion, int maxTokens = MaxTokens)
    {
        original ??= "";
        suggestion ??= "";
        var parts = new List<Part>();
        if (original.Length == 0 && suggestion.Length == 0) return parts;
        if (string.Equals(original, suggestion, StringComparison.Ordinal))
        {
            parts.Add(new Part(original, original, false));
            return parts;
        }

        var a = Tokenize(original);
        var b = Tokenize(suggestion);
        if (a.Count > maxTokens || b.Count > maxTokens)
        {
            parts.Add(new Part(original, suggestion, true));
            return parts;
        }

        var lines = DiffAlgorithm.Diff(a.ToArray(), b.ToArray());
        var equal = new StringBuilder();
        var removed = new StringBuilder();
        var added = new StringBuilder();

        void FlushChange()
        {
            if (removed.Length == 0 && added.Length == 0) return;
            parts.Add(new Part(removed.ToString(), added.ToString(), true));
            removed.Clear();
            added.Clear();
        }
        void FlushEqual()
        {
            if (equal.Length == 0) return;
            var text = equal.ToString();
            parts.Add(new Part(text, text, false));
            equal.Clear();
        }

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case DiffViewer.DiffLineKind.Unchanged:
                    FlushChange();
                    equal.Append(line.Text);
                    break;
                case DiffViewer.DiffLineKind.Removed:
                    FlushEqual();
                    removed.Append(line.Text);
                    break;
                default:
                    FlushEqual();
                    added.Append(line.Text);
                    break;
            }
        }
        FlushChange();
        FlushEqual();

        return MergeAcrossWhitespace(parts);
    }

    // "a b" -> "c d" diffs as two replacements with a shared space between them; one replacement reads better.
    private static List<Part> MergeAcrossWhitespace(List<Part> parts)
    {
        var result = new List<Part>(parts.Count);
        foreach (var part in parts)
        {
            var n = result.Count;
            if (part.IsChange && n >= 2
                && result[n - 1] is { IsChange: false } gap && string.IsNullOrWhiteSpace(gap.Original)
                && result[n - 2] is { IsChange: true } previous)
            {
                result.RemoveRange(n - 2, 2);
                result.Add(new Part(
                    previous.Original + gap.Original + part.Original,
                    previous.Suggestion + gap.Suggestion + part.Suggestion,
                    true));
            }
            else result.Add(part);
        }
        return result;
    }

    private static bool IsWordRune(Rune r) => Rune.IsLetterOrDigit(r) || r.Value == '_' || IsMark(r);

    private static bool IsApostrophe(Rune r) => r.Value is '\'' or 0x2019;

    private static bool IsMark(Rune r) => Rune.GetUnicodeCategory(r) is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
}
