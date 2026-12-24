using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Kvytantsii;

static class Program
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr window, int command);
    const int Restore = 9;

    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, "KvytantsiiSingleInstance", out bool first);
        if (!first)
        {
            var window = FindWindow(null, MainForm.Title);
            ShowWindow(window, Restore);
            SetForegroundWindow(window);
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    public static string Plural(int n, string one, string few, string many) =>
        (n % 10, n % 100) switch
        {
            (1, not 11) => one,
            ( >= 2 and <= 4, not (>= 12 and <= 14)) => few,
            _ => many,
        };
}

/// Квитанція на екрані: мініатюра з великою галочкою.
class Tile : CheckBox
{
    public readonly string Path;
    public readonly string Hash;
    public readonly byte[] File;
    public readonly int Pages;
    public readonly DateTime Date;
    readonly Bitmap thumbnail;
    bool printed;

    public Tile(string path, string hash, byte[] file, DateTime date, bool printed)
    {
        (Path, Hash, File, Date, this.printed) = (path, hash, file, date, printed);
        Pages = Pdf.PageCount(file);
        thumbnail = Pdf.Render(file, 0, 96);
        AutoSize = false;
        Size = new(LogicalToDeviceUnits(210), LogicalToDeviceUnits(344));
        Margin = new(LogicalToDeviceUnits(8));
        Cursor = Cursors.Hand;
        AccessibleName = System.IO.Path.GetFileNameWithoutExtension(path);
        var view = new Button { Text = "Переглянути", BackColor = SystemColors.Control, AccessibleName = "Переглянути " + AccessibleName, Font = new("Segoe UI", 11) };
        view.SetBounds(LogicalToDeviceUnits(10), Height - LogicalToDeviceUnits(44), Width - LogicalToDeviceUnits(20), LogicalToDeviceUnits(34));
        view.Click += (_, _) => { using var preview = new Preview(this); preview.ShowDialog(FindForm()); };
        Controls.Add(view);
        // Свіжі ненадруковані квитанції вже позначені; довгі документи точно не квитанції.
        Checked = !printed && Pages <= 2 && date > DateTime.Now.AddDays(-7);
    }

    public void MarkPrinted()
    {
        printed = true;
        Checked = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int S(int v) => LogicalToDeviceUnits(v);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Checked ? Color.FromArgb(223, 243, 228) : Color.White);

        var area = new Rectangle(S(10), S(10), Width - S(20), Height - S(112));
        float k = Math.Min(1, Math.Min((float)area.Width / thumbnail.Width, (float)area.Height / thumbnail.Height));
        float w = thumbnail.Width * k, h = thumbnail.Height * k;
        g.DrawImage(thumbnail, area.X + (area.Width - w) / 2, area.Y, w, h);

        const TextFormatFlags Flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        using var small = new Font(Font.FontFamily, 10);
        TextRenderer.DrawText(g, AccessibleName + (Pages > 1 ? $" ({Pages} стор.)" : ""), small,
            new Rectangle(S(6), Height - S(98), Width - S(12), S(24)), Color.Black, Flags);
        TextRenderer.DrawText(g, printed ? "Вже надруковано" : Date.ToString("dd.MM.yyyy HH:mm"), small,
            new Rectangle(S(6), Height - S(72), Width - S(12), S(24)), printed ? Color.FromArgb(20, 110, 50) : Color.DimGray, Flags);

        using (var border = new Pen(Checked ? Color.FromArgb(30, 140, 70) : Color.Silver, S(Checked ? 4 : 1)))
            g.DrawRectangle(border, S(2), S(2), Width - S(4) - 1, Height - S(4) - 1);
        var badge = new Rectangle(Width - S(48), S(10), S(36), S(36));
        using (var fill = new SolidBrush(Checked ? Color.FromArgb(30, 140, 70) : Color.White)) g.FillEllipse(fill, badge);
        using (var ring = new Pen(Checked ? Color.FromArgb(30, 140, 70) : Color.Gray, S(2))) g.DrawEllipse(ring, badge);
        if (Checked)
        {
            using var pen = new Pen(Color.White, S(4));
            g.DrawLines(pen, [new Point(badge.X + S(9), badge.Y + S(19)), new Point(badge.X + S(16), badge.Y + S(26)), new Point(badge.X + S(27), badge.Y + S(12))]);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -S(6), -S(6)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) thumbnail.Dispose();
        base.Dispose(disposing);
    }
}

/// Квитанція на все вікно, щоб прочитати її перед друком.
class Preview : Form
{
    public Preview(Tile tile)
    {
        int S(int v) => LogicalToDeviceUnits(v);
        Text = tile.AccessibleName;
        Font = new("Segoe UI", 13);
        ShowIcon = ShowInTaskbar = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        var screen = Screen.FromControl(tile).WorkingArea;
        ClientSize = new(Math.Min(S(860), screen.Width - S(60)), Math.Min(S(1000), screen.Height - S(80)));

        var close = new Button { Dock = DockStyle.Bottom, Height = S(64), Text = "Закрити", DialogResult = DialogResult.Cancel, Font = new("Segoe UI", 16, FontStyle.Bold) };
        var pages = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        int width = ClientSize.Width - S(60);
        for (int i = 0; i < tile.Pages; i++)
        {
            var image = Pdf.Render(tile.File, i, 200);
            var picture = new PictureBox { Image = image, SizeMode = PictureBoxSizeMode.Zoom, Margin = new(S(20)), Size = new(width, width * image.Height / image.Width) };
            picture.Disposed += (_, _) => image.Dispose();
            pages.Controls.Add(picture);
        }
        Controls.AddRange([pages, close]);
        CancelButton = close;
        ActiveControl = close;
    }
}

class MainForm : Form
{
    public const string Title = "Квитанції";
    const int MaxShown = 40;

    static readonly string StateDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kvytantsii");
    static readonly string PrintedFile = Path.Combine(StateDir, "printed.txt");
    static readonly string FolderFile = Path.Combine(StateDir, "folder.txt");

    readonly FlowLayoutPanel tiles = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.WhiteSmoke };
    readonly Label empty = new() { AutoSize = true, Text = "Тут поки немає квитанцій.\n\nУ Telegram натисніть на файл квитанції,\nі вона з'явиться тут сама." };
    readonly LinkLabel chooseFolder = new() { AutoSize = true, Text = "Telegram зберігає файли в іншу папку? Вкажіть її тут" };
    readonly Label status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly Button print = new() { Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
    readonly Button blank = new() { Dock = DockStyle.Fill, Text = "Надрукувати чисті бланки" };
    readonly ComboBox printers = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Принтер" };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 300 };

    readonly HashSet<string> printedHashes = [];
    readonly List<string> added = [];
    // Уже оброблені файли; якщо файл змінився (докачався), ключ інший і він читається знову.
    readonly HashSet<(string Path, long Size, DateTime Time)> seen = [];
    string folder;

    public MainForm()
    {
        int S(int v) => LogicalToDeviceUnits(v);
        Text = Title;
        Font = new("Segoe UI", 13);
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        ClientSize = new(S(960), S(700));
        MinimumSize = new(S(760), S(560));
        StartPosition = FormStartPosition.CenterScreen;

        folder = Path.Combine(DownloadsFolder(), "Telegram Desktop");
        try
        {
            Directory.CreateDirectory(StateDir);
            if (File.Exists(PrintedFile)) printedHashes.UnionWith(File.ReadAllLines(PrintedFile));
            if (File.Exists(FolderFile)) folder = File.ReadAllText(FolderFile).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "Не вдалося прочитати налаштування."; }

        var hint = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "Галочка означає, що квитанція буде надрукована. Натисніть на квитанцію, щоб змінити." };
        var add = new Button { Dock = DockStyle.Fill, Text = "Додати файл…" };
        var word = new Button { Dock = DockStyle.Fill, Text = "Відкрити у Word" };
        print.Font = new("Segoe UI", 20, FontStyle.Bold);
        print.FlatAppearance.BorderSize = 0;
        foreach (Control c in new Control[] { empty, chooseFolder }) c.Margin = new(S(24), S(24), S(24), 0);
        empty.Font = new("Segoe UI", 18);
        tiles.SetFlowBreak(empty, true);
        tiles.Controls.AddRange([empty, chooseFolder]);

        var side = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = new(0) };
        side.ColumnStyles.Add(new(SizeType.Percent, 50));
        side.ColumnStyles.Add(new(SizeType.Percent, 50));
        side.RowStyles.Add(new(SizeType.Percent, 50));
        side.RowStyles.Add(new(SizeType.Percent, 50));
        side.RowStyles.Add(new(SizeType.Absolute, S(42)));
        side.Controls.Add(add, 0, 0);
        side.Controls.Add(word, 1, 0);
        side.Controls.Add(blank, 0, 1);
        side.SetColumnSpan(blank, 2);
        side.Controls.Add(printers, 0, 2);
        side.SetColumnSpan(printers, 2);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new(S(12)) };
        layout.ColumnStyles.Add(new(SizeType.Percent, 58));
        layout.ColumnStyles.Add(new(SizeType.Percent, 42));
        layout.RowStyles.Add(new(SizeType.Absolute, S(56)));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, S(36)));
        layout.RowStyles.Add(new(SizeType.Absolute, S(144)));
        layout.Controls.Add(hint, 0, 0);
        layout.SetColumnSpan(hint, 2);
        layout.Controls.Add(tiles, 0, 1);
        layout.SetColumnSpan(tiles, 2);
        layout.Controls.Add(status, 0, 2);
        layout.SetColumnSpan(status, 2);
        layout.Controls.Add(print, 0, 3);
        layout.Controls.Add(side, 1, 3);
        Controls.Add(layout);

        FillPrinters();
        UpdateButton();

        print.Click += (_, _) => PrintSelected();
        blank.Click += (_, _) => PrintBlanks();
        word.Click += (_, _) => OpenInWord();
        add.Click += (_, _) => AddFiles();
        printers.DropDown += (_, _) => FillPrinters();
        chooseFolder.LinkClicked += (_, _) => ChooseFolder();
        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = e.Data!.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => Add((string[])e.Data!.GetData(DataFormats.FileDrop)!);
        timer.Tick += (_, _) => Scan();
        timer.Start();
        Shown += async (_, _) => await UpdateApp();
    }

    async Task UpdateApp()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("kvytantsii"); // без цього заголовка GitHub відмовляє
            if (await Updater.Run(http, Environment.ProcessPath!, Updater.Current))
                status.Text = "Програму оновлено. Нова версія запрацює, коли відкриєте її наступного разу.";
        }
        catch (Exception) { } // без інтернету чи прав на запис програма просто працює далі, спроба повториться при наступному запуску
    }

    IEnumerable<Tile> Tiles => tiles.Controls.OfType<Tile>();
    List<Tile> Selected => Tiles.Where(t => t.Checked).ToList();
    static List<PageRef> PagesOf(IEnumerable<Tile> selected) =>
        selected.SelectMany(t => Enumerable.Range(0, t.Pages).Select(i => new PageRef(t.File, i))).ToList();

    /// Додає по одній квитанції за раз, щоб вікно не зависало.
    void Scan()
    {
        List<FileInfo> files;
        try
        {
            files = added.Select(p => new FileInfo(p)).Where(f => f.Exists).ToList();
            if (Directory.Exists(folder))
                files.AddRange(new DirectoryInfo(folder).EnumerateFiles("*.pdf").OrderByDescending(f => f.LastWriteTime).Take(MaxShown));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "Не вдалося відкрити папку Telegram."; return; }

        foreach (var gone in Tiles.Where(t => files.All(f => f.FullName != t.Path)).ToList())
        {
            seen.RemoveWhere(s => s.Path == gone.Path);
            gone.Dispose();
            UpdateButton();
        }

        foreach (var file in files)
        {
            var key = (file.FullName, file.Length, file.LastWriteTime);
            if (seen.Contains(key)) continue;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(file.FullName); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; } // ще завантажується: спробуємо наступного разу
            seen.Add(key);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            Tiles.FirstOrDefault(t => t.Path == file.FullName)?.Dispose();
            if (Tiles.Any(t => t.Hash == hash)) continue; // та сама квитанція, завантажена двічі

            Tile tile;
            try { tile = new(file.FullName, hash, bytes, file.LastWriteTime, printedHashes.Contains(hash)); }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or OutOfMemoryException or ExternalException)
            {
                status.Text = $"Не вдалося відкрити файл «{file.Name}»: він пошкоджений або захищений паролем.";
                return;
            }
            if (added.Contains(file.FullName)) tile.Checked = true;
            tile.CheckedChanged += (_, _) => UpdateButton();
            tiles.Controls.Add(tile);
            tiles.Controls.SetChildIndex(tile, Tiles.Count(t => t != tile && t.Date > tile.Date));
            UpdateButton();
            return;
        }
    }

    void UpdateButton()
    {
        var selected = Selected;
        int count = selected.Count, sheets = Sheet.Count(selected.Sum(t => t.Pages));
        empty.Visible = chooseFolder.Visible = !Tiles.Any();
        blank.Enabled = printers.SelectedItem != null;
        print.Enabled = count > 0 && printers.SelectedItem != null;
        print.BackColor = print.Enabled ? Color.FromArgb(30, 140, 70) : Color.DarkGray;
        print.Text = printers.SelectedItem == null ? "Принтер не знайдено"
            : count == 0 ? "Надрукувати"
            : $"Надрукувати {count} {Program.Plural(count, "квитанцію", "квитанції", "квитанцій")}\n({sheets} {Program.Plural(sheets, "аркуш", "аркуші", "аркушів")})";
    }

    void FillPrinters()
    {
        var previous = printers.SelectedItem as string;
        try
        {
            var all = PrinterSettings.InstalledPrinters.Cast<string>().ToList();
            printers.Items.Clear();
            printers.Items.AddRange(all.ToArray<object>());
            // Стандартним у Windows часто є «друк у PDF», а тут потрібен папір.
            static bool IsVirtual(string p) => new[] { "PDF", "XPS", "OneNote", "Fax" }.Any(v => p.Contains(v, StringComparison.OrdinalIgnoreCase));
            var standard = new PrinterSettings().PrinterName;
            printers.SelectedItem = all.Contains(previous!) ? previous
                : all.OrderBy(IsVirtual).ThenBy(p => p != standard).FirstOrDefault();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidPrinterException) { status.Text = "Не вдалося отримати список принтерів."; }
        UpdateButton();
    }

    const string PrintError = "Не вдалося надрукувати. Перевірте, чи принтер увімкнений, і спробуйте ще раз.";

    void PrintBlanks() => Busy(() =>
    {
        Sheet.PrintBlanks((string)printers.SelectedItem!);
        status.Text = "Готово! На принтер надіслано аркуш із чистими бланками.";
    }, PrintError);

    void PrintSelected()
    {
        var selected = Selected;
        var pages = PagesOf(selected);
        Busy(() =>
        {
            Sheet.Print(pages, (string)printers.SelectedItem!);
            foreach (var tile in selected)
            {
                tile.MarkPrinted();
                printedHashes.Add(tile.Hash);
            }
            int sheets = Sheet.Count(pages.Count);
            status.Text = $"Готово! На принтер надіслано {sheets} {Program.Plural(sheets, "аркуш", "аркуші", "аркушів")}.";
            File.AppendAllLines(PrintedFile, selected.Select(t => t.Hash));
        }, PrintError);
    }

    void OpenInWord()
    {
        var pages = PagesOf(Selected);
        if (pages.Count == 0) { status.Text = "Спочатку позначте квитанції галочкою."; return; }
        Busy(() =>
        {
            var dir = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Квитанції"));
            var path = Path.Combine(dir.FullName, $"Квитанції {DateTime.Now:yyyy-MM-dd HH-mm-ss}.docx");
            Sheet.SaveDocx(pages, path);
            status.Text = $"Збережено: {path}";
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, $"На цьому комп'ютері не знайдено Word.\nФайл збережено тут:\n{path}", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }, "Не вдалося створити файл для Word.");
    }

    void Busy(Action action, string error)
    {
        UseWaitCursor = true;
        timer.Stop();
        status.Text = "Зачекайте…";
        Update();
        try { action(); }
        catch (Exception e) { MessageBox.Show(this, $"{error}\n\n{e.Message}", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); if (status.Text == "Зачекайте…") status.Text = ""; }
        finally { UseWaitCursor = false; timer.Start(); }
    }

    void AddFiles()
    {
        using var dialog = new OpenFileDialog { Filter = "Квитанції PDF|*.pdf", Multiselect = true, Title = "Виберіть квитанції" };
        if (dialog.ShowDialog(this) == DialogResult.OK) Add(dialog.FileNames);
    }

    void Add(string[] paths)
    {
        var pdfs = paths.Where(p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
        if (pdfs.Count < paths.Length) status.Text = "Можна додавати лише файли PDF.";
        foreach (var path in pdfs)
        {
            if (Tiles.FirstOrDefault(t => t.Path == path) is { } tile) tile.Checked = true;
            else if (!added.Contains(path)) added.Add(path);
        }
    }

    void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Папка, куди Telegram зберігає файли", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        folder = dialog.SelectedPath;
        try { File.WriteAllText(FolderFile, folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "Не вдалося запам'ятати папку."; }
    }

    [DllImport("shell32", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token);
    static string DownloadsFolder() => SHGetKnownFolderPath(new("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero);
}
