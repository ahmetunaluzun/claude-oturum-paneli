using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.StaticFiles;

namespace ClaudePanel;

/// <summary>
/// Telefonda dosya önizleme (0.47.0): konuşmadaki html/görsel/pdf/ses yolu yeni sekmede açılır.
/// Bilet: /api/files/preview (belirteç + köken) dosyanın klasörü için kısa ömürlü, tahmin edilemez bir yol verir; çerez gerekmez.
/// Güvenlik: sayfa panel kökeninde çalışmasın diye her yanıt CSP "sandbox" ile döner (allow-same-origin YOK): sayfanın kökeni
/// opak olur, panelin belirtecini/çerezini okuyamaz, API'ye istek atamaz. Biletle yalnız o klasörün altı, RemoteFiles.Allowed
/// süzgecinden geçen dosyalar verilir. Seçim sayfaları "_kaydet" ucuna JSON gönderip seçimi klasörün secim/ altına yazar.
/// </summary>
static class Preview
{
    public const string Prefix = "/onizleme/";
    const string SaveName = "_kaydet";
    const int MaxSaveBytes = 512 * 1024;
    static readonly TimeSpan Life = TimeSpan.FromHours(2);
    static readonly ConcurrentDictionary<string, Ticket> Tickets = new();
    static readonly FileExtensionContentTypeProvider Types = new();

    static readonly HashSet<string> Viewable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".html", ".htm", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".pdf", ".mp3", ".wav", ".ogg", ".m4a", ".mp4", ".webm"
    };

    // Biletle klasörden verilen alt kaynaklar: önizlenebilir türler + sayfanın stil, betik, veri, yazı tipi dosyaları.
    // Sayfadaki betik bileti sızdırsa bile klasördeki kaynak kod, belge, arşiv okunamaz (ikinci göz, 17.12.2026).
    static readonly HashSet<string> Assets = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css", ".js", ".mjs", ".json", ".woff", ".woff2", ".ttf", ".otf", ".ico", ".vtt"
    };

    // Sayfa kendi klasöründen ve internetten içerik yükleyebilir; panelle aynı kökende çalışamaz.
    const string Csp = "sandbox allow-scripts allow-downloads allow-forms allow-popups allow-modals; "
        + "default-src * data: blob: 'unsafe-inline' 'unsafe-eval'; frame-ancestors 'none'";

    sealed record Ticket(string Dir, string File, DateTime Expires);

    public static bool IsViewable(string path) => Viewable.Contains(Path.GetExtension(path));

    /// <summary>Önizlenebilir dosya için göreli adres; değilse null.</summary>
    public static string? Open(string requested)
    {
        if (RemoteFiles.Allowed(requested) is not { } p || !IsViewable(p)) return null;
        var now = DateTime.UtcNow;
        foreach (var (k, t) in Tickets) if (t.Expires < now) Tickets.TryRemove(k, out _);
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_');
        var dir = Path.GetDirectoryName(p)!;
        Tickets[id] = new Ticket(dir, Path.GetFileName(p), now + Life);
        return Prefix + id + "/" + Uri.EscapeDataString(Path.GetFileName(p));
    }

    static Ticket? Find(string id) =>
        Tickets.TryGetValue(id, out var t) && t.Expires >= DateTime.UtcNow ? t : null;

    public static void Map(WebApplication app)
    {
        app.MapGet(Prefix + "{id}/{**rest}", (HttpContext ctx, string id, string? rest) =>
        {
            ctx.Response.Headers["Content-Security-Policy"] = Csp;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (Find(id) is not { } t || string.IsNullOrEmpty(rest)) return Results.NotFound();
            var dir = t.Dir.TrimEnd('\\', '/');
            string full;
            try { full = Path.GetFullPath(Path.Combine(dir, rest.Replace('/', Path.DirectorySeparatorChar))); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return Results.NotFound(); }
            var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!full.StartsWith(dir + Path.DirectorySeparatorChar, cmp) || RemoteFiles.Allowed(full) is not { } p
                || !(IsViewable(p) || Assets.Contains(Path.GetExtension(p)))) return Results.NotFound();
            if (!Types.TryGetContentType(p, out var type)) type = "application/octet-stream";
            if (type.StartsWith("text/", StringComparison.Ordinal) && !type.Contains("charset")) type += "; charset=utf-8";
            return Results.File(new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete),
                type, enableRangeProcessing: true);
        });

        // Seçim sayfası: fetch("_kaydet", {method: "POST", body: JSON}) — gövde text/plain gider (önuçuş yok), opak kökenden gelir.
        app.MapPost(Prefix + "{id}/" + SaveName, async (HttpContext ctx, string id) =>
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            if (Find(id) is not { } t) return Results.NotFound();
            if (ctx.Request.ContentLength is > MaxSaveBytes) return Results.StatusCode(413);
            using var ms = new MemoryStream();
            var buf = new byte[16384];
            int r;
            while ((r = await ctx.Request.Body.ReadAsync(buf)) > 0)
            {
                if (ms.Length + r > MaxSaveBytes) return Results.StatusCode(413);
                ms.Write(buf, 0, r);
            }
            var text = Encoding.UTF8.GetString(ms.ToArray());
            try { using var _ = JsonDocument.Parse(text); }
            catch (JsonException) { return Results.BadRequest(new { error = "badjson" }); }
            var outDir = Path.Combine(t.Dir, "secim");
            var name = $"{Path.GetFileNameWithoutExtension(t.File)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json";
            try
            {
                // secim/ bir bağlantıysa (junction/symlink) kök dışına yazılabilirdi: reddedilir.
                if (Directory.Exists(outDir) && new DirectoryInfo(outDir).Attributes.HasFlag(FileAttributes.ReparsePoint))
                    return Results.StatusCode(403);
                Directory.CreateDirectory(outDir);
                await using var f = new FileStream(Path.Combine(outDir, name), FileMode.CreateNew, FileAccess.Write);
                await f.WriteAsync(new UTF8Encoding(false).GetBytes(text));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RemoteLog.Info($"Seçim kaydedilemedi: {outDir} ({ex.Message})");
                return Results.StatusCode(500);
            }
            RemoteLog.Info($"Seçim kaydedildi: {Path.Combine(outDir, name)}");
            return Results.Json(new { ok = true, file = "secim/" + name });
        });
    }
}
