using System.IO.Compression;

namespace Kvytantsii;

/// Запуск: Tests.exe папка-з-pdf результат.docx
static class Tests
{
    static int Main(string[] args)
    {
        void Check(bool ok, string what) { if (!ok) throw new Exception("FAIL: " + what); Console.WriteLine("ok: " + what); }

        Check(string.Join(" ", new[] { 1, 2, 5, 11, 12, 21, 22 }.Select(n => Program.Plural(n, "a", "b", "c"))) == "a b c c c a b", "plural");
        Check(Sheet.Count(1) == 1 && Sheet.Count(5) == 1 && Sheet.Count(6) == 2 && Sheet.Count(0) == 0, "sheet count");
        Check(Sheet.Cells.Length == 5 && Sheet.Cells.All(new RectangleF(5, 5, 200, 287).Contains)
            && Sheet.Cells.All(a => Sheet.Cells.All(b => a == b || RectangleF.Intersect(a, b) is { Width: < 0.01f } or { Height: < 0.01f })), "5 places on the page, none overlap");

        const int Scale = 4; // пікселів на міліметр
        using (var blanks = new Bitmap(210 * Scale, 297 * Scale))
        {
            using (var g = Graphics.FromImage(blanks))
            {
                g.Clear(Color.White);
                g.ScaleTransform(Scale, Scale);
                Sheet.DrawBlanks(g);
            }
            bool Ink(RectangleF mm)
            {
                for (int y = (int)(mm.Y * Scale); y < mm.Bottom * Scale; y++)
                    for (int x = (int)(mm.X * Scale); x < mm.Right * Scale; x++)
                        if (blanks.GetPixel(x, y).R < 128) return true;
                return false;
            }
            Check(Enumerable.Range(0, Sheet.BlankCount).Select(i => 6 + i * Sheet.BlankHeight).All(top =>
                new[] { 1, 11.5f }.All(row => Ink(new(9, top + row, 15, 9.5f)) && Ink(new(195, top + row, 5, 9.5f)))
                && !Ink(new(9, top + 21, 190, 2)))
                && !Ink(new(0, 0, 5, 297)) && !Ink(new(205, 0, 5, 297)) && !Ink(new(0, 292, 210, 5)), "two full rows in every blank, inside the page");
        }

        var pages = new List<PageRef>();
        foreach (var path in Directory.GetFiles(args[0], "*.pdf").Order())
        {
            var file = File.ReadAllBytes(path);
            int n;
            try { n = Pdf.PageCount(file); } catch (InvalidDataException) { Console.WriteLine("rejected: " + Path.GetFileName(path)); continue; }
            for (int i = 0; i < n; i++)
            {
                using var image = Pdf.Render(file, i, 150);
                Check(Sheet.Cells.All(c => c.Contains(Sheet.Place(image, c))), $"{Path.GetFileName(path)} p{i + 1} fits every place");
                pages.Add(new(file, i));
            }
        }
        File.Delete(args[1]);
        Sheet.SaveDocx(pages, args[1]);
        using var zip = ZipFile.OpenRead(args[1]);
        Check(zip.Entries.Count(e => e.FullName.EndsWith(".png")) == pages.Count + 1, $"docx has {pages.Count} receipts and the cut lines");
        TestUpdater(Check);
        return 0;
    }

    static void TestUpdater(Action<bool, string> check)
    {
        byte[] build = [1, 2, 3];
        string tag = "v1.0.7", digest = "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(build));
        using var http = new HttpClient(new FakeGitHub(url => url.EndsWith("/latest")
            ? System.Text.Encoding.UTF8.GetBytes($$"""{"tag_name":"{{tag}}","assets":[{"name":"Kvytantsii.exe","browser_download_url":"http://test/exe","digest":"{{digest}}"}]}""")
            : build));

        // Підмінюємо файл, який саме виконується, як у справжній програмі.
        var dir = Directory.CreateTempSubdirectory().FullName;
        var exe = Path.Combine(dir, "Квитанції.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        var original = File.ReadAllBytes(exe);
        using var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 30 127.0.0.1") { RedirectStandardOutput = true })!;
        bool Run(string current) => Updater.Run(http, exe, new(current)).GetAwaiter().GetResult();

        check(!Run("1.0.7.0") && !Run("1.1.0.0") && File.ReadAllBytes(exe).SequenceEqual(original), "no update when current");
        var good = digest;
        digest = "sha256:00";
        bool refused = false;
        try { Run("1.0.6.0"); } catch (InvalidDataException) { refused = true; }
        check(refused && File.ReadAllBytes(exe).SequenceEqual(original), "bad download refused");
        digest = good;
        check(Run("1.0.6.0") && File.ReadAllBytes(exe).SequenceEqual(build), "running exe replaced");
        running.Kill();
        running.WaitForExit();
        check(!Run("1.0.7.0") && Directory.GetFiles(dir).Length == 1, "old version cleaned up");
        Directory.Delete(dir, true);
    }

    class FakeGitHub(Func<string, byte[]> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(answer(request.RequestUri!.AbsolutePath)) });
    }
}
