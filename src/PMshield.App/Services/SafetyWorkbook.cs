using System.IO;
using System.IO.Packaging;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace PMshield.App.Services;

internal static class SafetyWorkbook
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    internal static void Save(string path, SafetyReport report)
    {
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Guid.NewGuid() + ".tmp");
        try
        {
            using (var package = Package.Open(temp, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                var book = Part(package, "/xl/workbook.xml", "sheet.main");
                package.CreateRelationship(book.Uri, TargetMode.Internal, Rel + "officeDocument");
                var styles = Part(package, "/xl/styles.xml", "styles");
                book.CreateRelationship(styles.Uri, TargetMode.Internal, Rel + "styles", "styles");
                using (var stream = styles.GetStream()) Styles().Save(stream);
                var sheets = new XElement(S + "sheets");
                int number = 0;
                foreach (var table in SafetyTable.From(report))
                {
                    number++;
                    string id = "sheet" + number;
                    var sheet = Part(package, "/xl/worksheets/" + id + ".xml", "worksheet");
                    book.CreateRelationship(sheet.Uri, TargetMode.Internal, Rel + "worksheet", id);
                    string title = number + " " + table.Title;
                    foreach (char c in new[] { '[', ']', ':', '*', '?', '/', '\\' }) title = title.Replace(c, ' ');
                    if (title.Length > 31) title = title[..31];
                    sheets.Add(new XElement(S + "sheet", new XAttribute("name", title), new XAttribute("sheetId", number),
                        new XAttribute(XNamespace.Get(Rel.TrimEnd('/')) + "id", id)));
                    using var output = sheet.GetStream();
                    using var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
                    WriteSheet(writer, report, table);
                }
                using (var stream = book.GetStream())
                    new XElement(S + "workbook", sheets).Save(stream);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static PackagePart Part(Package p, string path, string type) =>
        p.CreatePart(new Uri(path, UriKind.Relative), Mime + type + "+xml", CompressionOption.Normal);

    private static XElement Styles()
    {
        XElement font(string color, bool bold) => new(S + "font", bold ? new XElement(S + "b") : null,
            new XElement(S + "sz", new XAttribute("val", 11)), new XElement(S + "color", new XAttribute("rgb", color)),
            new XElement(S + "name", new XAttribute("val", "Calibri")));
        XElement fill(string pattern, string? color = null) => new(S + "fill", new XElement(S + "patternFill",
            new XAttribute("patternType", pattern), color == null ? null : new XElement(S + "fgColor", new XAttribute("rgb", color))));
        XElement format(int fontId, int fillId) => new(S + "xf", new XAttribute("fontId", fontId), new XAttribute("fillId", fillId),
            new XAttribute("borderId", 0), new XAttribute("numFmtId", 0), new XAttribute("xfId", 0), new XAttribute("applyAlignment",1),
            new XElement(S + "alignment", new XAttribute("vertical","top"),new XAttribute("wrapText",1)));
        return new(S + "styleSheet",
            new XElement(S + "fonts", new XAttribute("count", 3), font("FF222222", false), font("FFFFFFFF", true), font("FF222222", true)),
            new XElement(S + "fills", new XAttribute("count", 7), fill("none"), fill("gray125"), fill("solid","FF31465B"),
                fill("solid","FFFFC8C8"), fill("solid","FFFFE1A8"), fill("solid","FFE5E7EB"), fill("solid","FFCEE9FF")),
            new XElement(S + "borders", new XAttribute("count",1), new XElement(S + "border")),
            new XElement(S + "cellStyleXfs", new XAttribute("count",1), new XElement(S + "xf")),
            new XElement(S + "cellXfs", new XAttribute("count",6), format(0,0),format(1,2),format(2,3),format(2,4),format(2,5),format(2,6)),
            new XElement(S + "cellStyles", new XAttribute("count",1), new XElement(S + "cellStyle",
                new XAttribute("name","Normal"),new XAttribute("xfId",0),new XAttribute("builtinId",0))));
    }

    private static void WriteSheet(XmlWriter xml, SafetyReport report, SafetyTable table)
    {
        xml.WriteStartElement("worksheet", S.NamespaceName);
        new XElement(S+"sheetViews", new XElement(S+"sheetView", new XAttribute("workbookViewId",0),
            new XElement(S+"pane", new XAttribute("ySplit",3),new XAttribute("topLeftCell","A4"),
                new XAttribute("activePane","bottomLeft"),new XAttribute("state","frozen")))).WriteTo(xml);
        int[] widths = table.Headers.Select((_, i) => i == 0 ? 25 : 48).ToArray();
        new XElement(S+"cols",widths.Select((w,i)=>new XElement(S+"col",new XAttribute("min",i+1),
            new XAttribute("max",i+1),new XAttribute("width",w),new XAttribute("customWidth",1)))).WriteTo(xml);
        xml.WriteStartElement("sheetData", S.NamespaceName);
        int index = 0;
        void Row(string[] values, int style, bool wholeRow = false)
        {
            index++;
            if (index > 1048576) throw new IOException("Quá nhiều dòng cho một trang Excel.");
            var row = new XElement(S+"row", new XAttribute("r",index));
            for (int i=0; i<values.Length; i++)
            {
                // Inline strings keep filenames and event messages literal, including leading '='.
                var text = new StringBuilder();
                foreach (var rune in values[i].EnumerateRunes())
                {
                    if (rune.IsBmp && !XmlConvert.IsXmlChar((char)rune.Value)) continue;
                    if (text.Length + rune.Utf16SequenceLength > 32767) break;
                    text.Append(rune.ToString());
                }
                row.Add(new XElement(S+"c",new XAttribute("r",$"{(char)('A'+i)}{index}"),new XAttribute("t","inlineStr"),
                    new XAttribute("s",wholeRow || i==0 ? style : 0),new XElement(S+"is",new XElement(S+"t", text.ToString()))));
            }
            row.WriteTo(xml);
        }
        Row(["PMshield", table.Title, report.Started.ToString("dd/MM/yyyy HH:mm")],1,true);
        Row(["Khoảng xem hoạt động", report.Days + " ngày"],0);
        Row(table.Headers,1,true);
        foreach (var row in table.Rows) Row(row.Cells, table.HasAssessment && row.Priority < 4 ? row.Priority+2 : 0);
        xml.WriteEndElement();
        new XElement(S+"autoFilter",new XAttribute("ref",$"A3:{(char)(65+table.Headers.Length-1)}{index}")).WriteTo(xml);
        xml.WriteEndElement();
    }
}
