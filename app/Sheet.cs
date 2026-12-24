using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO.Compression;

namespace Kvytantsii;

record PageRef(byte[] File, int Index);

/// Аркуш А4 на 5 квитанцій: ліворуч два високі місця, праворуч три нижчі. Для принтера і для Word.
static class Sheet
{
    const float Dpi = 300, PageWidth = 210, PageHeight = 297, Margin = 6, Pad = 3;
    const float CellWidth = PageWidth / 2 - Margin, Tall = (PageHeight - 2 * Margin) / 2, Low = (PageHeight - 2 * Margin) / 3;

    /// Місця на аркуші в мм, спершу високі.
    public static readonly RectangleF[] Cells =
    [
        new(Margin, Margin, CellWidth, Tall), new(Margin, Margin + Tall, CellWidth, Tall),
        new(PageWidth / 2, Margin, CellWidth, Low), new(PageWidth / 2, Margin + Low, CellWidth, Low), new(PageWidth / 2, Margin + 2 * Low, CellWidth, Low),
    ];

    public static int Count(int pages) => (pages + Cells.Length - 1) / Cells.Length;

    /// Де в мм лежить квитанція: зменшена, щоб влізла у своє місце, але ніколи не збільшена.
    public static RectangleF Place(Bitmap image, RectangleF cell)
    {
        float w = image.Width / image.HorizontalResolution * 25.4f, h = image.Height / image.VerticalResolution * 25.4f;
        float k = Math.Min(1, Math.Min((cell.Width - 2 * Pad) / w, (cell.Height - 2 * Pad) / h));
        return new(cell.X + (cell.Width - w * k) / 2, cell.Y + Pad, w * k, h * k);
    }

    /// Квитанції одного аркуша на своїх місцях. Найвищі стають у високі місця, щоб текст був якомога більший.
    static void ForEach(IEnumerable<PageRef> sheet, Action<Bitmap, RectangleF> draw)
    {
        var images = new List<Bitmap>();
        try
        {
            foreach (var page in sheet) images.Add(Pdf.Render(page.File, page.Index, Dpi));
            foreach (var (image, cell) in images.OrderByDescending(i => (float)i.Height / i.Width).Zip(Cells)) draw(image, Place(image, cell));
        }
        finally { images.ForEach(i => i.Dispose()); }
    }

    /// k: скільки одиниць малювання в одному міліметрі.
    static void DrawCutLines(Graphics g, float k)
    {
        using var pen = new Pen(Color.Gray, 0.2f * k) { DashStyle = DashStyle.Dash };
        g.DrawLine(pen, PageWidth / 2 * k, Margin * k, PageWidth / 2 * k, (PageHeight - Margin) * k);
        foreach (var cell in Cells.Where(c => c.Y > Margin)) g.DrawLine(pen, cell.X * k, cell.Y * k, cell.Right * k, cell.Y * k);
    }

    public const int BlankCount = 22;
    public const float BlankHeight = (PageHeight - 2 * Margin) / BlankCount;

    /// Підписи бланка і де в мм кожен починається.
    static readonly (string Label, float X)[] BlankFields = [("Послуга", 0), ("Рік", 60), ("Місяць", 86), ("Показники", 130)];

    /// Аркуш вузьких смужок, які заповнюють від руки. Ріжуться лише впоперек.
    public static void DrawBlanks(Graphics g)
    {
        using var font = new Font("Segoe UI", 4, GraphicsUnit.World);
        using var line = new Pen(Color.Black, 0.25f);
        using var cut = new Pen(Color.Gray, 0.2f) { DashStyle = DashStyle.Dash };
        const float Left = Margin + Pad, Right = PageWidth - Margin - Pad, Gap = 3;
        for (int i = 0; i < BlankCount; i++)
        {
            float top = Margin + i * BlankHeight, baseline = top + BlankHeight - 3;
            if (i > 0) g.DrawLine(cut, Margin, top, PageWidth - Margin, top);
            for (int f = 0; f < BlankFields.Length; f++)
            {
                var (label, x) = BlankFields[f];
                float end = f + 1 < BlankFields.Length ? Left + BlankFields[f + 1].X - Gap : Right;
                var size = g.MeasureString(label, font);
                g.DrawString(label, font, Brushes.Black, Left + x, baseline + 1 - size.Height);
                g.DrawLine(line, Left + x + size.Width, baseline, end, baseline);
            }
        }
    }

    public static void PrintBlanks(string printer) => Print([DrawBlanks], printer);

    public static void Print(IReadOnlyList<PageRef> pages, string printer) =>
        Print(pages.Chunk(Cells.Length).Select(sheet => (Action<Graphics>)(g =>
        {
            DrawCutLines(g, 1);
            ForEach(sheet, (image, place) => DrawImage(g, image, place));
        })), printer);

    /// Крайні точки картинки можуть надрукуватися темною лінією, тому обрізаємо по краю 0,2 мм: там біле поле.
    static void DrawImage(Graphics g, Bitmap image, RectangleF place)
    {
        g.SetClip(RectangleF.Inflate(place, -0.2f, -0.2f));
        g.DrawImage(image, place);
        g.ResetClip();
    }

    static void Print(IEnumerable<Action<Graphics>> drawSheets, string printer)
    {
        using var doc = new PrintDocument { DocumentName = "Квитанції", PrintController = new StandardPrintController() };
        doc.PrinterSettings.PrinterName = printer;
        foreach (PaperSize size in doc.PrinterSettings.PaperSizes)
            if (size.Kind == PaperKind.A4) { doc.DefaultPageSettings.PaperSize = size; break; }
        doc.DefaultPageSettings.Landscape = false;

        var sheets = new Queue<Action<Graphics>>(drawSheets);
        doc.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            g.PageUnit = GraphicsUnit.Millimeter;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            // Початок координат принтера зсунутий на поле, де він не може друкувати. Аркуш не А4: друкуємо посередині.
            g.TranslateTransform((e.PageBounds.Width / 2f - e.PageSettings.HardMarginX) * 0.254f - PageWidth / 2, (e.PageBounds.Height / 2f - e.PageSettings.HardMarginY) * 0.254f - PageHeight / 2);
            sheets.Dequeue()(g);
            e.HasMorePages = sheets.Count > 0;
        };
        doc.Print();
    }

    /// Мінімальний .docx: картинки стоять на тих самих місцях сторінки, що й під час друку.
    public static void SaveDocx(IReadOnlyList<PageRef> pages, string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Text(string name, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + xml);
        }
        void Media(int id, Bitmap image)
        {
            using var png = new MemoryStream();
            image.Save(png, ImageFormat.Png);
            using var stream = zip.CreateEntry($"word/media/{id}.png", CompressionLevel.NoCompression).Open();
            png.WriteTo(stream);
        }
        static long Emu(float mm) => (long)(mm * 36000);

        int shapes = 0;
        string Picture(int media, RectangleF place, bool behind)
        {
            int id = ++shapes;
            var extent = $"cx=\"{Emu(place.Width)}\" cy=\"{Emu(place.Height)}\"";
            return $"""
                <w:r><w:drawing><wp:anchor distT="0" distB="0" distL="0" distR="0" simplePos="0" relativeHeight="{id}" behindDoc="{(behind ? 1 : 0)}" locked="0" layoutInCell="1" allowOverlap="1"><wp:simplePos x="0" y="0"/>
                <wp:positionH relativeFrom="page"><wp:posOffset>{Emu(place.X)}</wp:posOffset></wp:positionH><wp:positionV relativeFrom="page"><wp:posOffset>{Emu(place.Y)}</wp:posOffset></wp:positionV>
                <wp:extent {extent}/><wp:wrapNone/><wp:docPr id="{id}" name="{(behind ? "Лінії розрізання" : "Квитанція")} {id}"/>
                <a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture"><pic:pic>
                <pic:nvPicPr><pic:cNvPr id="{id}" name="{media}.png"/><pic:cNvPicPr/></pic:nvPicPr>
                <pic:blipFill><a:blip r:embed="rId{media}"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>
                <pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext {extent}/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr>
                </pic:pic></a:graphicData></a:graphic></wp:anchor></w:drawing></w:r>
                """;
        }

        using (var lines = new Bitmap((int)(PageWidth / 25.4f * Dpi), (int)(PageHeight / 25.4f * Dpi)))
        {
            using (var g = Graphics.FromImage(lines)) DrawCutLines(g, Dpi / 25.4f);
            Media(1, lines);
        }
        int media = 1;
        var sheets = pages.Chunk(Cells.Length).Select((sheet, i) =>
        {
            var runs = Picture(1, new(0, 0, PageWidth, PageHeight), behind: true);
            ForEach(sheet, (image, place) => { Media(++media, image); runs += Picture(media, place, behind: false); });
            return $"""<w:p><w:pPr>{(i > 0 ? "<w:pageBreakBefore/>" : "")}<w:spacing w:before="0" w:after="0"/></w:pPr>{runs}</w:p>""";
        });
        Text("word/document.xml", $"""
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture"><w:body>
            {string.Concat(sheets)}
            <w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="720" w:right="720" w:bottom="720" w:left="720" w:header="0" w:footer="0" w:gutter="0"/></w:sectPr>
            </w:body></w:document>
            """);
        Text("word/_rels/document.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""" +
            string.Concat(Enumerable.Range(1, media).Select(i => $"""<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="media/{i}.png"/>""")) + "</Relationships>");
        Text("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        Text("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="png" ContentType="image/png"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
    }
}
