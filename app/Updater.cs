using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Kvytantsii;

/// Тихе оновлення: завантажує новий випуск із GitHub і підміняє файл програми. Нова версія працює з наступного запуску.
static class Updater
{
    const string Latest = "https://api.github.com/repos/nikileaks1201-ai/kvytantsii/releases/latest";

    record Release([property: JsonPropertyName("tag_name")] string Tag, [property: JsonPropertyName("assets")] Asset[] Assets);
    record Asset([property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("browser_download_url")] string Url, [property: JsonPropertyName("digest")] string? Digest);

    public static Version Current => typeof(Updater).Assembly.GetName().Version!;

    /// Повертає true, якщо файл exe замінено новішою версією.
    public static async Task<bool> Run(HttpClient http, string exe, Version current)
    {
        string old = exe + ".old", fresh = exe + ".new";
        File.Delete(old);
        File.Delete(fresh);

        var release = await http.GetFromJsonAsync<Release>(Latest);
        if (!Version.TryParse(release!.Tag.TrimStart('v'), out var latest) || Normalize(latest) <= Normalize(current)) return false;
        var asset = release.Assets.First(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

        var bytes = await http.GetByteArrayAsync(asset.Url);
        if (!string.Equals(asset.Digest, "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Оновлення завантажилося з помилкою.");

        try
        {
            await File.WriteAllBytesAsync(fresh, bytes);
            File.SetAttributes(fresh, FileAttributes.Hidden);
            File.Move(exe, old); // Windows дозволяє перейменувати запущений файл, але не перезаписати його
            try { File.Move(fresh, exe); }
            catch { File.Move(old, exe); throw; }
        }
        catch { File.Delete(fresh); throw; }
        File.SetAttributes(exe, FileAttributes.Normal);
        File.SetAttributes(old, FileAttributes.Hidden);
        return true;
    }

    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
