// The evaluation pattern as a Word document, laid out like Electron PCC's evaluation-docx.js:
// an overview of every course, one section per course with its components, then every dated
// component in date order. Written directly as WordprocessingML (a .docx is a zip of XML files),
// so no extra library is needed.
//   data: { name, term, courses: [{ name, components: [{ name, max, got, date, time, done }] }] }
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;

namespace Pcc.Core.Documents;

public static class EvaluationDocx
{
    const string Ink = "1F2328", Muted = "6B7078", Line = "D8DBE0", HeadFill = "F1F3F5", Accent = "4F6F1A", Font = "Calibri";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    sealed record Comp(string Name, double? Max, double? Got, string Date, string Time, int Index);
    sealed record Course(string Name, List<Comp> Components);

    /// <summary>"Wed, 9 Dec, 2026", as Electron (en-IN) writes it.</summary>
    public static string FormatDate(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (!DateTime.TryParseExact(s, "yyyy-MM-dd", Inv, DateTimeStyles.None, out var d)) return s;
        var month = d.Month == 9 ? "Sept" : d.ToString("MMM", Inv);
        return $"{d.ToString("ddd", Inv)}, {d.Day} {month}, {d.Year}";
    }

    /// <summary>Up to two decimals, no trailing zeros (JavaScript's String(+n.toFixed(2))).</summary>
    public static string Num(double? n) => n == null ? "" : Math.Round(n.Value, 2, MidpointRounding.AwayFromZero).ToString("0.##", Inv);

    static double? Number(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, Inv, out var d)) return d;
        return null;
    }
    static string Text(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" :
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetRawText() : "";

    // Dated components first, soonest first (then by time); undated after, in their own order.
    static List<Comp> ByDate(List<Comp> cs) => cs.OrderBy(c => c.Date == "" ? 1 : 0)
        .ThenBy(c => c.Date, StringComparer.Ordinal).ThenBy(c => c.Time, StringComparer.Ordinal).ThenBy(c => c.Index).ToList();

    public static byte[] Build(JsonElement data, DateTime? today = null)
    {
        var courses = new List<Course>();
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("courses", out var cs) && cs.ValueKind == JsonValueKind.Array)
            foreach (var c in cs.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object || !c.TryGetProperty("components", out var comps) || comps.ValueKind != JsonValueKind.Array) continue;
                var list = comps.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
                    .Select((x, i) => new Comp(Text(x, "name"), Number(x, "max"), Number(x, "got"), Text(x, "date"), Text(x, "time"), i)).ToList();
                if (list.Count > 0) courses.Add(new Course(Text(c, "name"), ByDate(list)));
            }
        bool anyScores = courses.Any(c => c.Components.Any(x => x.Got != null));
        string now = (today ?? DateTime.Now).ToString("yyyy-MM-dd", Inv);
        var b = new StringBuilder();

        b.Append(P("Evaluation pattern", style: "Title", size: 48, bold: true, after: 80));
        var sub = string.Join("  ·  ", new[] { Text(data, "name"), Text(data, "term"), "Exported " + FormatDate(now) }.Where(s => s != ""));
        b.Append(P(sub, color: Muted, size: 20, after: 320));

        b.Append(P("Overview", style: "Heading1", size: 30, bold: true, color: Accent, before: 120, after: 140));
        b.Append(Table(new[] { "Course", "Components", "Total marks", anyScores ? "Scored so far" : "Next date" },
            courses.Select(c =>
            {
                var known = c.Components.Where(x => x.Max != null).ToList();
                var total = known.Sum(x => x.Max!.Value);
                var marked = known.Where(x => x.Got != null).ToList();
                var next = c.Components.Where(x => x.Date != "" && string.CompareOrdinal(x.Date, now) >= 0 && x.Got == null).OrderBy(x => x.Date, StringComparer.Ordinal).FirstOrDefault();
                return new[] { Cell(c.Name), Cell(c.Components.Count.ToString(Inv)), Cell(Num(total) + (known.Count < c.Components.Count ? " + ?" : "")),
                    Cell(anyScores ? (marked.Count > 0 ? $"{Num(marked.Sum(x => x.Got!.Value))} of {Num(marked.Sum(x => x.Max!.Value))}" : "") : (next != null ? FormatDate(next.Date) : "")) };
            }), new[] { 46, 16, 16, 22 }, new[] { 1, 2 }));

        foreach (var c in courses)
        {
            b.Append(P(c.Name, style: "Heading1", size: 28, bold: true, color: Accent, before: 360, after: 140, keepNext: true));
            var header = new List<string> { "#", "Component", "Marks", "Date", "Time and place" };
            if (anyScores) header.Add("Scored");
            var widths = anyScores ? new[] { 6, 38, 10, 20, 16, 10 } : new[] { 6, 42, 12, 20, 20 };
            var rows = c.Components.Select((x, i) =>
            {
                var r = new List<CellSpec> { Cell((i + 1).ToString(Inv)), Cell(x.Name), Cell(x.Max == null ? "?" : Num(x.Max)), Cell(FormatDate(x.Date)), Cell(x.Time) };
                if (anyScores) r.Add(Cell(x.Got == null ? "" : Num(x.Got)));
                return r.ToArray();
            }).ToList();
            var known = c.Components.Where(x => x.Max != null).ToList();
            var total = known.Sum(x => x.Max!.Value);
            var scored = c.Components.Where(x => x.Got != null).ToList();
            var totalRow = new List<string> { "", "Total", Num(total), "", "" };
            if (anyScores) totalRow.Add(scored.Count > 0 ? Num(scored.Sum(x => x.Got!.Value)) : "");
            rows.Add(totalRow.Select((t, i) => new CellSpec(t, true, HeadFill, i is 0 or 2 or 5)).ToArray());
            b.Append(Table(header.ToArray(), rows, widths, new[] { 0, 2, 5 }));
            int unknown = c.Components.Count - known.Count;
            if (unknown > 0) b.Append(P($"{unknown} component{(unknown == 1 ? " has" : "s have")} no marks set yet.", color: Muted, size: 18, italics: true));
            else if (total != 100) b.Append(P($"These components add up to {Num(total)}, not 100.", color: Muted, size: 18, italics: true));
        }

        var dated = courses.SelectMany(c => c.Components.Where(x => x.Date != "").Select(x => (x, course: c.Name)))
            .OrderBy(t => t.x.Date, StringComparer.Ordinal).ToList();
        if (dated.Count > 0)
        {
            b.Append(P("All dates", style: "Heading1", size: 30, bold: true, color: Accent, after: 140, pageBreak: true));
            b.Append(Table(new[] { "Date", "Course", "Component", "Marks", "Time and place" },
                dated.Select(t => new[] { Cell(FormatDate(t.x.Date)), Cell(t.course), Cell(t.x.Name), Cell(t.x.Max == null ? "?" : Num(t.x.Max)), Cell(t.x.Time) }),
                new[] { 20, 26, 28, 10, 16 }, new[] { 3 }));
        }
        return Package(b.ToString());
    }

    // --- WordprocessingML pieces ---
    sealed record CellSpec(string Text, bool Bold = false, string? Fill = null, bool? Right = null);
    static CellSpec Cell(string text) => new(text);
    static string X(string s) => SecurityElement.Escape(s) ?? "";

    static string Run(string text, int size, string color, bool bold = false, bool italics = false) =>
        $"<w:r><w:rPr><w:rFonts w:ascii=\"{Font}\" w:hAnsi=\"{Font}\" w:cs=\"{Font}\" w:eastAsia=\"{Font}\"/>{(bold ? "<w:b/><w:bCs/>" : "")}{(italics ? "<w:i/><w:iCs/>" : "")}<w:color w:val=\"{color}\"/><w:sz w:val=\"{size}\"/><w:szCs w:val=\"{size}\"/></w:rPr><w:t xml:space=\"preserve\">{X(text)}</w:t></w:r>";

    static string P(string text, string? style = null, int size = 21, string color = Ink, bool bold = false, bool italics = false,
        int before = 0, int after = 120, bool keepNext = false, bool pageBreak = false, string align = "left") =>
        "<w:p><w:pPr>" + (style != null ? $"<w:pStyle w:val=\"{style}\"/>" : "") + (keepNext ? "<w:keepNext/>" : "") + (pageBreak ? "<w:pageBreakBefore/>" : "")
        + $"<w:spacing w:before=\"{before}\" w:after=\"{after}\"/><w:jc w:val=\"{align}\"/></w:pPr>" + Run(text, size, color, bold, italics) + "</w:p>";

    static string Table(string[] header, IEnumerable<CellSpec[]> rows, int[] widths, int[] numeric)
    {
        string border(string side) => $"<w:{side} w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"{Line}\"/>";
        var b = new StringBuilder("<w:tbl><w:tblPr><w:tblW w:w=\"5000\" w:type=\"pct\"/><w:tblBorders>");
        foreach (var s in new[] { "top", "left", "bottom", "right", "insideH", "insideV" }) b.Append(border(s));
        b.Append("</w:tblBorders><w:tblLayout w:type=\"autofit\"/></w:tblPr><w:tblGrid>");
        foreach (var w in widths) b.Append($"<w:gridCol w:w=\"{w * 100}\"/>");
        b.Append("</w:tblGrid>");
        string tc(CellSpec c, int i, int size)
        {
            bool right = c.Right ?? numeric.Contains(i);
            return $"<w:tc><w:tcPr><w:tcW w:w=\"{widths[Math.Min(i, widths.Length - 1)] * 50}\" w:type=\"pct\"/>"
                + (c.Fill != null ? $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{c.Fill}\"/>" : "")
                + "<w:tcMar><w:top w:w=\"70\" w:type=\"dxa\"/><w:left w:w=\"110\" w:type=\"dxa\"/><w:bottom w:w=\"70\" w:type=\"dxa\"/><w:right w:w=\"110\" w:type=\"dxa\"/></w:tcMar></w:tcPr>"
                + $"<w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"0\"/><w:jc w:val=\"{(right ? "right" : "left")}\"/></w:pPr>{Run(c.Text, size, Ink, c.Bold)}</w:p></w:tc>";
        }
        b.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr>");
        for (int i = 0; i < header.Length; i++) b.Append(tc(new CellSpec(header[i], true, HeadFill), i, 19));
        b.Append("</w:tr>");
        foreach (var r in rows)
        {
            b.Append("<w:tr>");
            for (int i = 0; i < r.Length; i++) b.Append(tc(r[i], i, 20));
            b.Append("</w:tr>");
        }
        return b.Append("</w:tbl>").ToString();
    }

    const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    static byte[] Package(string body)
    {
        var footer = $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:ftr xmlns:w=\"{W}\"><w:p><w:pPr><w:jc w:val=\"right\"/></w:pPr>"
            + Run("Evaluation pattern  ·  page ", 16, Muted)
            + $"<w:r><w:rPr><w:rFonts w:ascii=\"{Font}\" w:hAnsi=\"{Font}\"/><w:color w:val=\"{Muted}\"/><w:sz w:val=\"16\"/></w:rPr><w:fldChar w:fldCharType=\"begin\"/></w:r>"
            + $"<w:r><w:rPr><w:rFonts w:ascii=\"{Font}\" w:hAnsi=\"{Font}\"/><w:color w:val=\"{Muted}\"/><w:sz w:val=\"16\"/></w:rPr><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r>"
            + $"<w:r><w:rPr><w:rFonts w:ascii=\"{Font}\" w:hAnsi=\"{Font}\"/><w:color w:val=\"{Muted}\"/><w:sz w:val=\"16\"/></w:rPr><w:fldChar w:fldCharType=\"separate\"/></w:r>"
            + Run("1", 16, Muted)
            + $"<w:r><w:rPr><w:rFonts w:ascii=\"{Font}\" w:hAnsi=\"{Font}\"/><w:color w:val=\"{Muted}\"/><w:sz w:val=\"16\"/></w:rPr><w:fldChar w:fldCharType=\"end\"/></w:r></w:p></w:ftr>";
        var document = $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"{W}\" xmlns:r=\"{R}\"><w:body>{body}"
            + "<w:sectPr><w:footerReference w:type=\"default\" r:id=\"rIdFooter\"/><w:pgSz w:w=\"11906\" w:h=\"16838\"/>"
            + "<w:pgMar w:top=\"1000\" w:right=\"1000\" w:bottom=\"1000\" w:left=\"1000\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";
        var styles = $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:styles xmlns:w=\"{W}\">"
            + $"<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"{Font}\" w:hAnsi=\"{Font}\" w:cs=\"{Font}\" w:eastAsia=\"{Font}\"/><w:color w:val=\"{Ink}\"/><w:sz w:val=\"21\"/><w:szCs w:val=\"21\"/></w:rPr></w:rPrDefault><w:pPrDefault/></w:docDefaults>"
            + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>"
            + "<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/></w:style>"
            + "<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:outlineLvl w:val=\"0\"/></w:pPr></w:style>"
            + "<w:style w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"><w:name w:val=\"Normal Table\"/><w:tblPr><w:tblInd w:w=\"0\" w:type=\"dxa\"/><w:tblCellMar><w:left w:w=\"108\" w:type=\"dxa\"/><w:right w:w=\"108\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>"
            + "</w:styles>";
        string created = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv);
        var files = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
                + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>"
                + "<Override PartName=\"/word/footer1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml\"/>"
                + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/></Types>",
            ["_rels/.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/></Relationships>",
            ["word/_rels/document.xml.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rIdStyles\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
                + "<Relationship Id=\"rIdFooter\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer\" Target=\"footer1.xml\"/></Relationships>",
            ["docProps/core.xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
                + $"<dc:title>Evaluation pattern</dc:title><dc:creator>Personal Command Center</dc:creator><dcterms:created xsi:type=\"dcterms:W3CDTF\">{created}</dcterms:created></cp:coreProperties>",
            ["word/document.xml"] = document,
            ["word/styles.xml"] = styles,
            ["word/footer1.xml"] = footer,
        };
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, xml) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
        return ms.ToArray();
    }
}
