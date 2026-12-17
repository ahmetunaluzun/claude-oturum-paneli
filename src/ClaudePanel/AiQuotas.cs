namespace ClaudePanel;

/// <summary>
/// Ana ekranın üstündeki kota halkaları için yardımcı yapay zekâların (Codex, Gemini) kotası; Claude hesaplarıyla aynı biçim:
/// pencere başına kullanılan yüzde (used), yenilenme anı (resetsAt, ISO) ve pencere uzunluğu (windowMs, hız tahmini için).
/// Kota bilgisi olan her araç döner (işçi kapalı olsa da kendi kullanımı kotayı harcar). Kaynaklar önbellekli: Codex en yeni oturumun
/// son token_count'u (CodexEndpoints), Gemini `agy usage --json` (Workers, 10 dk). Yeni süreç başlatmaz.
/// </summary>
public static class AiQuotas
{
    public sealed record Window(string Label, double Used, string? ResetsAt, long WindowMs);
    public sealed record Tool(string Id, string Name, string? Account, IReadOnlyList<Window> Windows);

    public static IReadOnlyList<Tool> Snapshot()
    {
        var list = new List<Tool>();
        if (CodexEndpoints.LatestQuota() is { } q)
        {
            var w = new[] { q.Primary, q.Secondary }.Where(x => x is { WindowMinutes: > 0 })
                // Yenilenme anı geçtiyse kayıttaki yüzde bayattır: pencere yenilendi, dolu sayılır (Codex'in sonraki isteği düzeltir).
                .Select(x => new Window(LabelOf(x!.WindowMinutes), x.ResetsAt is { } e && e <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? 0 : x.UsedPercent,
                    x.ResetsAt is { } r ? DateTimeOffset.FromUnixTimeSeconds(r).ToString("o") : null, x.WindowMinutes * 60_000L)).ToList();
            // codex_isci.py "usage limit" görünce codex-limit.json'a kota açılış anını yazar; kayıttaki son yüzde bunu bilmez (ör. %97 görünür).
            if (CodexLockUntil(Path.Combine(Handoff.DataDir, "codex-limit.json"), DateTimeOffset.Now) is { } until) w = ApplyLock(w, until);
            if (w.Count > 0) list.Add(new("codex", q.PlanType is { Length: > 0 } p ? $"Codex {char.ToUpperInvariant(p[0])}{p[1..]}" : "Codex", null, w));
        }
        // Kota kilitliyken Codex kullanılmaz; son 14 günde oturum kalmayınca kayıt da düşer ve Codex üst şeritten kayboluyordu.
        // Kilit sürdükçe Codex "dolu · açılış <tarih>" olarak görünür.
        else if (CodexSessions.Installed && CodexLockUntil(Path.Combine(Handoff.DataDir, "codex-limit.json"), DateTimeOffset.Now) is { } until)
            list.Add(new("codex", "Codex", null, ApplyLock([new Window("month", 100, null, 30 * 86_400_000L)], until)));
        if (Workers.Gemini().Quota is { Count: > 0 } g)
        {
            // İki model grubu da kullanıldıysa pencere başına en az kalan gösterilir (halka sayısı Claude hesaplarıyla aynı kalır).
            var w = g.GroupBy(x => x.Window).Select(k => k.MinBy(x => x.Remaining)!).Select(x => new Window(x.Window switch { "weekly" => "week", "daily" => "day", "five_hour" => "five_hour", _ => x.Name },
                Math.Round((1 - x.Remaining) * 100, 1), x.ResetAt?.ToString("o"),
                x.Window switch { "weekly" => 7 * 86_400_000L, "daily" => 86_400_000L, "five_hour" => 5 * 3_600_000L, _ => 0 })).ToList();
            list.Add(new("gemini", "Gemini", Workers.Gemini().Account, w));
        }
        return list;
    }

    /// <summary>codex-limit.json ({"kadar": ISO}) süresi geçmemişse kota açılış anı; yok, bozuk ya da geçmişse null.</summary>
    public static DateTimeOffset? CodexLockUntil(string file, DateTimeOffset now)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("kadar", out var k)
                && k.ValueKind == System.Text.Json.JsonValueKind.String && DateTimeOffset.TryParse(k.GetString(), out var t) && t > now) return t;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        return null;
    }

    /// <summary>Kota kilidi varken her pencere dolu (%100); yenilenme anı kilidin açılışından önceyse kilit açılış anı gösterilir.</summary>
    public static List<Window> ApplyLock(List<Window> windows, DateTimeOffset until) =>
        windows.Select(x => x with
        {
            Used = 100,
            ResetsAt = x.ResetsAt is { } r && DateTimeOffset.TryParse(r, out var rt) && rt > until ? r : until.ToString("o")
        }).ToList();

    /// <summary>Pencere uzunluğundan arayüz etiketi: five_hour | day | week | month (i18n anahtarı); diğerleri "<n> sa".</summary>
    static string LabelOf(int minutes) => minutes switch
    {
        300 => "five_hour", 1440 => "day", 10080 => "week", >= 40000 and <= 45000 => "month", _ => $"{minutes / 60} h"
    };
}
