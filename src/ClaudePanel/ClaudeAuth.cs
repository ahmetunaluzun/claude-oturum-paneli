using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace ClaudePanel;

/// <summary>Bir hesabın Claude girişi: ok, soon (3 günden az kaldı), expired (süresi doldu), out (giriş yok).</summary>
public sealed record ClaudeLogin(string State, DateTime? ExpiresAt);

/// <summary>
/// Hesap başına Claude girişinin durumu (Ayarlar → Hesaplar kartı). `claude auth status --json` hesabın klasörüyle
/// (ProjectAccounts.ApplyEnv) arka planda okunur; istek hiç beklemez, ilk okumada durum bilinmez (null).
/// Giriş en geç loginExpiresAt'te biter ve yenilenemez ("this login reached its time limit"): panel önceden uyarır,
/// kartın "Giriş yap" düğmesi o hesabın klasörüyle `claude auth login` açar. Yanıta e-posta, belirteç girmez.
/// </summary>
public static class ClaudeAuth
{
    static readonly TimeSpan Every = TimeSpan.FromMinutes(10);
    static readonly TimeSpan AfterLogin = TimeSpan.FromSeconds(15); // giriş penceresi açıldıktan sonra sık oku: kart kendiliğinden düzelsin
    static readonly TimeSpan LoginWatch = TimeSpan.FromMinutes(10);
    static readonly TimeSpan Soon = TimeSpan.FromDays(3);
    const int TimeoutMs = 20_000;

    sealed class Entry { public ClaudeLogin? Login; public DateTime ReadAt; public DateTime LoginOpenedAt; public bool Busy; }
    static readonly ConcurrentDictionary<string, Entry> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Son bilinen durum; eskiyse arka planda yeniden okur.</summary>
    public static ClaudeLogin? Get(Account a)
    {
        var e = Cache.GetOrAdd(a.Dir, _ => new Entry());
        lock (e)
        {
            var now = DateTime.UtcNow;
            var every = now - e.LoginOpenedAt < LoginWatch ? AfterLogin : Every;
            if (!e.Busy && now - e.ReadAt >= every)
            {
                e.Busy = true;
                _ = Task.Run(() => Refresh(a, e));
            }
            // Süre okumadan sonra dolmuş olabilir: durumu saklanan bitiş zamanından yeniden hesapla.
            return e.Login is { ExpiresAt: { } exp } l && l.State != "out" ? l with { State = StateOf(exp) } : e.Login;
        }
    }

    static string StateOf(DateTime exp) => exp <= DateTime.UtcNow ? "expired" : exp - DateTime.UtcNow < Soon ? "soon" : "ok";

    static void Refresh(Account a, Entry e)
    {
        ClaudeLogin? result = null;
        try { result = Read(a); }
        finally
        {
            lock (e)
            {
                if (result is not null) e.Login = result;
                e.ReadAt = DateTime.UtcNow;
                e.Busy = false;
            }
        }
    }

    static ClaudeLogin? Read(Account a)
    {
        var psi = new ProcessStartInfo(Launcher.ClaudeExe())
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        };
        foreach (var arg in new[] { "auth", "status", "--json" }) psi.ArgumentList.Add(arg);
        ProjectAccounts.ApplyEnv(psi, a);
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return null;
            p.StandardInput.Close();
            var outTask = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(TimeoutMs))
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                RemoteLog.Info($"Claude giriş durumu zaman aşımı: {a.Id}");
                return null;
            }
            return Parse(outTask.Result);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            RemoteLog.Info($"Claude giriş durumu okunamadı ({a.Id}): {ex.Message}");
            return null;
        }
    }

    /// <summary>`claude auth status --json` çıktısı; giriş yoksa claude sıfırdan farklı çıkışla da aynı JSON'u verir.</summary>
    internal static ClaudeLogin? Parse(string json)
    {
        var start = json.IndexOf('{');
        if (start < 0) return null;
        try
        {
            if (JsonNode.Parse(json[start..]) is not JsonObject o) return null;
            if (o["loggedIn"] is not JsonValue li || !li.TryGetValue<bool>(out var loggedIn)) return null;
            if (!loggedIn) return new("out", null);
            DateTime? exp = o["loginExpiresAt"] is JsonValue v && v.TryGetValue<string>(out var s)
                && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
            return new(exp is { } x ? StateOf(x) : "ok", exp);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    static readonly string[] LoginHosts = { "claude.ai", "anthropic.com", "claude.com" };

    /// <summary>
    /// Giriş akışı gizli süreçte yürür (terminal penceresi yok): `claude auth login` çıktısındaki giriş adresi hesabın Chrome
    /// profilinde açılır (kişisel hesap Profile 1, şirket hesabı kendi profili), kod sorulursa Ayarlar'daki kutudan yazılır.
    /// Süreç başlamazsa eski yola düşer (hesabın klasörüyle terminalde). Bilinen e-posta giriş sayfasına doldurulur.
    /// Sonraki 10 dakika durum sık okunur.
    /// </summary>
    public static bool OpenLogin(Account a, MailSettings mail)
    {
        var e = Cache.GetOrAdd(a.Dir, _ => new Entry());
        lock (e) e.LoginOpenedAt = DateTime.UtcNow;
        var args = new List<string> { "auth", "login" };
        if (Accounts.Email(a) is { } addr) { args.Add("--email"); args.Add(addr); }
        var profile = HubEndpoints.ProfileForAccount(a, mail);
        var exe = Environment.GetEnvironmentVariable("CLAUDE_PANEL_LOGIN_EXE") is { Length: > 0 } t ? t : Launcher.ClaudeExe();
        var psi = new ProcessStartInfo(exe);
        foreach (var x in args) psi.ArgumentList.Add(x);
        ProjectAccounts.ApplyEnv(psi, a);
        if (LoginFlow.Start(LoginKey(a), psi, LoginHosts, url => ChromeProfiles.Open(url, profile)))
        {
            RemoteLog.Info($"Claude girişi panelde başlatıldı: {a.Id}");
            return true;
        }
        var ok = Launcher.OpenClaudeCommand(a, $"Claude girişi: {a.Id}", args);
        RemoteLog.Info(ok ? $"Claude giriş terminali açıldı: {a.Id}" : $"Claude giriş terminali açılamadı: {a.Id}");
        return ok;
    }

    public static string LoginKey(Account a) => "claude:" + a.Id;
}
