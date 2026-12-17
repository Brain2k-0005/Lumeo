using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Lumeo.Xlsx;

/// <summary>
/// Writes an <see cref="XlsxWorkbook"/> as a SpreadsheetML (.xlsx) package using System.IO.Compression only.
/// Output is deterministic: fixed entry order, fixed zip timestamps, no clock reads.
/// </summary>
/// <remarks>
/// <para><b>Strings:</b> shared strings (xl/sharedStrings.xml) rather than inline strings. Every consumer
/// (Excel, LibreOffice, Google Sheets, Numbers) reads both, but Excel itself writes shared strings and some
/// lighter readers only handle those; repeated labels also shrink the file.</para>
/// <para><b>Units:</b> a column of <c>px</c> CSS pixels is stored as <c>Truncate(px / 7 * 256) / 256</c>
/// characters (Excel's width unit is the max digit width of the default 11pt Calibri, 7 px; the stored
/// value includes the 5 px cell padding, so 64 px gives Excel's default 9.140625). A row of <c>px</c> pixels is
/// stored as <c>px * 0.75</c> points (96 dpi to 72 dpi).</para>
/// <para><b>Currency:</b> the format code is built from the culture's currency symbol and positive-pattern:
/// en-US <c>"$"#,##0.00</c>, de-DE <c>#,##0.00" €"</c>, fr-FR <c>#,##0.00" €"</c>, en-GB <c>"£"#,##0.00</c>,
/// ja-JP <c>"￥"#,##0.00</c>. Cultures without a symbol (invariant, neutral) fall back to <c>$</c>. The code
/// always uses Excel's invariant separators; Excel localises the display itself.</para>
/// <para><b>Errors:</b> Excel's error cells are #NULL!, #DIV/0!, #VALUE!, #REF!, #NAME?, #NUM!, #N/A. Anything
/// else (notably our #CIRC!, Excel has no code for a cycle) is stored as the cached error #VALUE! next to the
/// formula; a NaN or infinite number is stored as #NUM!.</para>
/// <para><b>Formulas:</b> written as given (comma separators, invariant numbers, no leading "="), except that
/// post-2007 function names get Excel's <c>_xlfn.</c> prefix. Sheet references must already be quoted
/// (<see cref="XlsxNames.QuoteSheetName"/>) and must use the sanitised sheet names
/// (<see cref="XlsxNames.Sanitize"/>). Text cells are cut at Excel's 32,767-character limit.</para>
/// </remarks>
internal static class XlsxWriter
{
    public const int MaxRows = 1_048_576;
    public const int MaxColumns = 16_384;
    private const int MaxCellText = 32_767;

    private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    private static readonly DateTimeOffset ZipTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly HashSet<string> ExcelErrors = new(StringComparer.Ordinal)
        { "#NULL!", "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A" };

    public static byte[] Write(XlsxWorkbook wb, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(wb);
        ArgumentNullException.ThrowIfNull(culture);

        // Excel needs at least one sheet.
        var sheets = wb.Sheets.Count > 0 ? wb.Sheets : new List<XlsxSheet> { new("Sheet1") };
        var names = XlsxNames.Sanitize(sheets.Select(s => s.Name).ToList());

        var styles = new StyleTable(culture);
        var strings = new SharedStrings();
        var sheetXml = new List<byte[]>(sheets.Count);
        for (var i = 0; i < sheets.Count; i++)
            sheetXml.Add(WriteSheet(sheets[i], styles, strings, selected: i == 0));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", ContentTypes(sheets.Count));
            Add(zip, "_rels/.rels", RootRels());
            Add(zip, "docProps/core.xml", CoreProps(wb));
            Add(zip, "docProps/app.xml", AppProps(names));
            Add(zip, "xl/workbook.xml", Workbook(names, wb.FullCalcOnLoad));
            Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels(sheets.Count));
            Add(zip, "xl/styles.xml", styles.ToXml());
            Add(zip, "xl/sharedStrings.xml", strings.ToXml());
            for (var i = 0; i < sheetXml.Count; i++)
                Add(zip, $"xl/worksheets/sheet{i + 1}.xml", sheetXml[i]);
        }
        return ms.ToArray();
    }

    internal static void CheckAddress(int row, int col)
    {
        if (row < 0 || row >= MaxRows) throw new ArgumentOutOfRangeException(nameof(row), row, "Row must be 0..1048575.");
        if (col < 0 || col >= MaxColumns) throw new ArgumentOutOfRangeException(nameof(col), col, "Column must be 0..16383.");
    }

    /// <summary>0 = A, 25 = Z, 26 = AA, 16383 = XFD.</summary>
    internal static string ColumnLetters(int col)
    {
        Span<char> buf = stackalloc char[3];
        var i = 3;
        col++;
        while (col > 0)
        {
            col--;
            buf[--i] = (char)('A' + col % 26);
            col /= 26;
        }
        return new string(buf[i..]);
    }

    internal static string Address(int row, int col) =>
        ColumnLetters(col) + (row + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>CSS px to the stored column width in characters (see class remarks).</summary>
    internal static double PxToColumnWidth(double px) => Math.Truncate(px / 7.0 * 256.0) / 256.0;

    /// <summary>CSS px to points.</summary>
    internal static double PxToPoints(double px) => px * 0.75;

    private static string Num(double d) => d.ToString("R", CultureInfo.InvariantCulture);

    // ---- zip -------------------------------------------------------------------------------------------------

    private static void Add(ZipArchive zip, string path, byte[] content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        entry.LastWriteTime = ZipTimestamp;
        using var s = entry.Open();
        s.Write(content, 0, content.Length);
    }

    private static void Add(ZipArchive zip, string path, Action<XmlWriter> write) => Add(zip, path, Build(write));

    private static byte[] Build(Action<XmlWriter> write)
    {
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            CheckCharacters = false, // we strip illegal characters ourselves; never let a stray one abort an export
            CloseOutput = false,
        };
        using (var w = XmlWriter.Create(ms, settings))
        {
            w.WriteStartDocument(true);
            write(w);
            w.WriteEndDocument();
        }
        return ms.ToArray();
    }


    // ---- package parts ---------------------------------------------------------------------------------------

    private static Action<XmlWriter> ContentTypes(int sheetCount) => w =>
    {
        w.WriteStartElement("Types", CtNs);
        Default(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
        Default(w, "xml", "application/xml");
        Override(w, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
        for (var i = 1; i <= sheetCount; i++)
            Override(w, $"/xl/worksheets/sheet{i}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
        Override(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
        Override(w, "/xl/sharedStrings.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml");
        Override(w, "/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
        Override(w, "/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
        w.WriteEndElement();

        static void Default(XmlWriter w, string ext, string type)
        {
            w.WriteStartElement("Default");
            w.WriteAttributeString("Extension", ext);
            w.WriteAttributeString("ContentType", type);
            w.WriteEndElement();
        }
        static void Override(XmlWriter w, string part, string type)
        {
            w.WriteStartElement("Override");
            w.WriteAttributeString("PartName", part);
            w.WriteAttributeString("ContentType", type);
            w.WriteEndElement();
        }
    };

    private static Action<XmlWriter> RootRels() => w =>
    {
        w.WriteStartElement("Relationships", PkgRelNs);
        Rel(w, "rId1", RelNs + "/officeDocument", "xl/workbook.xml");
        Rel(w, "rId2", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml");
        Rel(w, "rId3", RelNs + "/extended-properties", "docProps/app.xml");
        w.WriteEndElement();
    };

    private static void Rel(XmlWriter w, string id, string type, string target)
    {
        w.WriteStartElement("Relationship");
        w.WriteAttributeString("Id", id);
        w.WriteAttributeString("Type", type);
        w.WriteAttributeString("Target", target);
        w.WriteEndElement();
    }


    private static Action<XmlWriter> CoreProps(XlsxWorkbook wb) => w =>
    {
        w.WriteStartElement("cp", "coreProperties", "http://schemas.openxmlformats.org/package/2006/metadata/core-properties");
        w.WriteAttributeString("xmlns", "dc", null, "http://purl.org/dc/elements/1.1/");
        w.WriteAttributeString("xmlns", "dcterms", null, "http://purl.org/dc/terms/");
        w.WriteAttributeString("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance");
        w.WriteElementString("dc", "creator", null, XlsxText.StripIllegalXml(wb.Creator));
        var stamp = wb.CreatedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        foreach (var tag in new[] { "created", "modified" })
        {
            w.WriteStartElement("dcterms", tag, null);
            w.WriteAttributeString("xsi", "type", null, "dcterms:W3CDTF");
            w.WriteString(stamp);
            w.WriteEndElement();
        }
        w.WriteEndElement();
    };

    private static Action<XmlWriter> AppProps(string[] names) => w =>
    {
        w.WriteStartElement("Properties", "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties");
        w.WriteElementString("Application", "Lumeo.Spreadsheet");
        w.WriteEndElement();
    };

    private static Action<XmlWriter> Workbook(string[] names, bool fullCalcOnLoad) => w =>
    {
        w.WriteStartElement("workbook", MainNs);
        w.WriteAttributeString("xmlns", "r", null, RelNs);
        w.WriteStartElement("bookViews");
        w.WriteStartElement("workbookView");
        w.WriteAttributeString("activeTab", "0");
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("sheets");
        for (var i = 0; i < names.Length; i++)
        {
            w.WriteStartElement("sheet");
            w.WriteAttributeString("name", XlsxText.StripIllegalXml(names[i]));
            w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("r", "id", RelNs, "rId" + (i + 1).ToString(CultureInfo.InvariantCulture));
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("calcPr");
        w.WriteAttributeString("calcId", "191029");
        if (fullCalcOnLoad) w.WriteAttributeString("fullCalcOnLoad", "1");
        w.WriteEndElement();
        w.WriteEndElement();
    };

    private static Action<XmlWriter> WorkbookRels(int sheetCount) => w =>
    {
        w.WriteStartElement("Relationships", PkgRelNs);
        for (var i = 1; i <= sheetCount; i++)
            Rel(w, "rId" + i.ToString(CultureInfo.InvariantCulture), RelNs + "/worksheet", $"worksheets/sheet{i}.xml");
        Rel(w, "rId" + (sheetCount + 1).ToString(CultureInfo.InvariantCulture), RelNs + "/styles", "styles.xml");
        Rel(w, "rId" + (sheetCount + 2).ToString(CultureInfo.InvariantCulture), RelNs + "/sharedStrings", "sharedStrings.xml");
        w.WriteEndElement();
    };

    // ---- worksheet -------------------------------------------------------------------------------------------

    private static byte[] WriteSheet(XlsxSheet sheet, StyleTable styles, SharedStrings strings, bool selected) => Build(w =>
    {
        // Row index -> ordered cells.
        var rows = new SortedDictionary<int, List<(int Col, XlsxCell Cell)>>();
        foreach (var ((r, c), cell) in sheet.Cells)
        {
            if (!rows.TryGetValue(r, out var list)) rows[r] = list = new();
            list.Add((c, cell));
        }
        foreach (var r in sheet.RowHeightsPx.Keys)
            if (r >= 0 && r < MaxRows && !rows.ContainsKey(r)) rows[r] = new();

        int maxRow = -1, maxCol = -1;
        foreach (var (r, list) in rows)
        {
            if (list.Count == 0) continue;
            list.Sort((a, b) => a.Col.CompareTo(b.Col));
            maxRow = Math.Max(maxRow, r);
            maxCol = Math.Max(maxCol, list[^1].Col);
        }

        w.WriteStartElement("worksheet", MainNs);
        w.WriteAttributeString("xmlns", "r", null, RelNs);

        w.WriteStartElement("dimension");
        w.WriteAttributeString("ref", maxRow < 0 ? "A1" : maxRow == 0 && maxCol == 0 ? "A1" : "A1:" + Address(maxRow, maxCol));
        w.WriteEndElement();

        WriteViews(w, sheet, selected);

        w.WriteStartElement("sheetFormatPr");
        var defRowPx = sheet.DefaultRowHeightPx;
        w.WriteAttributeString("defaultRowHeight", Num(defRowPx is > 0 ? PxToPoints(defRowPx.Value) : 15));
        if (defRowPx is > 0) w.WriteAttributeString("customHeight", "1");
        if (sheet.DefaultColumnWidthPx is > 0)
        {
            w.WriteAttributeString("defaultColWidth", Num(PxToColumnWidth(sheet.DefaultColumnWidthPx.Value)));
        }
        w.WriteEndElement();

        WriteCols(w, sheet);

        w.WriteStartElement("sheetData");
        foreach (var (r, list) in rows)
        {
            w.WriteStartElement("row");
            w.WriteAttributeString("r", (r + 1).ToString(CultureInfo.InvariantCulture));
            if (sheet.RowHeightsPx.TryGetValue(r, out var h) && h > 0)
            {
                w.WriteAttributeString("ht", Num(PxToPoints(h)));
                w.WriteAttributeString("customHeight", "1");
            }
            foreach (var (c, cell) in list)
                WriteCell(w, r, c, cell, styles, strings);
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteEndElement();
    });

    private static void WriteViews(XmlWriter w, XlsxSheet sheet, bool selected)
    {
        var fr = Math.Clamp(sheet.FrozenRows, 0, MaxRows - 1);
        var fc = Math.Clamp(sheet.FrozenColumns, 0, MaxColumns - 1);

        w.WriteStartElement("sheetViews");
        w.WriteStartElement("sheetView");
        if (selected) w.WriteAttributeString("tabSelected", "1");
        w.WriteAttributeString("workbookViewId", "0");
        if (fr > 0 || fc > 0)
        {
            var active = fr > 0 && fc > 0 ? "bottomRight" : fr > 0 ? "bottomLeft" : "topRight";
            w.WriteStartElement("pane");
            if (fc > 0) w.WriteAttributeString("xSplit", fc.ToString(CultureInfo.InvariantCulture));
            if (fr > 0) w.WriteAttributeString("ySplit", fr.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("topLeftCell", Address(fr, fc));
            w.WriteAttributeString("activePane", active);
            w.WriteAttributeString("state", "frozen");
            w.WriteEndElement();
            if (fr > 0 && fc > 0)
            {
                Selection(w, "topRight");
                Selection(w, "bottomLeft");
            }
            Selection(w, active, Address(fr, fc));
        }
        w.WriteEndElement();
        w.WriteEndElement();

        static void Selection(XmlWriter w, string pane, string? cell = null)
        {
            w.WriteStartElement("selection");
            w.WriteAttributeString("pane", pane);
            if (cell != null)
            {
                w.WriteAttributeString("activeCell", cell);
                w.WriteAttributeString("sqref", cell);
            }
            w.WriteEndElement();
        }
    }

    private static void WriteCols(XmlWriter w, XlsxSheet sheet)
    {
        var cols = sheet.ColumnWidthsPx.Where(kv => kv.Key >= 0 && kv.Key < MaxColumns && kv.Value >= 0)
            .OrderBy(kv => kv.Key).ToList();
        if (cols.Count == 0) return;

        w.WriteStartElement("cols");
        var i = 0;
        while (i < cols.Count)
        {
            var start = cols[i].Key;
            var width = cols[i].Value;
            var end = start;
            while (i + 1 < cols.Count && cols[i + 1].Key == end + 1 && cols[i + 1].Value == width)
            {
                end++;
                i++;
            }
            i++;

            w.WriteStartElement("col");
            w.WriteAttributeString("min", (start + 1).ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("max", (end + 1).ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("width", Num(PxToColumnWidth(width)));
            if (width == 0) w.WriteAttributeString("hidden", "1");
            w.WriteAttributeString("customWidth", "1");
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteCell(XmlWriter w, int row, int col, XlsxCell cell, StyleTable styles, SharedStrings strings)
    {
        var v = cell.Value;
        var hasFormula = !string.IsNullOrEmpty(cell.Formula);
        var styleId = styles.Resolve(cell.Style);

        w.WriteStartElement("c");
        w.WriteAttributeString("r", Address(row, col));
        if (styleId != 0) w.WriteAttributeString("s", styleId.ToString(CultureInfo.InvariantCulture));

        // Normalise the value: NaN/Infinity and unknown error codes become Excel errors.
        if (v.Kind == XlsxValueKind.Number && !double.IsFinite(v.Number)) v = XlsxValue.FromError("#NUM!");
        if (v.Kind == XlsxValueKind.Error && !ExcelErrors.Contains(v.Text ?? "")) v = XlsxValue.FromError("#VALUE!");

        // A formula whose cached result is blank is stored as an empty string result.
        if (hasFormula && v.Kind == XlsxValueKind.Blank) v = XlsxValue.FromText("");

        switch (v.Kind)
        {
            case XlsxValueKind.Bool:
                w.WriteAttributeString("t", "b");
                break;
            case XlsxValueKind.Error:
                w.WriteAttributeString("t", "e");
                break;
            case XlsxValueKind.Text:
                w.WriteAttributeString("t", hasFormula ? "str" : "s");
                break;
        }

        if (hasFormula)
        {
            var f = cell.Formula!;
            if (f[0] == '=') f = f[1..];
            w.WriteStartElement("f");
            w.WriteString(XlsxText.StripIllegalXml(XlsxNames.PrefixFutureFunctions(f)));
            w.WriteEndElement();
        }

        switch (v.Kind)
        {
            case XlsxValueKind.Number:
                w.WriteElementString("v", Num(v.Number));
                break;
            case XlsxValueKind.Bool:
                w.WriteElementString("v", v.Bool ? "1" : "0");
                break;
            case XlsxValueKind.Error:
                w.WriteElementString("v", v.Text);
                break;
            case XlsxValueKind.Text:
                var text = Cap(XlsxText.StripIllegalXml(v.Text ?? ""));
                w.WriteElementString("v", hasFormula ? text : strings.Index(text).ToString(CultureInfo.InvariantCulture));
                break;
        }
        w.WriteEndElement();
    }

    private static string Cap(string s)
    {
        if (s.Length <= MaxCellText) return s;
        var n = MaxCellText;
        if (char.IsHighSurrogate(s[n - 1])) n--;
        return s[..n];
    }

    // ---- shared strings --------------------------------------------------------------------------------------

    private sealed class SharedStrings
    {
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
        private readonly List<string> _items = new();
        private int _refs;

        public int Index(string s)
        {
            _refs++;
            if (!_index.TryGetValue(s, out var i))
            {
                i = _items.Count;
                _items.Add(s);
                _index[s] = i;
            }
            return i;
        }

        public Action<XmlWriter> ToXml() => w =>
        {
            w.WriteStartElement("sst", MainNs);
            w.WriteAttributeString("count", _refs.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("uniqueCount", _items.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var s in _items)
            {
                w.WriteStartElement("si");
                w.WriteStartElement("t");
                if (s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]) || s.Contains('\n')))
                    w.WriteAttributeString("xml", "space", null, "preserve");
                w.WriteString(s);
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
        };
    }

    // ---- styles ----------------------------------------------------------------------------------------------

    private sealed class StyleTable
    {
        private const string DefaultFont = "Calibri";
        private const double DefaultSize = 11;

        private readonly CultureInfo _culture;
        private readonly List<string> _fonts = new();        // serialised <font> bodies
        private readonly List<string> _fills = new();        // serialised patternFill bodies (solid colours only), after the 2 defaults
        private readonly List<(string Code, int Id)> _numFmts = new();
        private readonly List<(int NumFmt, int Font, int Fill, XlsxHAlign Align)> _xfs = new();
        private readonly Dictionary<(int, int, int, XlsxHAlign), int> _xfIndex = new();
        private readonly Dictionary<string, int> _fontIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _fillIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _numFmtIndex = new(StringComparer.Ordinal);

        public StyleTable(CultureInfo culture)
        {
            _culture = culture;
            Font(false, false, false, null, null, null); // font 0 = default
            Resolve(XlsxStyle.Default);                   // xf 0 = default
        }

        public int Resolve(XlsxStyle s)
        {
            var font = Font(s.Bold, s.Italic, s.Underline, s.FontFamily, s.FontSize, s.FontColor);
            var fill = Fill(s.FillColor);
            var fmt = NumFmt(s.Format);
            var key = (fmt, font, fill, s.Align);
            if (!_xfIndex.TryGetValue(key, out var id))
            {
                id = _xfs.Count;
                _xfs.Add((fmt, font, fill, s.Align));
                _xfIndex[key] = id;
            }
            return id;
        }

        private int Font(bool b, bool i, bool u, string? family, double? size, string? color)
        {
            var name = string.IsNullOrWhiteSpace(family) ? DefaultFont : XlsxText.StripIllegalXml(family.Trim());
            if (name.Length > 31) name = name[..31]; // Excel limit on font names
            var pts = size is > 0 and <= 409 ? size.Value : DefaultSize;
            var argb = XlsxColors.TryParse(color, out var c) ? c : null;
            var isDefault = name == DefaultFont;

            var sb = new StringBuilder();
            if (b) sb.Append("<b/>");
            if (i) sb.Append("<i/>");
            if (u) sb.Append("<u/>");
            sb.Append("<sz val=\"").Append(Num(pts)).Append("\"/>");
            if (argb != null) sb.Append("<color rgb=\"").Append(argb).Append("\"/>");
            else sb.Append("<color theme=\"1\"/>");
            sb.Append("<name val=\"").Append(System.Security.SecurityElement.Escape(name)).Append("\"/>");
            sb.Append("<family val=\"2\"/>");
            if (isDefault) sb.Append("<scheme val=\"minor\"/>");
            var xml = sb.ToString();

            if (!_fontIndex.TryGetValue(xml, out var id))
            {
                id = _fonts.Count;
                _fonts.Add(xml);
                _fontIndex[xml] = id;
            }
            return id;
        }

        private int Fill(string? color)
        {
            if (!XlsxColors.TryParse(color, out var argb) || argb == null) return 0;
            if (!_fillIndex.TryGetValue(argb, out var id))
            {
                _fills.Add(argb);
                id = _fills.Count + 1; // 0 = none, 1 = gray125 are mandatory
                _fillIndex[argb] = id;
            }
            return id;
        }

        private int NumFmt(XlsxNumberFormat f)
        {
            switch (f)
            {
                case XlsxNumberFormat.Number: return 4;     // #,##0.00
                case XlsxNumberFormat.Percent: return 10;   // 0.00%
                case XlsxNumberFormat.Currency:
                    var code = CurrencyCode(_culture);
                    if (!_numFmtIndex.TryGetValue(code, out var id))
                    {
                        id = 164 + _numFmts.Count;
                        _numFmts.Add((code, id));
                        _numFmtIndex[code] = id;
                    }
                    return id;
                default: return 0;
            }
        }

        public Action<XmlWriter> ToXml() => w =>
        {
            w.WriteStartElement("styleSheet", MainNs);

            if (_numFmts.Count > 0)
            {
                w.WriteStartElement("numFmts");
                w.WriteAttributeString("count", _numFmts.Count.ToString(CultureInfo.InvariantCulture));
                foreach (var (code, id) in _numFmts)
                {
                    w.WriteStartElement("numFmt");
                    w.WriteAttributeString("numFmtId", id.ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("formatCode", code);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }

            w.WriteStartElement("fonts");
            w.WriteAttributeString("count", _fonts.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var f in _fonts)
            {
                w.WriteStartElement("font");
                w.WriteRaw(f);
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("fills");
            w.WriteAttributeString("count", (_fills.Count + 2).ToString(CultureInfo.InvariantCulture));
            WritePattern(w, "none", null);
            WritePattern(w, "gray125", null);
            foreach (var argb in _fills) WritePattern(w, "solid", argb);
            w.WriteEndElement();

            w.WriteStartElement("borders");
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("border");
            foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" })
            {
                w.WriteStartElement(side);
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("cellStyleXfs");
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("xf");
            w.WriteAttributeString("numFmtId", "0");
            w.WriteAttributeString("fontId", "0");
            w.WriteAttributeString("fillId", "0");
            w.WriteAttributeString("borderId", "0");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("cellXfs");
            w.WriteAttributeString("count", _xfs.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var (numFmt, font, fill, align) in _xfs)
            {
                w.WriteStartElement("xf");
                w.WriteAttributeString("numFmtId", numFmt.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("fontId", font.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("fillId", fill.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("borderId", "0");
                w.WriteAttributeString("xfId", "0");
                if (numFmt != 0) w.WriteAttributeString("applyNumberFormat", "1");
                if (font != 0) w.WriteAttributeString("applyFont", "1");
                if (fill != 0) w.WriteAttributeString("applyFill", "1");
                if (align != XlsxHAlign.General)
                {
                    w.WriteAttributeString("applyAlignment", "1");
                    w.WriteStartElement("alignment");
                    w.WriteAttributeString("horizontal", align.ToString().ToLowerInvariant());
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("cellStyles");
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("cellStyle");
            w.WriteAttributeString("name", "Normal");
            w.WriteAttributeString("xfId", "0");
            w.WriteAttributeString("builtinId", "0");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("dxfs");
            w.WriteAttributeString("count", "0");
            w.WriteEndElement();

            w.WriteEndElement();
        };

        private static void WritePattern(XmlWriter w, string type, string? argb)
        {
            w.WriteStartElement("fill");
            w.WriteStartElement("patternFill");
            w.WriteAttributeString("patternType", type);
            if (argb != null)
            {
                w.WriteStartElement("fgColor");
                w.WriteAttributeString("rgb", argb);
                w.WriteEndElement();
                w.WriteStartElement("bgColor");
                w.WriteAttributeString("indexed", "64");
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }
    }

    internal static string CurrencyCode(CultureInfo culture)
    {
        var nf = culture.NumberFormat;
        var symbol = (nf.CurrencySymbol ?? "").Replace("\"", "");
        if (symbol.Length == 0 || symbol == "¤") symbol = "$";
        return nf.CurrencyPositivePattern switch
        {
            0 => $"\"{symbol}\"#,##0.00",
            2 => $"\"{symbol} \"#,##0.00",
            1 => $"#,##0.00\"{symbol}\"",
            _ => $"#,##0.00\" {symbol}\"",
        };
    }
}

internal static class XlsxColors
{
    /// <summary>Parses CSS hex (#RGB, #RRGGBB, #RRGGBBAA) into Excel's opaque ARGB "FFRRGGBB".</summary>
    public static bool TryParse(string? css, out string? argb)
    {
        argb = null;
        if (string.IsNullOrWhiteSpace(css)) return false;
        var s = css.Trim();
        if (s[0] == '#') s = s[1..];
        if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
        else if (s.Length == 8) s = s[..6];
        if (s.Length != 6 || !s.All(Uri.IsHexDigit)) return false;
        argb = "FF" + s.ToUpperInvariant();
        return true;
    }
}
