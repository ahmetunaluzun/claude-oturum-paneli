using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace ClaudePanel;

/// <summary>
/// Ayarlar → Yapay zekâ işçileri: Claude'un iş verebileceği araçlar (Codex, Gemini) için kalıcı aç/kapa (hub.json) ve
/// Gemini işçisinin komut satırı aracı Antigravity CLI'nin (`agy`) kurulu sürümü. Google, 18.06.2026'dan beri ücretsiz ve
/// Google AI Pro kişisel kullanımı Gemini CLI'de değil Antigravity CLI'de karşılıyor (antigravity.google/docs/plans); işçi kimliği
/// hub.json uyumu için "gemini" kalır. Kapalı işçiye iş yönlendirilmez (Routing.cs). Panel bu araçları çalıştırmaz; yalnız
/// `agy --version` okunur: arka planda, zaman aşımlı, 10 dakikada bir (istek beklemez, ilk yanıtta "checking").
/// Test: CLAUDE_PANEL_GEMINI_EXE sahte betiği verir (dosya yoksa "kurulu değil"); uydurma ortamda (CLAUDE_PANEL_CLAUDE_DIR)
/// sahte betik verilmediyse gerçek agy aranmaz.
/// </summary>
public static partial class Workers
{
    public static readonly IReadOnlyList<string> Ids = ["codex", "gemini"];
    static readonly Dictionary<string, bool> Defaults = new() { ["codex"] = true, ["gemini"] = false };

    /// <param name="State">"checking" (ilk deneme sürüyor) | "none" (kurulu değil ya da sürüm okunamadı) | "ok".</param>
    /// <param name="Window">"weekly" | "five_hour" | "daily" | agy'nin verdiği diğer ad. Group: agy model grubu ("Gemini Models").</param>
    public sealed record GeminiQuota(string Name, string Window, double Remaining, DateTimeOffset? ResetAt, string Group = "");
    public sealed record CliInfo(string State, string? Version, IReadOnlyList<GeminiQuota>? Quota = null, string? Account = null);

    static readonly TimeSpan GeminiEvery = TimeSpan.FromMinutes(10);
    const int GeminiTimeoutMs = 15000;
    static readonly object Gate = new();
    static CliInfo gemini = new("checking", null);
    static DateTime geminiAt;
    static Task? geminiTask;

    [GeneratedRegex(@"\d+\.\d+(?:\.\d+)?(?:[-+][0-9A-Za-z.\-]+)?")]
    private static partial Regex VersionRx();

    public static bool Enabled(string id) =>
        HubSettings.Get().Workers is { } w && w.TryGetValue(id, out var on) ? on : Defaults.GetValueOrDefault(id);

    public static void Set(string id, bool on) =>
        HubSettings.Update(s => s with { Workers = new Dictionary<string, bool>(s.Workers ?? []) { [id] = on } });

    /// <summary>Antigravity CLI (agy) durumu (önbellekten). Süresi dolduysa ya da kasadaki hesap değiştiyse (kullanıcı agy'de
    /// başka hesapla giriş yaptı) arka planda yeniden okur; çağıranı bekletmez. Sorunlu durumda (kurulu görünmüyor, giriş yok,
    /// kota bitti) daha sık dener ki yeni giriş ya da kota yenilenmesi dakika içinde görünsün.</summary>
    public static CliInfo Gemini()
    {
        lock (Gate)
        {
            var every = Interval();
            var changed = gemini.State != "checking" && GeminiAccounts.Supported
                && !string.Equals(GeminiAccounts.Active(), gemini.Account, StringComparison.OrdinalIgnoreCase);
            if (geminiTask is null && (changed || DateTime.UtcNow - geminiAt > every)) StartProbe();
            return gemini;
        }
    }

    static readonly TimeSpan GeminiRetry = TimeSpan.FromMinutes(1);
    /// <summary>Şu anki duruma göre yeniden okuma aralığı (Gate altında çağrılır): sorunlu durumda sık, sağlıklıyken seyrek.</summary>
    static TimeSpan Interval() => gemini.State != "ok" || gemini.Account is null || Exhausted(gemini.Quota) ? GeminiRetry : GeminiEvery;
    // Kotası biten hesap → yenilenme zamanı; bu süre dolmadan o hesaba otomatik geçilmez.
    static readonly Dictionary<string, DateTimeOffset> spent = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gerçek yenilenme zamanı olan bir kota penceresi bitmişse (agy bazı gruplarda 1970 tarihli boş pencere döndürür).</summary>
    static bool Exhausted(IReadOnlyList<GeminiQuota>? quota) =>
        quota?.Any(q => q.Remaining <= 0.001 && q.ResetAt is { } r && r > DateTimeOffset.UtcNow) == true;

    /// <summary>Etkin hesabın kotası bittiyse, kotası bitmediği bilinen kayıtlı başka hesaba geçer. Geçtiyse true.</summary>
    static bool SwitchIfSpent(CliInfo info)
    {
        if (!GeminiAccounts.Supported || !Enabled("gemini") || info.Account is not { } active || !Exhausted(info.Quota)) return false;
        var reset = info.Quota!.Where(q => q.Remaining <= 0.001 && q.ResetAt is { }).Max(q => q.ResetAt!.Value);
        lock (Gate) spent[active] = reset;
        var now = DateTimeOffset.UtcNow;
        var next = GeminiAccounts.Saved().FirstOrDefault(e => !string.Equals(e, active, StringComparison.OrdinalIgnoreCase)
            && (!spent.TryGetValue(e, out var r) || r <= now));
        if (next is null || !GeminiAccounts.Switch(next)) return false;
        RemoteLog.Info($"Gemini kotası bitti ({active}); işçi {next} hesabına geçirildi.");
        return true;
    }

    /// <summary>agy yolu (hesap ekleme terminali için); yoksa null.</summary>
    public static string? AgyPath() => FindGemini();

    /// <summary>Antigravity CLI'yi hemen yeniden dener (kurulumdan sonra "Yeniden dene"); en çok zaman aşımı kadar sürer.</summary>
    public static Task<CliInfo> RecheckGemini()
    {
        Task task;
        lock (Gate) task = geminiTask ?? StartProbe();
        return task.ContinueWith(_ => { lock (Gate) return gemini; });
    }

    static Task StartProbe()
    {
        geminiAt = DateTime.UtcNow;
        var t = Task.Run(() =>
        {
            var info = ProbeGemini();
            if (info is not null && SwitchIfSpent(info)) info = ProbeGemini();
            lock (Gate)
            {
                // agy ara sıra zaman aşımına düşüyor (makine yoğunken); kurulu olduğu bilinen aracı "kurulu değil" gösterme,
                // son bilinen durumu hesabı tazeleyerek tut, bir dakika sonra yeniden dene.
                gemini = info ?? (gemini.State == "ok" ? gemini with { Account = GeminiAccounts.Active() } : new("none", null, null, GeminiAccounts.Active()));
                geminiAt = info is null ? DateTime.UtcNow - Interval() + GeminiRetry : DateTime.UtcNow; geminiTask = null; // 03.12: Interval() Retry iken eski formül hemen yeniden deniyordu
            }
        });
        geminiTask = t;
        return t;
    }

    /// <returns>null: agy kurulu ama yanıt vermedi (geçici; çağıran son bilinen durumu tutar).</returns>
    static CliInfo? ProbeGemini()
    {
        GeminiAccounts.SyncActive();
        if (FindGemini() is not { } exe) return new("none", null, null, GeminiAccounts.Active());
        try
        {
            var version = RunAgy(exe, "--version");
            if (version is null) return null;
            if (VersionRx().Match(version) is not { Success: true } m) return new("none", null, null, GeminiAccounts.Active());
            IReadOnlyList<GeminiQuota>? quota = null;
            var usage = RunAgy(exe, "usage", "--json");
            if (usage is not null) try
            {
                using var doc = JsonDocument.Parse(usage);
                var list = new List<GeminiQuota>();
                if (doc.RootElement.GetProperty("command").GetProperty("data").GetProperty("groups") is { ValueKind: JsonValueKind.Array } groups)
                    foreach (var group in groups.EnumerateArray())
                    {
                        var groupName = group.TryGetProperty("name", out var gn) ? gn.GetString() ?? "" : "";
                        if (group.TryGetProperty("buckets", out var buckets) && buckets.ValueKind == JsonValueKind.Array)
                            foreach (var b in buckets.EnumerateArray())
                                if (b.TryGetProperty("remaining_fraction", out var rem) && rem.TryGetDouble(out var remaining))
                                {
                                    DateTimeOffset? reset = b.TryGetProperty("reset_time", out var rt) && DateTimeOffset.TryParse(rt.GetString(), out var parsed) ? parsed : null;
                                    // Hiç kullanılmamış grubun penceresi 1970 tarihli ve dolu gelir (ör. "Claude and GPT models"); halka kalabalığı yapmasın.
                                    if (reset is { Year: < 2000 } && remaining >= 0.999) continue;
                                    var window = b.TryGetProperty("window", out var w) ? w.GetString() ?? "" : "";
                                    list.Add(new(b.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "", window == "5h" ? "five_hour" : window, Math.Clamp(remaining, 0, 1), reset is { Year: < 2000 } ? null : reset, groupName));
                                }
                    }
                quota = list;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException) { quota = null; }
            return new("ok", m.Value, quota, GeminiAccounts.Active());
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or AggregateException)
        {
            RemoteLog.Info($"agy --version okunamadı: {ex.Message}");
            return new("none", null);
        }
    }

    static string? RunAgy(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        psi.Environment["NO_COLOR"] = "1";
        using var p = Process.Start(psi);
        if (p is null) return null;
        p.StandardInput.Close(); p.ErrorDataReceived += (_, _) => { }; p.BeginErrorReadLine();
        var read = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(GeminiTimeoutMs) || !read.Wait(1000)) { try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } RemoteLog.Info($"agy {args[0]} zaman aşımına uğradı."); return null; }
        return p.ExitCode == 0 ? read.Result : null;
    }

    /// <summary>agy komutunun yolu. Resmi kurulum yeri (getting-started?tab=cli): Windows %LOCALAPPDATA%\agy\bin, macOS/Linux
    /// ~/.local/bin/agy; ikisi de PATH'e eklenir ama panel PATH güncellenmeden önce açılmış olabilir. Yoksa null.</summary>
    static string? FindGemini()
    {
        if (Environment.GetEnvironmentVariable("CLAUDE_PANEL_GEMINI_EXE") is { Length: > 0 } fake) return File.Exists(fake) ? fake : null;
        if (Environment.GetEnvironmentVariable("CLAUDE_PANEL_CLAUDE_DIR") is { Length: > 0 }) return null;
        var names = OperatingSystem.IsWindows() ? new[] { "agy.exe", "agy.cmd" } : ["agy"];
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(d => d.Trim()).Where(d => d.Length > 0).ToList();
        if (OperatingSystem.IsWindows()) dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin"));
        else dirs.InsertRange(0, [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"), "/opt/homebrew/bin", "/usr/local/bin"]); // Finder'dan açılan uygulamanın PATH'i kısadır
        foreach (var d in dirs)
            foreach (var n in names)
            {
                var f = Path.Combine(d, n);
                if (File.Exists(f)) return f;
            }
        return null;
    }
}
