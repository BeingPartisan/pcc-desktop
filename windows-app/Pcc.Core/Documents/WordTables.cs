// Reads the tables out of a Word (.docx) file, each with the last line of text written above it
// (its heading), in document order: the same as Electron PCC's word-tables.js. Used to import an
// evaluation pattern exported by PCC (or any schedule kept as a Word table). Text only.
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Pcc.Core.Documents;

public sealed record WordTable(string Heading, List<List<string>> Rows);

public static partial class WordTables
{
    [GeneratedRegex(@"<w:tbl>[\s\S]*?</w:tbl>|<w:p[ >][\s\S]*?</w:p>")] private static partial Regex Parts();
    [GeneratedRegex(@"<w:tr[ >][\s\S]*?</w:tr>")] private static partial Regex Rows();
    [GeneratedRegex(@"<w:tc>[\s\S]*?</w:tc>")] private static partial Regex Cells();
    [GeneratedRegex(@"<w:t(?:\s[^>]*)?>([\s\S]*?)</w:t>|<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"<w:body>([\s\S]*)</w:body>")] private static partial Regex Body();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"&#(\d+);")] private static partial Regex DecNum();
    [GeneratedRegex(@"&#x([0-9a-f]+);", RegexOptions.IgnoreCase)] private static partial Regex HexNum();

    static string Decode(string s)
    {
        s = s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'");
        s = DecNum().Replace(s, m => ((char)int.Parse(m.Groups[1].Value)).ToString());
        s = HexNum().Replace(s, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        return s.Replace("&amp;", "&");
    }

    // JavaScript's \s also covers no-break spaces and the like; .NET's \s does too.
    static string TextOf(string xml) =>
        Space().Replace(Decode(Tags().Replace(xml.Replace("<w:tab/>", "\t").Replace("<w:br/>", " ").Replace("</w:p>", " "),
            m => m.Groups[1].Success ? m.Groups[1].Value : "")), " ").Trim();

    public static List<WordTable> Read(Stream docx)
    {
        string xml;
        try
        {
            using var zip = new ZipArchive(docx, ZipArchiveMode.Read);
            var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("This doesn't look like a Word document");
            using var r = new StreamReader(entry.Open());
            xml = r.ReadToEnd();
        }
        catch (InvalidDataException ex) when (ex.Message.StartsWith("This doesn't")) { throw; }
        catch (InvalidDataException) { throw new InvalidDataException("This doesn't look like a Word document"); }

        var bm = Body().Match(xml);
        var body = bm.Success ? bm.Groups[1].Value : xml;
        var output = new List<WordTable>();
        string last = "";
        foreach (Match part in Parts().Matches(body))
        {
            if (part.Value.StartsWith("<w:tbl>"))
            {
                var rows = Rows().Matches(part.Value)
                    .Select(tr => Cells().Matches(tr.Value).Select(c => TextOf(c.Value)).ToList())
                    .Where(cells => cells.Any(c => c != "")).ToList();
                if (rows.Count > 0) output.Add(new WordTable(last, rows));
            }
            else
            {
                var t = TextOf(part.Value);
                if (t != "") last = t;
            }
        }
        return output;
    }
}
