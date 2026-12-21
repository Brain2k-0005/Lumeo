using System.Text;

namespace Lumeo;

/// <summary>What a token is, for colouring.</summary>
internal enum CodeTokenKind { Plain, Keyword, String, Comment, Number, Type, Punctuation, Whitespace }

/// <summary>One token of a snippet. <c>Key</c> is the identity used to follow a token from one snippet to the next; whitespace has none.</summary>
internal sealed record CodeToken(CodeTokenKind Kind, string Text, string? Key = null);

/// <summary>
/// A small language-agnostic tokenizer and a token diff. Lumeo's core ships no syntax highlighter on purpose, so CodeMorph brings its own:
/// it is not a parser, it only has to colour common code plausibly and give the diff stable tokens.
/// </summary>
internal static class CodeMorphEngine
{
    internal const int MaxLines = 400;
    internal const int MaxChars = 20_000;
    // The diff table is (n + 1) * (m + 1) ints; above this many cells tokens in the middle are not matched (they fade instead of move).
    internal const long MaxDiffCells = 4_000_000;

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract","as","async","await","base","bool","break","case","catch","char","class","const","continue","default","delete","do","double",
        "else","enum","export","extends","false","finally","float","for","foreach","from","function","get","if","implements","import","in",
        "int","interface","internal","is","let","long","namespace","new","null","nil","of","out","override","package","private","protected",
        "public","readonly","record","ref","return","sealed","set","static","string","struct","super","switch","this","throw","true","try",
        "typeof","using","var","virtual","void","while","with","yield","def","elif","except","lambda","pass","raise","None","True","False",
        "and","or","not","fn","impl","mut","pub","match","use","mod","trait","where","select","insert","update","into","values","create","table",
        "func","go","defer","chan","range","type","val","fun","object","when","unit","self","end","then","begin","module","require","unless",
    };

    /// <summary>The comment style of a language: <c>"#"</c>, <c>"--"</c> or <c>"//"</c> (also with <c>/* */</c>).</summary>
    private static string LineComment(string? language) => (language ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "python" or "py" or "ruby" or "rb" or "bash" or "sh" or "shell" or "zsh" or "yaml" or "yml" or "toml" or "powershell" or "ps1" or "r" or "perl" or "dockerfile" or "makefile" => "#",
        "sql" or "lua" or "haskell" or "hs" or "ada" => "--",
        _ => "//",
    };

    /// <summary>Normalises line endings and cuts the code to <see cref="MaxChars"/> characters and <see cref="MaxLines"/> lines.</summary>
    internal static string Cap(string? code)
    {
        if (string.IsNullOrEmpty(code)) return string.Empty;
        var s = code.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
        if (s.Length > MaxChars) s = s[..MaxChars];
        var lines = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\n') continue;
            if (++lines >= MaxLines) { s = s[..i]; break; }
        }
        return s.TrimEnd('\n');
    }

    /// <summary>Splits code into lines of tokens (after <see cref="Cap"/>). Concatenating the token texts of a line gives the line back.</summary>
    internal static List<List<CodeToken>> Tokenize(string? code, string? language)
    {
        var src = Cap(code);
        var lines = new List<List<CodeToken>>();
        var lc = LineComment(language);
        var inBlock = false;
        foreach (var line in src.Split('\n'))
        {
            var toks = new List<CodeToken>();
            var i = 0;
            while (i < line.Length)
            {
                var c = line[i];
                if (inBlock)
                {
                    var end = line.IndexOf("*/", i, StringComparison.Ordinal);
                    var stop = end < 0 ? line.Length : end + 2;
                    toks.Add(new CodeToken(CodeTokenKind.Comment, line[i..stop]));
                    if (end >= 0) inBlock = false;
                    i = stop;
                }
                else if (char.IsWhiteSpace(c))
                {
                    var j = i;
                    while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
                    toks.Add(new CodeToken(CodeTokenKind.Whitespace, line[i..j]));
                    i = j;
                }
                else if (string.CompareOrdinal(line, i, lc, 0, lc.Length) == 0)
                {
                    toks.Add(new CodeToken(CodeTokenKind.Comment, line[i..]));
                    i = line.Length;
                }
                else if (lc == "//" && c == '/' && i + 1 < line.Length && line[i + 1] == '*')
                {
                    var end = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    var stop = end < 0 ? line.Length : end + 2;
                    toks.Add(new CodeToken(CodeTokenKind.Comment, line[i..stop]));
                    inBlock = end < 0;
                    i = stop;
                }
                else if (c is '"' or '\'' or '`')
                {
                    var j = i + 1;
                    while (j < line.Length)
                    {
                        if (line[j] == '\\') { j += 2; continue; }
                        if (line[j] == c) { j++; break; }
                        j++;
                    }
                    j = Math.Min(j, line.Length);
                    toks.Add(new CodeToken(CodeTokenKind.String, line[i..j]));
                    i = j;
                }
                else if (char.IsDigit(c))
                {
                    var j = i;
                    while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] == '.' || line[j] == '_')) j++;
                    toks.Add(new CodeToken(CodeTokenKind.Number, line[i..j]));
                    i = j;
                }
                else if (char.IsLetter(c) || c == '_' || c == '$' || c == '@')
                {
                    var j = i + 1;
                    while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] == '_' || line[j] == '$')) j++;
                    var word = line[i..j];
                    var kind = Keywords.Contains(word) ? CodeTokenKind.Keyword
                        : char.IsUpper(word[0]) && word.Length > 1 ? CodeTokenKind.Type
                        : CodeTokenKind.Plain;
                    toks.Add(new CodeToken(kind, word));
                    i = j;
                }
                else
                {
                    toks.Add(new CodeToken(CodeTokenKind.Punctuation, c.ToString()));
                    i++;
                }
            }
            lines.Add(toks);
        }
        return lines;
    }

    /// <summary>
    /// Gives every non-whitespace token of <paramref name="next"/> a key. A token that the longest common subsequence pairs with a token
    /// of <paramref name="previous"/> (same kind and text) takes that token's key, so the page can move it; all others get fresh keys
    /// <c>n{counter}</c> and fade in. Returns the counter to continue from next time. Tokens in <paramref name="previous"/> without a
    /// partner are the removed ones.
    /// </summary>
    internal static int Assign(List<List<CodeToken>> next, List<List<CodeToken>>? previous, int counter)
    {
        var a = Flatten(previous);
        var b = new List<(int Line, int Index, CodeToken Token)>();
        for (var l = 0; l < next.Count; l++)
            for (var t = 0; t < next[l].Count; t++)
                if (next[l][t].Kind != CodeTokenKind.Whitespace) b.Add((l, t, next[l][t]));

        var match = Lcs(a.Select(x => x.Token).ToList(), b.Select(x => x.Token).ToList());
        var keyOf = new string?[b.Count];
        for (var j = 0; j < b.Count; j++)
            if (match[j] >= 0) keyOf[j] = a[match[j]].Token.Key;

        for (var j = 0; j < b.Count; j++)
        {
            var key = keyOf[j] ?? "n" + (++counter).ToString();
            next[b[j].Line][b[j].Index] = b[j].Token with { Key = key };
        }
        return counter;
    }

    private static List<(int Line, int Index, CodeToken Token)> Flatten(List<List<CodeToken>>? lines)
    {
        var list = new List<(int, int, CodeToken)>();
        if (lines is null) return list;
        for (var l = 0; l < lines.Count; l++)
            for (var t = 0; t < lines[l].Count; t++)
                if (lines[l][t].Kind != CodeTokenKind.Whitespace && lines[l][t].Key is not null) list.Add((l, t, lines[l][t]));
        return list;
    }

    /// <summary>For each token of <paramref name="b"/>, the index of its partner in <paramref name="a"/> or -1.</summary>
    internal static int[] Lcs(IReadOnlyList<CodeToken> a, IReadOnlyList<CodeToken> b)
    {
        var result = new int[b.Count];
        Array.Fill(result, -1);
        // Trim the common prefix and suffix: the usual edit touches a small part of the snippet.
        var start = 0;
        while (start < a.Count && start < b.Count && Same(a[start], b[start])) { result[start] = start; start++; }
        var endA = a.Count - 1;
        var endB = b.Count - 1;
        while (endA >= start && endB >= start && Same(a[endA], b[endB])) { result[endB] = endA; endA--; endB--; }
        var n = endA - start + 1;
        var m = endB - start + 1;
        if (n <= 0 || m <= 0) return result;
        if ((long)(n + 1) * (m + 1) > MaxDiffCells) return result;

        var table = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                table[i, j] = Same(a[start + i], b[start + j]) ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);

        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (Same(a[start + x], b[start + y])) { result[start + y] = start + x; x++; y++; }
            else if (table[x + 1, y] >= table[x, y + 1]) x++;
            else y++;
        }
        return result;
    }

    private static bool Same(CodeToken p, CodeToken q) => p.Kind == q.Kind && string.Equals(p.Text, q.Text, StringComparison.Ordinal);

    /// <summary>Parses a highlight spec such as <c>"2-4, 7"</c> into 1-based line numbers within <c>1..lineCount</c>. Bad parts are skipped.</summary>
    internal static HashSet<int> ParseHighlight(string? spec, int lineCount)
    {
        var set = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(spec) || lineCount <= 0) return set;
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = part.IndexOf('-');
            if (dash > 0)
            {
                if (int.TryParse(part[..dash].Trim(), out var from) && int.TryParse(part[(dash + 1)..].Trim(), out var to))
                {
                    if (from > to) (from, to) = (to, from);
                    for (var l = Math.Max(1, from); l <= Math.Min(to, lineCount); l++) set.Add(l);
                }
            }
            else if (int.TryParse(part, out var one) && one >= 1 && one <= lineCount) set.Add(one);
        }
        return set;
    }

    internal static string KindClass(CodeTokenKind kind) => kind switch
    {
        CodeTokenKind.Keyword => "kw",
        CodeTokenKind.String => "str",
        CodeTokenKind.Comment => "com",
        CodeTokenKind.Number => "num",
        CodeTokenKind.Type => "typ",
        CodeTokenKind.Punctuation => "pun",
        _ => "txt",
    };

    /// <summary>The plain text of tokenized lines, for the screen-reader copy and the clipboard.</summary>
    internal static string PlainText(List<List<CodeToken>> lines)
    {
        var sb = new StringBuilder();
        for (var l = 0; l < lines.Count; l++)
        {
            if (l > 0) sb.Append('\n');
            foreach (var t in lines[l]) sb.Append(t.Text);
        }
        return sb.ToString();
    }
}
