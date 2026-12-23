using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO.Compression;

namespace Kvytantsii;

record PageRef(byte[] File, int Index);

/// Аркуш А4, на якому 2×2 квитанції: для принтера і для Word.
static class Sheet
{
    public const int PerSheet = 4;
    const float Dpi = 300;
    const float MarginMm = 6, CellWidthMm = 99, CellHeightMm = 141, PadMm = 3;

    public static int Count(int pages) => (pages + PerSheet - 1) / PerSheet;

    /// Розмір квитанції в мм: зменшена, щоб влізла в чверть, але ніколи не збільшена.
    public static SizeF Fit(Bitmap image)
    {
        float w = image.Width / image.HorizontalResolution * 25.4f, h = image.Height / image.VerticalResolution * 25.4f;
        float k = Math.Min(1, Math.Min((CellWidthMm - 2 * PadMm) / w, (CellHeightMm - 2 * PadMm) / h));
        return new(w * k, h * k);
    }

    public static void Print(IReadOnlyList<PageRef> pages, string printer)
    {
        using var doc = new PrintDocument { DocumentName = "Квитанції", PrintController = new StandardPrintController() };
        doc.PrinterSettings.PrinterName = printer;
        foreach (PaperSize size in doc.PrinterSettings.PaperSizes)
            if (size.Kind == PaperKind.A4) { doc.DefaultPageSettings.PaperSize = size; break; }
        doc.DefaultPageSettings.Landscape = false;

        int next = 0;
        doc.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            g.PageUnit = GraphicsUnit.Millimeter;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            // Початок координат принтера зсунутий на поле, де він не може друкувати.
            g.TranslateTransform(-e.PageSettings.HardMarginX * 0.254f, -e.PageSettings.HardMarginY * 0.254f);
            float w = e.PageBounds.Width * 0.254f, h = e.PageBounds.Height * 0.254f;

            using (var pen = new Pen(Color.Gray, 0.2f) { DashStyle = DashStyle.Dash })
            {
                g.DrawLine(pen, w / 2, MarginMm, w / 2, h - MarginMm);
                g.DrawLine(pen, MarginMm, h / 2, w - MarginMm, h / 2);
            }
            for (int cell = 0; cell < PerSheet && next < pages.Count; cell++, next++)
            {
                using var image = Pdf.Render(pages[next].File, pages[next].Index, Dpi);
                var size = Fit(image);
                float x = w / 2 + (cell % 2 == 0 ? -CellWidthMm : 0) + (CellWidthMm - size.Width) / 2;
                float y = h / 2 + (cell / 2 == 0 ? -CellHeightMm : 0) + PadMm;
                g.DrawImage(image, x, y, size.Width, size.Height);
            }
            e.HasMorePages = next < pages.Count;
        };
        doc.Print();
    }

    /// Мінімальний .docx: одна таблиця з двох колонок, два рядки якої займають рівно сторінку.
    public static void SaveDocx(IReadOnlyList<PageRef> pages, string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Text(string name, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + xml);
        }
        static long Emu(float mm) => (long)(mm * 36000);
        static int Twips(float mm) => (int)(mm * 1440 / 25.4f);

        var cells = new List<string>();
        for (int i = 0; i < pages.Count; i++)
        {
            using var image = Pdf.Render(pages[i].File, pages[i].Index, Dpi);
            using (var stream = zip.CreateEntry($"word/media/{i + 1}.png", CompressionLevel.NoCompression).Open())
            using (var png = new MemoryStream())
            {
                image.Save(png, ImageFormat.Png);
                png.WriteTo(stream);
            }
            var size = Fit(image);
            var extent = $"cx=\"{Emu(size.Width)}\" cy=\"{Emu(size.Height)}\"";
            cells.Add($"""
                <w:r><w:drawing><wp:inline distT="0" distB="0" distL="0" distR="0"><wp:extent {extent}/><wp:docPr id="{i + 1}" name="Квитанція {i + 1}"/>
                <a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture"><pic:pic>
                <pic:nvPicPr><pic:cNvPr id="{i + 1}" name="{i + 1}.png"/><pic:cNvPicPr/></pic:nvPicPr>
                <pic:blipFill><a:blip r:embed="rId{i + 1}"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>
                <pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext {extent}/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr>
                </pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>
                """);
        }
        if (cells.Count % 2 == 1) cells.Add("");

        var rows = string.Concat(cells.Chunk(2).Select(pair =>
            $"""<w:tr><w:trPr><w:cantSplit/><w:trHeight w:val="{Twips(CellHeightMm)}" w:hRule="exact"/></w:trPr>""" +
            string.Concat(pair.Select(c => $"""<w:tc><w:tcPr><w:tcW w:w="{Twips(CellWidthMm)}" w:type="dxa"/></w:tcPr><w:p><w:pPr><w:spacing w:before="{Twips(PadMm)}" w:after="0"/><w:jc w:val="center"/></w:pPr>{c}</w:p></w:tc>""")) +
            "</w:tr>"));
        const string Dashed = """w:val="dashed" w:sz="4" w:space="0" w:color="808080"/>""";
        Text("word/document.xml", $"""
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture"><w:body>
            <w:tbl><w:tblPr><w:tblW w:w="{2 * Twips(CellWidthMm)}" w:type="dxa"/><w:tblBorders><w:insideH {Dashed}<w:insideV {Dashed}</w:tblBorders><w:tblLayout w:type="fixed"/><w:tblCellMar><w:left w:w="0" w:type="dxa"/><w:right w:w="0" w:type="dxa"/></w:tblCellMar></w:tblPr>
            <w:tblGrid><w:gridCol w:w="{Twips(CellWidthMm)}"/><w:gridCol w:w="{Twips(CellWidthMm)}"/></w:tblGrid>{rows}</w:tbl>
            <w:p><w:pPr><w:spacing w:before="0" w:after="0" w:line="20" w:lineRule="exact"/><w:rPr><w:sz w:val="2"/></w:rPr></w:pPr></w:p>
            <w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="{Twips(MarginMm)}" w:right="{Twips(MarginMm)}" w:bottom="{Twips(MarginMm)}" w:left="{Twips(MarginMm)}" w:header="0" w:footer="0" w:gutter="0"/></w:sectPr>
            </w:body></w:document>
            """);
        Text("word/_rels/document.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""" +
            string.Concat(pages.Select((_, i) => $"""<Relationship Id="rId{i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="media/{i + 1}.png"/>""")) + "</Relationships>");
        Text("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        Text("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="png" ContentType="image/png"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
    }
}
