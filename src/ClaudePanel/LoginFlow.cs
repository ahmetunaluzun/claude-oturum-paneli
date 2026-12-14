using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ClaudePanel;

/// <summary>Panelden yürütülen giriş akışının durumu: running (çalışıyor), done (çıkış 0), failed (başka çıkış ya da süre doldu), none (kayıt yok).</summary>
public sealed record LoginFlowState(string State, bool UrlOpened, string? Host, string? Code = null);

/// <summary>
/// Tarayıcı girişli komut satırı araçlarını (claude auth login, gh auth login, codex login...) terminal penceresi açmadan, gizli süreçte
/// yürütür: çıktıdaki ilk https adresini yakalar, çağıranın verdiği işlevle (doğru Chrome profili) açar, gerekirse kullanıcının yapıştırdığı
/// kodu sürecin girdisine yazar. Çıktı ve kod ASLA loga yazılmaz (kod/belirteç taşıyabilir); yalnız adresin sunucu adı loglanır.
/// Adres yalnız izin verilen sunucu soneklerinden biriyse açılır (rastgele siteyi açtırmayı önler).
/// </summary>
public static class LoginFlow
{
    const int MaxInput = 4096;
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);
    static readonly Regex AnsiRx = new(@"\x1B\[[0-9;?]*[A-Za-z]", RegexOptions.Compiled);
    static readonly Regex UrlRx = new(@"https://[^\s""'<>]+", RegexOptions.Compiled);
    static readonly ConcurrentDictionary<string, Run> Runs = new(StringComparer.OrdinalIgnoreCase);

    sealed class Run
    {
        public Process? Proc; public volatile string State = "running"; public volatile bool UrlOpened; public volatile string? Host; public volatile string? Code;
    }

    /// <summary>Adresin sunucusu izinli bir sonekle (tam ya da alt alan adı) eşleşiyorsa ve https ise normalleşmiş adresi döndürür.</summary>
    internal static string? AllowedUrl(string raw, IReadOnlyList<string> hostSuffixes)
    {
        var trimmed = raw.TrimEnd('.', ',', ')', ';');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo)) return null;
        var h = u.Host.ToLowerInvariant();
        return hostSuffixes.Any(s => h == s || h.EndsWith("." + s, StringComparison.Ordinal)) ? u.AbsoluteUri : null;
    }

    /// <summary>Çıktıdaki ilk izinli adres (yoksa null).</summary>
    internal static string? FindUrl(string text, IReadOnlyList<string> hostSuffixes)
    {
        foreach (Match m in UrlRx.Matches(text))
            if (AllowedUrl(m.Value, hostSuffixes) is { } ok) return ok;
        return null;
    }

    /// <summary>
    /// key için yeni bir akış başlatır (aynı anahtarla çalışan varsa önce durdurulur). Süreç başlamazsa false.
    /// openUrl: yakalanan adresi açar (ör. ChromeProfiles.Open ile hesabın profilinde); açabildiyse true döner.
    /// </summary>
    public static bool Start(string key, ProcessStartInfo psi, IReadOnlyList<string> hostSuffixes, Func<string, bool> openUrl, Regex? displayCodeRx = null)
    {
        Cancel(key);
        psi.UseShellExecute = false; psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = psi.RedirectStandardError = psi.RedirectStandardInput = true;
        var run = new Run();
        try { run.Proc = Process.Start(psi); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { RemoteLog.Info($"Giriş akışı başlatılamadı ({key}): {ex.GetType().Name}"); return false; }
        if (run.Proc is null) return false;
        Runs[key] = run;
        var gate = new object();
        void Scan(string? line)
        {
            if (line is null) return;
            line = AnsiRx.Replace(line, "");
            // Cihaz kodu (ör. gh "ABCD-1234"): kullanıcıya gösterilir, tek kullanımlıktır; loga yazılmaz
            if (displayCodeRx is not null && run.Code is null && displayCodeRx.Match(line) is { Success: true } cm) run.Code = cm.Value;
            if (run.UrlOpened) return;
            if (FindUrl(line, hostSuffixes) is not { } url) return;
            lock (gate)
            {
                if (run.UrlOpened) return;
                run.UrlOpened = true;
                run.Host = new Uri(url).Host;
            }
            RemoteLog.Info($"Giriş adresi açılıyor ({key}): {run.Host}");
            try { openUrl(url); } catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { RemoteLog.Info($"Giriş adresi açılamadı ({key})"); }
        }
        run.Proc.OutputDataReceived += (_, e) => Scan(e.Data);
        run.Proc.ErrorDataReceived += (_, e) => Scan(e.Data);
        run.Proc.BeginOutputReadLine(); run.Proc.BeginErrorReadLine();
        _ = Task.Run(async () =>
        {
            var p = run.Proc;
            try
            {
                using var cts = new CancellationTokenSource(Limit);
                await p.WaitForExitAsync(cts.Token);
                run.State = p.ExitCode == 0 ? "done" : "failed";
            }
            catch (OperationCanceledException) { Kill(p); run.State = "failed"; }
            catch (InvalidOperationException) { run.State = "failed"; }
        });
        return true;
    }

    public static LoginFlowState Status(string key) =>
        Runs.TryGetValue(key, out var r) ? new(r.State, r.UrlOpened, r.Host, r.Code) : new("none", false, null);

    /// <summary>Kullanıcının yapıştırdığı kodu (tek satır, en çok 4096 karakter) sürecin girdisine yazar. Kod loga girmez.</summary>
    public static bool SendInput(string key, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxInput || text.Any(char.IsControl)) return false;
        if (!Runs.TryGetValue(key, out var r) || r.State != "running" || r.Proc is not { HasExited: false } p) return false;
        try { p.StandardInput.WriteLine(text.Trim()); p.StandardInput.Flush(); return true; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { return false; }
    }

    public static void Cancel(string key)
    {
        if (Runs.TryRemove(key, out var r) && r.Proc is { } p) { Kill(p); r.State = "failed"; }
    }

    static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
    }
}
