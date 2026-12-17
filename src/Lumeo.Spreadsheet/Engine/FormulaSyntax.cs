using System.Globalization;

namespace Lumeo.SpreadsheetEngine;

internal sealed class FormulaSyntaxException : Exception
{
    public FormulaSyntaxException(string message) : base(message) { }
}

/// <summary>A parsed cell or range reference, with its optional sheet prefix and <c>$</c> markers. Rows and columns are 0-based.</summary>
internal sealed class RefData
{
    public string? Sheet;
    public int Row1, Col1, Row2, Col2;
    public bool AbsRow1, AbsCol1, AbsRow2, AbsCol2;
    public bool IsRange;

    public RefData Clone() => (RefData)MemberwiseClone();

    /// <summary>Puts the corners in top-left / bottom-right order, keeping each corner's <c>$</c> markers with its coordinate.</summary>
    public void Normalize()
    {
        if (Row1 > Row2) { (Row1, Row2) = (Row2, Row1); (AbsRow1, AbsRow2) = (AbsRow2, AbsRow1); }
        if (Col1 > Col2) { (Col1, Col2) = (Col2, Col1); (AbsCol1, AbsCol2) = (AbsCol2, AbsCol1); }
    }

    private static string CellText(int row, int col, bool absRow, bool absCol) =>
        (absCol ? "$" : "") + CellAddress.ColumnName(col) + (absRow ? "$" : "") + (row + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The reference as it is written in a formula.</summary>
    public string ToText()
    {
        var prefix = Sheet is null ? "" : CellAddress.QuoteSheetName(Sheet) + "!";
        return IsRange
            ? prefix + CellText(Row1, Col1, AbsRow1, AbsCol1) + ":" + CellText(Row2, Col2, AbsRow2, AbsCol2)
            : prefix + CellText(Row1, Col1, AbsRow1, AbsCol1);
    }
}

internal enum TokenKind
{
    Number, String, Error, Ref, Name, Func,
    Plus, Minus, Star, Slash, Caret, Amp, Eq, Ne, Lt, Gt, Le, Ge, Percent,
    LParen, RParen, Comma, End,
}

internal readonly struct Token
{
    public TokenKind Kind { get; init; }
    public int Start { get; init; }
    public int End { get; init; }
    public string? Text { get; init; }
    public double Number { get; init; }
    public RefData? Ref { get; init; }
}

internal static class FormulaLexer
{
    /// <summary>Tokenizes a formula. A leading <c>=</c> is skipped. Positions index into <paramref name="s"/>.</summary>
    public static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        var i = 0;
        if (s.Length > 0 && s[0] == '=') i = 1;
        while (true)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i >= s.Length) { tokens.Add(new Token { Kind = TokenKind.End, Start = s.Length, End = s.Length }); return tokens; }
            var c = s[i];
            var start = i;

            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
            {
                var j = i;
                while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
                if (j < s.Length && s[j] == '.')
                {
                    j++;
                    while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
                }
                if (j < s.Length && (s[j] == 'e' || s[j] == 'E'))
                {
                    var k = j + 1;
                    if (k < s.Length && (s[k] == '+' || s[k] == '-')) k++;
                    if (k < s.Length && char.IsAsciiDigit(s[k]))
                    {
                        while (k < s.Length && char.IsAsciiDigit(s[k])) k++;
                        j = k;
                    }
                }
                if (!double.TryParse(s.AsSpan(i, j - i), NumberStyles.Float, CultureInfo.InvariantCulture, out var num) || !double.IsFinite(num))
                    throw new FormulaSyntaxException("Bad number");
                tokens.Add(new Token { Kind = TokenKind.Number, Start = start, End = j, Number = num });
                i = j;
                continue;
            }

            switch (c)
            {
                case '"':
                {
                    var sb = new System.Text.StringBuilder();
                    var j = i + 1;
                    var closed = false;
                    while (j < s.Length)
                    {
                        if (s[j] == '"')
                        {
                            if (j + 1 < s.Length && s[j + 1] == '"') { sb.Append('"'); j += 2; continue; }
                            closed = true; j++; break;
                        }
                        sb.Append(s[j]); j++;
                    }
                    if (!closed) throw new FormulaSyntaxException("Unterminated string");
                    tokens.Add(new Token { Kind = TokenKind.String, Start = start, End = j, Text = sb.ToString() });
                    i = j;
                    continue;
                }
                case '#':
                {
                    var matched = false;
                    foreach (var code in SheetErrors.AllCodes)
                    {
                        if (string.Compare(s, i, code, 0, code.Length, StringComparison.OrdinalIgnoreCase) == 0 && i + code.Length <= s.Length)
                        {
                            tokens.Add(new Token { Kind = TokenKind.Error, Start = start, End = i + code.Length, Text = code });
                            i += code.Length;
                            matched = true;
                            break;
                        }
                    }
                    if (!matched) throw new FormulaSyntaxException("Unknown error literal");
                    continue;
                }
                case '+': Add(TokenKind.Plus); continue;
                case '-': Add(TokenKind.Minus); continue;
                case '*': Add(TokenKind.Star); continue;
                case '/': Add(TokenKind.Slash); continue;
                case '^': Add(TokenKind.Caret); continue;
                case '&': Add(TokenKind.Amp); continue;
                case '%': Add(TokenKind.Percent); continue;
                case '(': Add(TokenKind.LParen); continue;
                case ')': Add(TokenKind.RParen); continue;
                case ',': Add(TokenKind.Comma); continue;
                case '=': Add(TokenKind.Eq); continue;
                case '<':
                    if (i + 1 < s.Length && s[i + 1] == '=') { tokens.Add(new Token { Kind = TokenKind.Le, Start = i, End = i + 2 }); i += 2; }
                    else if (i + 1 < s.Length && s[i + 1] == '>') { tokens.Add(new Token { Kind = TokenKind.Ne, Start = i, End = i + 2 }); i += 2; }
                    else Add(TokenKind.Lt);
                    continue;
                case '>':
                    if (i + 1 < s.Length && s[i + 1] == '=') { tokens.Add(new Token { Kind = TokenKind.Ge, Start = i, End = i + 2 }); i += 2; }
                    else Add(TokenKind.Gt);
                    continue;
            }

            if (c == '\'')
            {
                // Quoted sheet name: 'Q1 sales'!B5 (quotes doubled inside the name).
                var sb = new System.Text.StringBuilder();
                var j = i + 1;
                var closed = false;
                while (j < s.Length)
                {
                    if (s[j] == '\'')
                    {
                        if (j + 1 < s.Length && s[j + 1] == '\'') { sb.Append('\''); j += 2; continue; }
                        closed = true; j++; break;
                    }
                    sb.Append(s[j]); j++;
                }
                if (!closed || j >= s.Length || s[j] != '!') throw new FormulaSyntaxException("Bad sheet name");
                i = AddRef(tokens, s, start, sb.ToString(), j + 1);
                continue;
            }

            if (c == '$')
            {
                i = AddRef(tokens, s, start, null, i);
                continue;
            }

            if (CellAddress.IsIdentStart(c))
            {
                var j = i;
                while (j < s.Length && CellAddress.IsIdentChar(s[j])) j++;
                if (j < s.Length && s[j] == '!')
                {
                    i = AddRef(tokens, s, start, s.Substring(i, j - i), j + 1);
                    continue;
                }
                if (j < s.Length && s[j] == '(')
                {
                    tokens.Add(new Token { Kind = TokenKind.Func, Start = start, End = j, Text = s.Substring(i, j - i) });
                    i = j;
                    continue;
                }
                if (CellAddress.TryScanCell(s, i, out var cellEnd, out _, out _, out _, out _) && cellEnd >= j) // cellEnd > j only for a $ row marker, as in B$2
                {
                    i = AddRef(tokens, s, start, null, i);
                    continue;
                }
                tokens.Add(new Token { Kind = TokenKind.Name, Start = start, End = j, Text = s.Substring(i, j - i) });
                i = j;
                continue;
            }

            throw new FormulaSyntaxException("Unexpected character '" + c + "'");

            void Add(TokenKind k)
            {
                tokens.Add(new Token { Kind = k, Start = i, End = i + 1 });
                i++;
            }
        }
    }

    private static int AddRef(List<Token> tokens, string s, int tokenStart, string? sheet, int cellPos)
    {
        if (!CellAddress.TryScanCell(s, cellPos, out var end, out var row, out var col, out var absRow, out var absCol))
            throw new FormulaSyntaxException("Bad reference");
        var data = new RefData { Sheet = sheet, Row1 = row, Col1 = col, AbsRow1 = absRow, AbsCol1 = absCol, Row2 = row, Col2 = col, AbsRow2 = absRow, AbsCol2 = absCol };
        if (end < s.Length && s[end] == ':')
        {
            if (!CellAddress.TryScanCell(s, end + 1, out var end2, out var row2, out var col2, out var absRow2, out var absCol2))
                throw new FormulaSyntaxException("Bad range");
            data.IsRange = true;
            data.Row2 = row2; data.Col2 = col2; data.AbsRow2 = absRow2; data.AbsCol2 = absCol2;
            end = end2;
        }
        tokens.Add(new Token { Kind = TokenKind.Ref, Start = tokenStart, End = end, Ref = data });
        return end;
    }
}

// ----- AST -----

internal abstract class Node { }

internal sealed class NumberNode : Node { public readonly double Value; public NumberNode(double v) { Value = v; } }
internal sealed class TextNode : Node { public readonly string Value; public TextNode(string v) { Value = v; } }
internal sealed class BoolNode : Node { public readonly bool Value; public BoolNode(bool v) { Value = v; } }
internal sealed class ErrorNode : Node { public readonly SheetError Error; public ErrorNode(SheetError e) { Error = e; } }
internal sealed class MissingNode : Node { public static readonly MissingNode Instance = new(); }
internal sealed class NameNode : Node { public readonly string Name; public NameNode(string n) { Name = n; } }
internal sealed class RefNode : Node { public readonly RefData Ref; public RefNode(RefData r) { Ref = r; } }
internal sealed class UnaryNode : Node { public readonly bool Negate; public readonly Node Operand; public UnaryNode(bool negate, Node operand) { Negate = negate; Operand = operand; } }
internal sealed class PercentNode : Node { public readonly Node Operand; public PercentNode(Node o) { Operand = o; } }

internal enum BinOp { Add, Sub, Mul, Div, Pow, Concat, Eq, Ne, Lt, Gt, Le, Ge }

internal sealed class BinaryNode : Node
{
    public readonly BinOp Op; public readonly Node Left; public readonly Node Right;
    public BinaryNode(BinOp op, Node l, Node r) { Op = op; Left = l; Right = r; }
}

internal sealed class FuncNode : Node
{
    public readonly string Name; public readonly Node[] Args;
    public FuncNode(string name, Node[] args) { Name = name; Args = args; }
}

/// <summary>
/// Recursive-descent parser with Excel's precedence, loosest first: comparisons, <c>&amp;</c>, <c>+ -</c>,
/// <c>* /</c>, <c>^</c> (left-associative), unary <c>- +</c>, postfix <c>%</c>. The range operator <c>:</c>
/// is part of the reference token.
/// </summary>
internal sealed class FormulaParser
{
    private const int MaxDepth = 256;

    /// <summary>Excel's formula length limit. Longer text is refused before it is tokenized.</summary>
    public const int MaxFormulaLength = 8192;
    private readonly List<Token> _t;
    private int _p;
    private int _depth;

    private FormulaParser(List<Token> tokens) { _t = tokens; }

    /// <summary>Parses a formula (with or without the leading <c>=</c>). Throws <see cref="FormulaSyntaxException"/>.</summary>
    public static Node Parse(string formula)
    {
        if (formula.Length > MaxFormulaLength) throw new FormulaSyntaxException("Formula too long");
        var p = new FormulaParser(FormulaLexer.Tokenize(formula));
        var node = p.ParseComparison();
        if (p.Cur.Kind != TokenKind.End) throw new FormulaSyntaxException("Unexpected token");
        return node;
    }

    public static bool TryParse(string formula, out Node? node)
    {
        try { node = Parse(formula); return true; }
        catch (FormulaSyntaxException) { node = null; return false; }
    }

    private Token Cur => _t[_p];

    private Node ParseComparison()
    {
        var left = ParseConcat();
        while (true)
        {
            BinOp op;
            switch (Cur.Kind)
            {
                case TokenKind.Eq: op = BinOp.Eq; break;
                case TokenKind.Ne: op = BinOp.Ne; break;
                case TokenKind.Lt: op = BinOp.Lt; break;
                case TokenKind.Gt: op = BinOp.Gt; break;
                case TokenKind.Le: op = BinOp.Le; break;
                case TokenKind.Ge: op = BinOp.Ge; break;
                default: return left;
            }
            _p++;
            left = new BinaryNode(op, left, ParseConcat());
        }
    }

    private Node ParseConcat()
    {
        var left = ParseAdditive();
        while (Cur.Kind == TokenKind.Amp)
        {
            _p++;
            left = new BinaryNode(BinOp.Concat, left, ParseAdditive());
        }
        return left;
    }

    private Node ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (Cur.Kind is TokenKind.Plus or TokenKind.Minus)
        {
            var op = Cur.Kind == TokenKind.Plus ? BinOp.Add : BinOp.Sub;
            _p++;
            left = new BinaryNode(op, left, ParseMultiplicative());
        }
        return left;
    }

    private Node ParseMultiplicative()
    {
        var left = ParsePower();
        while (Cur.Kind is TokenKind.Star or TokenKind.Slash)
        {
            var op = Cur.Kind == TokenKind.Star ? BinOp.Mul : BinOp.Div;
            _p++;
            left = new BinaryNode(op, left, ParsePower());
        }
        return left;
    }

    private Node ParsePower()
    {
        var left = ParseUnary();
        while (Cur.Kind == TokenKind.Caret)
        {
            _p++;
            left = new BinaryNode(BinOp.Pow, left, ParseUnary());
        }
        return left;
    }

    private Node ParseUnary()
    {
        if (Cur.Kind is TokenKind.Minus or TokenKind.Plus)
        {
            var negate = Cur.Kind == TokenKind.Minus;
            _p++;
            if (++_depth > MaxDepth) throw new FormulaSyntaxException("Too deep");
            var operand = ParseUnary();
            _depth--;
            return new UnaryNode(negate, operand);
        }
        return ParsePostfix();
    }

    private Node ParsePostfix()
    {
        var node = ParsePrimary();
        var count = 0;
        while (Cur.Kind == TokenKind.Percent)
        {
            _p++;
            if (++count > MaxDepth) throw new FormulaSyntaxException("Too many %");
            node = new PercentNode(node);
        }
        return node;
    }

    private Node ParsePrimary()
    {
        var tok = Cur;
        switch (tok.Kind)
        {
            case TokenKind.Number: _p++; return new NumberNode(tok.Number);
            case TokenKind.String: _p++; return new TextNode(tok.Text!);
            case TokenKind.Error:
                _p++;
                SheetErrors.TryParse(tok.Text, out var err);
                return new ErrorNode(err);
            case TokenKind.Ref: _p++; return new RefNode(tok.Ref!);
            case TokenKind.Name:
                _p++;
                if (string.Equals(tok.Text, "TRUE", StringComparison.OrdinalIgnoreCase)) return new BoolNode(true);
                if (string.Equals(tok.Text, "FALSE", StringComparison.OrdinalIgnoreCase)) return new BoolNode(false);
                return new NameNode(tok.Text!);
            case TokenKind.LParen:
            {
                _p++;
                if (++_depth > MaxDepth) throw new FormulaSyntaxException("Too deep");
                var inner = ParseComparison();
                _depth--;
                if (Cur.Kind != TokenKind.RParen) throw new FormulaSyntaxException("Missing )");
                _p++;
                return inner;
            }
            case TokenKind.Func:
            {
                _p++; // name; the lexer only emits Func when '(' follows, so the next token is LParen
                if (Cur.Kind != TokenKind.LParen) throw new FormulaSyntaxException("Missing (");
                _p++;
                if (++_depth > MaxDepth) throw new FormulaSyntaxException("Too deep");
                var args = new List<Node>();
                if (Cur.Kind == TokenKind.RParen)
                {
                    _p++;
                }
                else
                {
                    while (true)
                    {
                        if (Cur.Kind is TokenKind.Comma or TokenKind.RParen) args.Add(MissingNode.Instance);
                        else args.Add(ParseComparison());
                        if (Cur.Kind == TokenKind.Comma) { _p++; continue; }
                        if (Cur.Kind == TokenKind.RParen) { _p++; break; }
                        throw new FormulaSyntaxException("Expected , or )");
                    }
                }
                _depth--;
                return new FuncNode(tok.Text!, args.ToArray());
            }
        }
        throw new FormulaSyntaxException("Unexpected token");
    }
}
