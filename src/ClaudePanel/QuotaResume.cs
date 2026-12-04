using System.Text.RegularExpressions;

namespace ClaudePanel;

/// <summary>
/// Kota dolunca duran panel oturumunu, kota açılınca kendiliğinden sürdürme (gece penceresi dışında da; NightMode.cs turunda).
/// Oturum şu durumda "kota bekliyor" sayılır (HostedSessions result olayı): yanıt claude'un sınır hatasıysa ya da iş bittiğinde
/// hesabın 5 saatlik kotasında %5 veya daha az (kota koruması hook'unun eşiği), haftalık kotada %1 veya daha az kaldıysa.
/// </summary>
public static partial class QuotaResume
{
    /// <summary>Oturum kartındaki rozet / hosted.Night değeri.</summary>
    public const string State = "quota";
    public const double WeekFloor = 1;

    // claude CLI sınır iletileri: "You've hit your limit · resets 5pm", "5-hour limit reached ∙ resets 3pm",
    // "Claude AI usage limit reached|1717000000", "You're out of extra usage". Kota koruması hook'unun notu da sayılır.
    [GeneratedRegex(@"hit your (usage )?limit|usage limit reached|limit reached|out of extra usage|rate_limit_error|quota guard|kota koruması|kota (kritik|doldu)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LimitText();

    /// <summary>
    /// Yanıt bir sınır iletisi mi. Hata yanıtında metnin herhangi bir yeri; normal yanıtta yalnız kısa metin (modelin kod
    /// hakkında "rate limit" yazdığı uzun yanıt kota durması sayılmasın).
    /// </summary>
    public static bool LooksLimited(string? text, bool isError) =>
        !string.IsNullOrWhiteSpace(text) && (isError || text.Length <= 400) && LimitText().IsMatch(text);

    /// <summary>Kota okumasına göre iş durdu mu (okunamıyorsa false).</summary>
    public static bool Exhausted(QuotaInfo? q) =>
        q is not null && (q.Five.Left is { } f && f <= QuotaCli.GuardThreshold || q.Week.Left is { } w && w <= WeekFloor);

    /// <summary>Sürdürmek için kota uygun değilse bekleme nedeni; uygunsa null. Okunamıyorsa null (claude kendisi sınırda durur).</summary>
    public static string? Wait(QuotaInfo? q, Func<DateTimeOffset?, string> when)
    {
        if (q is null) return null;
        if (q.Week.Left is { } w && w <= WeekFloor) return $"Haftalık kota dolu; sıfırlanma: {when(q.Week.ResetsAt)}.";
        if (q.Five.Left is { } f && f <= QuotaCli.GuardThreshold) return $"5 saatlik kota dolu; sıfırlanma: {when(q.Five.ResetsAt)}.";
        return null;
    }

    /// <summary>Sürdürmeden önce oturumun boşta bekleyeceği süre: her başarısız denemede iki katına çıkar, en çok 1 saat.</summary>
    public static long BackoffMs(int tries, long minIdleMs) => Math.Min(minIdleMs << Math.Clamp(tries, 0, 10), 3_600_000);

    public const string Prompt =
        "[Kota yenilendi] Kota dolduğu için yarıda kalan işe devam et: son mesajını ve proje kökündeki NEXT_SESSION.md'yi oku, " +
        "kaldığın adımdan sürdür. Yapılacak iş kalmadıysa yalnız \"iş yok\" yaz, başka bir şey yapma.";
}
