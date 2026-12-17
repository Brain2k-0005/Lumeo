using System.Text;

namespace Lumeo.SpreadsheetEngine;

/// <summary>Rewrites the references inside formula text, leaving everything else (spacing, case, literals) untouched.</summary>
internal static class FormulaRewriter
{
    public const string RefErrorText = "#REF!";

    /// <summary>
    /// Replaces each reference token with the text <paramref name="mapper"/> returns for it
    /// (<c>null</c> keeps the token). A formula that does not tokenize is returned unchanged.
    /// </summary>
    public static string Rewrite(string formula, Func<RefData, string?> mapper)
    {
        if (string.IsNullOrEmpty(formula) || formula[0] != '=') return formula;
        List<Token> tokens;
        try { tokens = FormulaLexer.Tokenize(formula); }
        catch (FormulaSyntaxException) { return formula; }

        StringBuilder? sb = null;
        var copied = 0;
        foreach (var t in tokens)
        {
            if (t.Kind != TokenKind.Ref) continue;
            var replacement = mapper(t.Ref!.Clone());
            if (replacement is null) continue;
            sb ??= new StringBuilder(formula.Length + 8);
            sb.Append(formula, copied, t.Start - copied).Append(replacement);
            copied = t.End;
        }
        if (sb is null) return formula;
        sb.Append(formula, copied, formula.Length - copied);
        return sb.ToString();
    }

    /// <summary>
    /// Moves a formula to another cell as copy/paste does: references without <c>$</c> shift by the given
    /// offsets, absolute parts stay. A reference pushed off the grid becomes <c>#REF!</c>.
    /// </summary>
    public static string Relocate(string formula, int dRows, int dCols)
    {
        if (dRows == 0 && dCols == 0) return formula;
        return Rewrite(formula, r =>
        {
            var r1 = r.AbsRow1 ? r.Row1 : r.Row1 + dRows;
            var c1 = r.AbsCol1 ? r.Col1 : r.Col1 + dCols;
            var r2 = r.AbsRow2 ? r.Row2 : r.Row2 + dRows;
            var c2 = r.AbsCol2 ? r.Col2 : r.Col2 + dCols;
            if (r1 < 0 || c1 < 0 || r1 >= CellAddress.MaxRows || c1 >= CellAddress.MaxColumns) return RefErrorText;
            if (r.IsRange && (r2 < 0 || c2 < 0 || r2 >= CellAddress.MaxRows || c2 >= CellAddress.MaxColumns)) return RefErrorText;
            if (r1 == r.Row1 && c1 == r.Col1 && r2 == r.Row2 && c2 == r.Col2) return null;
            r.Row1 = r1; r.Col1 = c1; r.Row2 = r2; r.Col2 = c2;
            return r.ToText();
        });
    }

    /// <summary>Rewrites sheet prefixes that name <paramref name="oldName"/> to <paramref name="newName"/>.</summary>
    public static string RenameSheet(string formula, string oldName, string newName) =>
        Rewrite(formula, r =>
        {
            if (r.Sheet is null || !string.Equals(r.Sheet, oldName, StringComparison.OrdinalIgnoreCase)) return null;
            r.Sheet = newName;
            return r.ToText();
        });
}
