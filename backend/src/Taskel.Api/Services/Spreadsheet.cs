using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Taskel.Api.Services;

/// <summary>A sheet of a workbook: a name, a header row and the rows under it, as text.</summary>
/// <param name="NumberColumns">Columns written as numbers in a workbook (by index), so they add up.</param>
public record SheetData(string Name, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string?>> Rows,
    IReadOnlySet<int>? NumberColumns = null);

/// <summary>
/// Writes sheets as an Excel workbook (.xlsx) or as CSV, with nothing but the framework: an .xlsx is a zip of a few XML
/// files. Every cell is text (inline strings), so nothing in a task, a title starting with "=" included, becomes a
/// formula; the header row is bold and frozen, the columns sized to their content.
/// </summary>
public static class Spreadsheet
{
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string CsvType = "text/csv; charset=utf-8";

    public static byte[] Xlsx(IReadOnlyList<SheetData> sheets)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                {string.Concat(sheets.Select((_, i) => $"""<Override PartName="/xl/worksheets/sheet{i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>"""))}
                </Types>
                """);
            Write(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Write(zip, "xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                <sheets>{string.Concat(sheets.Select((s, i) => $"""<sheet name="{Escape(SheetName(s.Name))}" sheetId="{i + 1}" r:id="rId{i + 1}"/>"""))}</sheets>
                </workbook>
                """);
            Write(zip, "xl/_rels/workbook.xml.rels", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                {string.Concat(sheets.Select((_, i) => $"""<Relationship Id="rId{i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i + 1}.xml"/>"""))}
                <Relationship Id="rId{sheets.Count + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);
            // Style 0: normal; style 1: bold, for the header.
            Write(zip, "xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>
                <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
                <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                <cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs>
                <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """);
            for (var i = 0; i < sheets.Count; i++) Write(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(sheets[i]));
        }
        return stream.ToArray();
    }

    /// <summary>
    /// CSV as Excel in Romania opens it with a double click: UTF-8 with a byte order mark, ";" between cells. A cell that
    /// starts like a formula gets a leading apostrophe, so a spreadsheet does not run it.
    /// </summary>
    public static byte[] Csv(SheetData sheet)
    {
        var text = new StringBuilder();
        void Line(IEnumerable<string?> cells) => text.Append(string.Join(';', cells.Select(CsvCell))).Append("\r\n");
        Line(sheet.Header);
        foreach (var row in sheet.Rows) Line(row);
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string CsvCell(string? value)
    {
        var cell = value ?? "";
        if (cell.Length > 0 && "=+-@\t\r".Contains(cell[0])) cell = "'" + cell;
        return cell.IndexOfAny([';', '"', '\n', '\r', ',']) >= 0 ? $"\"{cell.Replace("\"", "\"\"")}\"" : cell;
    }

    private static string Sheet(SheetData sheet)
    {
        var all = new List<IReadOnlyList<string?>> { sheet.Header };
        all.AddRange(sheet.Rows);
        var widths = Enumerable.Range(0, sheet.Header.Count)
            .Select(c => Math.Clamp(all.Max(r => c < r.Count ? (r[c] ?? "").Split('\n').Max(l => l.Length) : 0) + 2, 8, 60))
            .ToList();
        var xml = new StringBuilder();
        xml.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""")
            .Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""")
            .Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""")
            .Append("<cols>");
        for (var c = 0; c < widths.Count; c++)
            xml.Append(CultureInfo.InvariantCulture, $"""<col min="{c + 1}" max="{c + 1}" width="{widths[c]}" customWidth="1"/>""");
        xml.Append("</cols><sheetData>");
        for (var r = 0; r < all.Count; r++)
        {
            xml.Append(CultureInfo.InvariantCulture, $"""<row r="{r + 1}">""");
            for (var c = 0; c < all[r].Count; c++)
            {
                var value = all[r][c];
                if (string.IsNullOrEmpty(value)) continue;
                if (r > 0 && sheet.NumberColumns?.Contains(c) == true
                    && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                {
                    xml.Append(CultureInfo.InvariantCulture, $"""<c r="{Column(c)}{r + 1}"><v>{number}</v></c>""");
                    continue;
                }
                xml.Append(CultureInfo.InvariantCulture, $"""<c r="{Column(c)}{r + 1}" t="inlineStr"{(r == 0 ? " s=\"1\"" : "")}><is><t xml:space="preserve">{Escape(value)}</t></is></c>""");
            }
            xml.Append("</row>");
        }
        xml.Append("</sheetData>");
        if (all.Count > 1) xml.Append(CultureInfo.InvariantCulture, $"""<autoFilter ref="A1:{Column(sheet.Header.Count - 1)}{all.Count}"/>""");
        return xml.Append("</worksheet>").ToString();
    }

    /// <summary>A, B, …, Z, AA, AB, …</summary>
    private static string Column(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    /// <summary>Excel's limits on a sheet name: 31 characters, none of : \ / ? * [ ].</summary>
    private static string SheetName(string name)
    {
        var clean = new string(name.Select(ch => @":\/?*[]".Contains(ch) ? ' ' : ch).ToArray()).Trim();
        return clean.Length > 31 ? clean[..31] : clean.Length == 0 ? "Sheet" : clean;
    }

    /// <summary>XML text, without the control characters XML 1.0 does not allow.</summary>
    private static string Escape(string value) =>
        SecurityElement.Escape(new string(value.Where(ch => ch is '\t' or '\n' or '\r' || ch >= ' ').ToArray()))!;

    private static void Write(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(content.Trim());
    }
}
