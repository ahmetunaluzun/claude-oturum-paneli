using System.Text.Json;

namespace ClaudePanel;

/// <summary>
/// Claude'un işçilere verdiği işlerin özeti (Ayarlar → Yapay zekâ işçileri).
/// Kaynak: her işçi kendi &lt;veri klasörü&gt;\&lt;id&gt;-isler\&lt;zaman&gt;-sonuc.json dosyalarını yazar
/// ({"cikis", "bitis", "engel"}). Panel bu dosyaları yalnız okur; görev metni ve proje adı bu dosyada yoktur.
/// Betik bu özeti eklemeden önceki işler sayılmaz (kayıt yoksa "henüz yok").
/// </summary>
public static class WorkerJobs
{
    /// <param name="LastAt">Son işin bitişi (Unix ms).</param>
    /// <param name="LastExit">Son işin çıkış kodu (0 = başarılı).</param>
    /// <param name="OkAt">Son başarılı işin bitişi (Unix ms); hiç yoksa null.</param>
    /// <param name="WeekCount">Son yedi gündeki iş sayısı.</param>
    /// <param name="WeekOkCount">Son yedi gündeki başarılı iş sayısı.</param>
    /// <param name="TotalCount">Taranan en yeni dosyalardaki geçerli iş sayısı.</param>
    /// <param name="HasMore">Dosya sayısı tarama sınırını aşıyor.</param>
    public sealed record Summary(long LastAt, int LastExit, long? OkAt, int WeekCount, int WeekOkCount, int TotalCount, bool HasMore);

    sealed record Row(int Cikis, DateTimeOffset Bitis);

    const int MaxFiles = 200; // en yeni dosyalardan geriye; başarılı iş bunlar içinde aranır

    /// <summary>Kayıt yoksa (hiç iş verilmemiş ya da betik eski) null.</summary>
    public static Summary? Last(string id)
    {
        if (id is not ("codex" or "gemini")) return null;
        var dir = Path.Combine(Handoff.DataDir, id + "-isler");
        string[] files;
        try
        {
            if (!Directory.Exists(dir)) return null;
            // Dosya adı yyyyMMdd-HHmmss: ada göre sıralama zamana göre sıralamadır.
            files = Directory.GetFiles(dir, "*-sonuc.json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        Array.Sort(files, StringComparer.Ordinal);
        var hasMore = files.Length > MaxFiles;
        var weekStart = DateTimeOffset.UtcNow.AddDays(-7);
        var weekCount = 0;
        var weekOkCount = 0;
        var totalCount = 0;
        Summary? result = null;
        foreach (var f in files.Reverse().Take(MaxFiles))
        {
            if (Read(f) is not { } r) continue; // bozuk/yarım dosya: sonrakine bak
            var at = r.Bitis.ToUnixTimeMilliseconds();
            totalCount++;
            if (r.Bitis >= weekStart && r.Bitis <= DateTimeOffset.UtcNow)
            {
                weekCount++;
                if (r.Cikis == 0) weekOkCount++;
            }
            result ??= new Summary(at, r.Cikis, null, 0, 0, 0, hasMore);
            if (r.Cikis == 0 && result.OkAt is null) result = result with { OkAt = at };
        }
        return result is null ? null : result with { WeekCount = weekCount, WeekOkCount = weekOkCount, TotalCount = totalCount, HasMore = hasMore };
    }

    static Row? Read(string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            if (root.TryGetProperty("cikis", out var c) && c.TryGetInt32(out var code)
                && root.TryGetProperty("bitis", out var b) && DateTimeOffset.TryParse(b.GetString(), out var at))
                return new Row(code, at);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return null;
    }
}
