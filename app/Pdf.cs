using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Kvytantsii;

/// Тонка обгортка над PDFium. Викликати лише з одного потоку: PDFium не потокобезпечний.
static class Pdf
{
    [DllImport("pdfium")] static extern void FPDF_InitLibrary();
    [DllImport("pdfium")] static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, IntPtr password);
    [DllImport("pdfium")] static extern void FPDF_CloseDocument(IntPtr doc);
    [DllImport("pdfium")] static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport("pdfium")] static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
    [DllImport("pdfium")] static extern void FPDF_ClosePage(IntPtr page);
    [DllImport("pdfium")] static extern float FPDF_GetPageWidthF(IntPtr page);
    [DllImport("pdfium")] static extern float FPDF_GetPageHeightF(IntPtr page);
    [DllImport("pdfium")] static extern IntPtr FPDFBitmap_CreateEx(int w, int h, int format, IntPtr scan0, int stride);
    [DllImport("pdfium")] static extern int FPDFBitmap_FillRect(IntPtr bmp, int x, int y, int w, int h, uint color);
    [DllImport("pdfium")] static extern void FPDFBitmap_Destroy(IntPtr bmp);
    [DllImport("pdfium")] static extern void FPDF_RenderPageBitmap(IntPtr bmp, IntPtr page, int x, int y, int w, int h, int rotate, int flags);

    const int FormatBgrx = 3, RenderAnnotations = 1;
    const int MaxSide = 4000;

    static Pdf() => FPDF_InitLibrary();

    public static int PageCount(byte[] file) => WithDocument(file, FPDF_GetPageCount);

    /// Сторінка без білих полів, щоб текст на чверті аркуша був якомога більший.
    public static Bitmap Render(byte[] file, int index, float dpi) => WithDocument(file, doc =>
    {
        var page = FPDF_LoadPage(doc, index);
        if (page == IntPtr.Zero) throw new InvalidDataException("Не вдалося прочитати сторінку PDF.");
        try
        {
            float wPt = FPDF_GetPageWidthF(page), hPt = FPDF_GetPageHeightF(page);
            dpi = Math.Min(dpi, MaxSide * 72 / Math.Max(wPt, hPt));
            int w = Math.Max(1, (int)(wPt * dpi / 72)), h = Math.Max(1, (int)(hPt * dpi / 72));
            using var full = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            var bits = full.LockBits(new(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
            Rectangle content;
            try
            {
                var target = FPDFBitmap_CreateEx(w, h, FormatBgrx, bits.Scan0, bits.Stride);
                if (target == IntPtr.Zero) throw new OutOfMemoryException();
                FPDFBitmap_FillRect(target, 0, 0, w, h, 0xFFFFFFFF);
                FPDF_RenderPageBitmap(target, page, 0, 0, w, h, 0, RenderAnnotations);
                FPDFBitmap_Destroy(target);
                content = ContentBounds(bits);
            }
            finally { full.UnlockBits(bits); }

            int pad = (int)(dpi / 12);
            content.Inflate(pad, pad);
            content.Intersect(new(0, 0, w, h));
            var cropped = full.Clone(content, PixelFormat.Format24bppRgb);
            cropped.SetResolution(dpi, dpi);
            return cropped;
        }
        finally { FPDF_ClosePage(page); }
    });

    static unsafe Rectangle ContentBounds(BitmapData bits)
    {
        int left = bits.Width, top = bits.Height, right = -1, bottom = -1;
        for (int y = 0; y < bits.Height; y++)
        {
            byte* row = (byte*)bits.Scan0 + y * bits.Stride;
            for (int x = 0; x < bits.Width; x++)
            {
                if (row[x * 4] >= 245 && row[x * 4 + 1] >= 245 && row[x * 4 + 2] >= 245) continue;
                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                bottom = y;
            }
        }
        return right < 0 ? new(0, 0, bits.Width, bits.Height) : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    static T WithDocument<T>(byte[] file, Func<IntPtr, T> use)
    {
        var pin = GCHandle.Alloc(file, GCHandleType.Pinned);
        try
        {
            var doc = FPDF_LoadMemDocument(pin.AddrOfPinnedObject(), file.Length, IntPtr.Zero);
            if (doc == IntPtr.Zero) throw new InvalidDataException("Файл пошкоджений або захищений паролем.");
            try { return use(doc); }
            finally { FPDF_CloseDocument(doc); }
        }
        finally { pin.Free(); }
    }
}
