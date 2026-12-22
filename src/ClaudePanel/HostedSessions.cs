using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ClaudePanel;

public sealed record HostedInfo(string Key, string? SessionId, string Cwd, string? Name, string Status,
    long StartedAt, long StatusSince, string? Model, string? LastError, double CostUsd, string? Task, string? Night,
    IReadOnlyList<BgJob>? Background = null, string? Account = null,
    IReadOnlyList<PermInfo>? Perms = null, IReadOnlyList<McpInfo>? Mcp = null, bool Connectors = false, string? Effort = null, string? Mode = null);

/// <summary>
/// Panelin kendi içinde çalıştırdığı oturumlar: claude -p --input-format stream-json ile açık kalan süreç.
/// Mesaj stdin'e satır olarak yazılır; durum stdout akışından (init / result) izlenir.
/// </summary>
public sealed partial class HostedSessions(ILogger<HostedSessions> log, ContextWindows windows, BackgroundWork background) : IDisposable
{
    static readonly UTF8Encoding Utf8 = new(false);
    static readonly HashSet<string> Models = ["", "opus", "sonnet", "haiku", "fable"];
    // Takma ad ya da önceki sürümün tam kimliği (claude-opus-5-5). Kalıp dar: --model argümanına başka bir şey gitmez.
    static bool ModelOk(string m) => Models.Contains(m)
        || System.Text.RegularExpressions.Regex.IsMatch(m, @"^claude-(opus|sonnet|haiku|fable)-\d{1,2}(-\d{1,2})?$");
    static readonly HashSet<string> Efforts = ["low", "medium", "high", "xhigh", "max"];
    static readonly HashSet<string> Modes = ["default", "acceptEdits", "plan", "auto"];
    readonly ConcurrentDictionary<string, Hosted> _sessions = new();

    sealed class Hosted
    {
        public required string Key;
        public required Process Proc;
        public required string Cwd;
        public string? Name, Model, SessionId, LastError;
        /// <summary>Panelden seçilen düşünme çabası ve izin modu (null: claude'un varsayılanı). Panel kapanınca saklanmaz.</summary>
        public string? Effort, Mode;
        public string Status = "starting";
        public long StartedAt, StatusSince;
        public double Cost;
        public bool Interrupting;
        public List<string> Commands = [];
        public readonly object WriteLock = new();
        /// <summary>Kaydet/temizle/kapat zinciri: önceki adım bitince (result) sıradaki gönderilir.</summary>
        public readonly Queue<string> Then = new();
        public bool StopWhenDone;
        public string? Task; // "clearing" | "closing" | null
        /// <summary>Son yanıtın metni (gece modu karar/bitti işaretini buradan okur).</summary>
        public string? LastResult;
        /// <summary>Gece modu durumu: "decision" (karar bekliyor) | "done" (iş kalmadı) | null. Kullanıcı yazınca silinir.</summary>
        public string? Night;
        /// <summary>Takip sekmesinin arka plan işi: kart olarak görünmez, açılışta geri getirilmez (FollowJobs.cs).</summary>
        public bool Hidden;
        /// <summary>Son yanıt hata ile bitti.</summary>
        public bool LastFailed;
        /// <summary>Ek Claude hesabında çalışıyorsa hesabın kimliği (Accounts.cs); varsayılan hesapta null.</summary>
        public string? Account;
        /// <summary>Mail özeti oturumu: Google bağlayıcıları açık, yalnız okuma araçları (Mail/MailSummary.cs).</summary>
        public bool Mail;
        /// <summary>claude.ai bağlayıcıları (Gmail, Takvim, Drive...) bu oturumda açık (ENABLE_CLAUDEAI_MCP_SERVERS).</summary>
        public bool Connectors;
        /// <summary>Kullanıcının cevabını bekleyen izin istekleri (HostedPermissions.cs).</summary>
        public readonly ConcurrentDictionary<string, PermRequest> Perms = new();
        /// <summary>init mesajındaki MCP sunucuları (ad, durum).</summary>
        public List<(string Name, string Status)> Mcp = [];
        public string? AuthServer;
        public readonly ConcurrentDictionary<string, string> AuthUrls = new();
        public readonly HashSet<string> AuthToolIds = [];
    }

    /// <summary>Panel ya da Windows yeniden başlarken çalışmakta olan oturuma, geri bağlanınca gönderilir.</summary>
    const string ResumePrompt =
        "Panel ya da bilgisayar yeniden başladı; bu oturumdaki iş yarıda kesildi. Önce son durumu kontrol et " +
        "(git status, yarım kalmış dosya düzenlemesi, NEXT_SESSION.md), sonra kaldığın yerden devam et.";

    /// <summary>/smart-clear komutu olmayan kurulumlarda kayıt adımı.</summary>
    const string SavePrompt =
        "Bu oturumu temizlemeden/kapatmadan önce durumu kaydet: proje kökündeki CLAUDE_MEMORY.md'yi " +
        "(yapılanlar, yarım kalanlar, kararlar) ve NEXT_SESSION.md'yi (sıradaki adımlar, dosya yolları, başlangıç noktası) " +
        "güncelle. " + ScheduledJobs.PromiseRule + " Yarım dosya düzenlemesi bırakma. Başka iş yapma; bitince ne kaydettiğini bir iki cümleyle yaz.";

    /// <summary>Kayıt /smart-clear ile yapılıyorsa (istem bizim değil) verilmiş söz kuralı ayrı kısa mesajla, kayıttan SONRA gönderilir.</summary>
    const string PromisePrompt = ScheduledJobs.PromiseRule + " Başka iş yapma; satır eklediysen ya da sildiysen tek cümleyle söyle, yoksa yalnız \"söz yok\" yaz.";

    /// <summary>Kayıttan sonra, kapatmadan/temizlemeden önce: oturum kendi bıraktığı geçici dosyaları ve arka plan süreçlerini toplar.</summary>
    const string CleanupPrompt =
        "Oturumu kapatmadan/temizlemeden önce bu oturumun bıraktığı izleri topla: bu oturumda kendin oluşturduğun geçici dosyaları " +
        "(ör. .tmp-* dosyaları, _onizleme klasörü, tek seferlik betikler, test çıktıları) sil; kendin başlattığın arka plan süreçlerini " +
        "(başsız tarayıcı, dev sunucusu, test kopyası, izleme döngüsü) kapat; git status'ta senin bıraktığın izlenmeyen dosya kalmasın. " +
        "Yalnız bu oturumda oluşturduğunu bildiğin şeye dokun: kullanıcının dosyalarına, açık tarayıcısına, panele ve başka oturumların " +
        "süreçlerine dokunma; NEXT_SESSION.md'deki sıradaki adım için gereken dosyayı silme; emin olmadığını silme, adını yaz. " +
        "Proje bir git deposuysa ardından bu oturumda yaptığın, tamamlanmış değişiklikleri anlamlı mesajla commit et (push yok; " +
        "gizli bilgi içeren dosya, yarım iş ve başka oturumun dosyası commit edilmez); silmemen gereken, senin ürettiğin çıktı " +
        "(test raporu, derleme çıktısı) kalırsa deponun .gitignore'una dar bir kalıp ekle. Böylece depo Takip'te bekleyen iş bırakmaz. " +
        "Başka iş yapma; ne temizlediğini ve commit ettiğini tek cümleyle söyle, ikisi de yoksa yalnız \"temizlik yok\" yaz.";

    public IReadOnlyList<string>? CommandsOf(string key) =>
        _sessions.TryGetValue(key, out var h) ? h.Commands : null;

    /// <summary>Görünen oturumlar (arka plan işleri hariç).</summary>
    public IReadOnlyList<HostedInfo> List() => ListAll(includeHidden: false, withBackground: true);

    /// <summary>Arka plan işleri dahil: aynı projede çalışan oturum denetimi için (ProjectGuard).</summary>
    public IReadOnlyList<HostedInfo> ListAll(bool includeHidden = true, bool withBackground = false)
    {
        // Birden çok hesap varsa varsayılan hesaptaki oturum da hesabıyla etiketlenir (kart rozeti); tek hesapta null.
        var accounts = Accounts.List();
        var def = accounts.Count > 1 ? accounts[0].Id : null;
        return _sessions.Values
            .Where(h => includeHidden || !h.Hidden)
            .Select(h => new HostedInfo(h.Key, h.SessionId, h.Cwd, h.Name, h.Status, h.StartedAt, h.StatusSince,
                h.Model, h.LastError, h.Cost, h.Task, h.Night, withBackground ? background.Of(h.SessionId) : null, h.Account ?? def,
                PermsOf(h), McpOf(h), h.Connectors, h.Effort, h.Mode))
            .OrderBy(h => h.StartedAt).ToList();
    }

    public static string? Validate(string? cwd, string? prompt, string? model)
    {
        if (string.IsNullOrWhiteSpace(cwd) || !Directory.Exists(cwd)) return "folder";
        if (prompt is { Length: > 20_000 }) return "prompt";
        if (model is not null && !ModelOk(model)) return "model";
        return null;
    }

    /// <summary>Yeni oturum açar; resumeId verilirse o oturumu kaldığı yerden sürdürür.</summary>
    /// <param name="hidden">Arka plan işi: oturum listesinde görünmez, diske yazılmaz.</param>
    /// <param name="account">Claude hesabı (Accounts.cs kimliği). Ek hesapta claude o hesabın klasörüyle
    /// (CLAUDE_CONFIG_DIR) başlar. null: projenin kayıtlı hesabı (ProjectAccounts), o da yoksa varsayılan hesap.</param>
    /// <param name="mail">Mail özeti oturumu: claude.ai Gmail/Takvim bağlayıcıları açık, yazma araçları kapalı (MailSummary).</param>
    public string Start(string cwd, string? prompt, string? model, string? name, string? resumeId, bool hidden = false, string? account = null, bool mail = false, bool connectors = false, string? effort = null, string? mode = null)
    {
        if (string.IsNullOrWhiteSpace(prompt)) prompt = null;
        var psi = new ProcessStartInfo(Launcher.ClaudeExe())
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            StandardInputEncoding = Utf8
        };
        foreach (var a in new[] { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose" })
            psi.ArgumentList.Add(a);
        if (!string.IsNullOrEmpty(model)) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(model); }
        if (!string.IsNullOrWhiteSpace(name)) { psi.ArgumentList.Add("--name"); psi.ArgumentList.Add(name.Trim()); }
        if (resumeId is not null && Guid.TryParse(resumeId, out _)) { psi.ArgumentList.Add("--resume"); psi.ArgumentList.Add(resumeId); }
        // Gece koruması panelle birlikte gelir; ~/.claude/hooks altında betik olmayan bilgisayarda (Mac) da çalışır.
        var settingsArg = mail || connectors ? MailSummary.Settings(NightGuard.SettingsArg()) : NightGuard.SettingsArg();
        if (settingsArg is not null) { psi.ArgumentList.Add("--settings"); psi.ArgumentList.Add(settingsArg); }
        if (mail) MailSummary.AddToolArgs(psi);
        // İzin kartı: başsız claude onay isteyen aracı sessizce reddederdi; bayrakla istek panele gelir (HostedPermissions.cs).
        // Arka plan ve mail özeti oturumlarında izleyen yok: eskisi gibi reddedilir.
        if (!hidden && !mail) { psi.ArgumentList.Add("--permission-prompt-tool"); psi.ArgumentList.Add("stdio"); }
        // Panelin yerel MCP sunucusu (oturum açma/yazma/okuma; PanelMcp.cs). Belirteç komut satırına değil ortam değişkenine yazılır.
        if (!hidden && !mail && PanelMcp.ConfigJson() is { } mcpCfg)
        {
            psi.ArgumentList.Add("--mcp-config"); psi.ArgumentList.Add(mcpCfg);
            psi.Environment[PanelMcp.TokenEnv] = PanelMcp.Token;
        }
        var acct = Accounts.Find(account ?? ProjectAccounts.Of(cwd));
        ProjectAccounts.ApplyEnv(psi, acct);

        var sw = Stopwatch.StartNew();
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("claude başlatılamadı");
        var startMs = sw.ElapsedMilliseconds;
        // Panel çökse/öldürülse de claude süreci sahipsiz kalmasın (0.4.5: önceki panelin süreci çalışmaya devam ediyordu).
        KillOnPanelExit.Add(proc);
        var now = Now();
        var h = new Hosted
        {
            Key = Guid.NewGuid().ToString("N")[..12], Proc = proc, Cwd = cwd, Name = name, Model = model,
            SessionId = resumeId, StartedAt = now, StatusSince = now, Status = "idle", Hidden = hidden,
            Account = acct is { IsDefault: false } ? acct.Id : null, Mail = mail, Connectors = connectors,
            Effort = effort is not null && Efforts.Contains(effort) ? effort : null, Mode = mode is not null && Modes.Contains(mode) ? mode : null
        };
        _sessions[h.Key] = h;
        Persist();
        // Yeniden açılışta (geri yükleme, hesap değiştirme) önceki çaba ve izin modu claude'a yeniden bildirilir.
        if (h.Effort is not null) WriteControl(h, new { subtype = "apply_flag_settings", settings = new { effortLevel = h.Effort } });
        if (h.Mode is not null) WriteControl(h, new { subtype = "set_permission_mode", mode = h.Mode });
        // Anonim boru eşzamansız okunamaz: ReadLineAsync her oturumda bir havuz iş parçacığını kalıcı tutuyordu, birkaç oturumda
        // havuz tükenip tüm istekler (telefon dahil) saniyelerce bekliyordu (05.12.2026, dotnet-dump). Okuma adanmış iş parçacığında.
        StartPump(() => PumpStdout(h), "out " + h.Key);
        StartPump(() => PumpStderr(h), "err " + h.Key);
        log.LogInformation("Panel oturumu başladı {Key} klasör={Cwd} model={Model} resume={Resume} hesap={Account}", h.Key, cwd, model, resumeId, h.Account ?? "varsayılan");
        if (!string.IsNullOrWhiteSpace(prompt)) Send(h.Key, prompt);
        // Başlatma süresi dosya loguna: yanıtın geciktiği durumda nedeni (süreç açılışı mı) ölçülebilsin.
        RemoteLog.Info($"Panel oturumu başlatıldı {h.Key}: süreç açılışı {startMs} ms, toplam {sw.ElapsedMilliseconds} ms, klasör {cwd}");
        return h.Key;
    }

    /// <param name="night">true: gece modu gönderdi; kullanıcının yazdığı mesaj gece durumunu (karar bekliyor) siler.</param>
    public bool Send(string key, string text, bool night = false)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited) return false;
        if (!night) h.Night = null;
        var line = JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = text }
        });
        lock (h.WriteLock)
        {
            h.Proc.StandardInput.WriteLine(line);
            h.Proc.StandardInput.Flush();
        }
        h.LastError = null;
        SetStatus(h, "busy");
        return true;
    }

    /// <summary>
    /// Oturumu kaydettirir, kendi bıraktığı geçici dosya/süreçleri topladırır; ardından close ise kapatır, değilse /clear + "devam" ile temiz bağlamda sürdürür
    /// (yeni bağlam NEXT_SESSION.md'den devam eder). Oturum çalışıyorsa zincir o iş bitince başlar.
    /// </summary>
    public bool Wrap(string key, bool close)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited) return false;
        var save = h.Commands.Contains("smart-clear") ? "/smart-clear" : SavePrompt;
        lock (h.Then)
        {
            h.Then.Clear();
            h.Then.Enqueue(save);
            if (save != SavePrompt) h.Then.Enqueue(PromisePrompt);
            h.Then.Enqueue(CleanupPrompt);
            if (!close) { h.Then.Enqueue("/clear"); h.Then.Enqueue("devam"); }
            h.StopWhenDone = close;
            h.Task = close ? "closing" : "clearing";
        }
        if (h.Status == "idle") Advance(h);
        return true;
    }

    /// <summary>Zincirin sıradaki adımı; adım kalmadıysa kapatır ya da zinciri bitirir.</summary>
    void Advance(Hosted h)
    {
        string? next = null;
        var stop = false;
        lock (h.Then)
        {
            if (h.Task is null) return;
            if (h.Then.Count > 0) next = h.Then.Dequeue();
            else if (h.StopWhenDone) stop = true;
            else h.Task = null;
        }
        if (next is not null) Send(h.Key, next);
        else if (stop) _ = System.Threading.Tasks.Task.Run(() => Stop(h.Key));
    }

    /// <summary>Mesajı iş bitince gönderir (oturum boştaysa hemen). Kartta "iş bitince: devam et" olarak görünür.</summary>
    public bool SendWhenDone(string key, string text)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited) return false;
        lock (h.Then)
        {
            h.Then.Clear();
            h.Then.Enqueue(text);
            h.StopWhenDone = false;
            h.Task = "continuing";
        }
        if (h.Status == "idle") Advance(h);
        return true;
    }

    /// <summary>Bekleyen "iş bitince" zincirini iptal eder (çalışan iş sürer).</summary>
    public bool CancelTask(string key)
    {
        if (!_sessions.TryGetValue(key, out var h)) return false;
        CancelChain(h);
        return true;
    }

    void CancelChain(Hosted h)
    {
        lock (h.Then) { h.Then.Clear(); h.StopWhenDone = false; h.Task = null; }
    }

    /// <summary>Çalışan oturumun modelini değiştirir (terminaldeki /model). Boş ad: varsayılan model.</summary>
    public bool SetModel(string key, string model)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited || !ModelOk(model)) return false;
        var line = JsonSerializer.Serialize(new
        {
            type = "control_request",
            request_id = Guid.NewGuid().ToString("N"),
            request = new { subtype = "set_model", model = model == "" ? null : model }
        });
        lock (h.WriteLock)
        {
            h.Proc.StandardInput.WriteLine(line);
            h.Proc.StandardInput.Flush();
        }
        h.Model = model == "" ? null : model;
        Persist();
        return true;
    }

    /// <summary>Çalışan oturumun düşünme çabasını değiştirir (effortLevel ayarı, anında geçerli).</summary>
    public bool SetEffort(string key, string effort)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited || !Efforts.Contains(effort)) return false;
        WriteControl(h, new { subtype = "apply_flag_settings", settings = new { effortLevel = effort } });
        h.Effort = effort;
        Persist();
        return true;
    }

    /// <summary>Çalışan oturumun izin modunu değiştirir (default | acceptEdits | plan | auto).</summary>
    public bool SetMode(string key, string mode)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited || !Modes.Contains(mode)) return false;
        WriteControl(h, new { subtype = "set_permission_mode", mode });
        h.Mode = mode;
        Persist();
        return true;
    }

    static void WriteControl(Hosted h, object request)
    {
        var line = JsonSerializer.Serialize(new { type = "control_request", request_id = Guid.NewGuid().ToString("N"), request });
        lock (h.WriteLock)
        {
            h.Proc.StandardInput.WriteLine(line);
            h.Proc.StandardInput.Flush();
        }
    }

    /// <summary>Çalışan işi keser (oturum açık kalır).</summary>
    public bool Interrupt(string key)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited) return false;
        var line = JsonSerializer.Serialize(new
        {
            type = "control_request",
            request_id = Guid.NewGuid().ToString("N"),
            request = new { subtype = "interrupt" }
        });
        lock (h.WriteLock)
        {
            h.Proc.StandardInput.WriteLine(line);
            h.Proc.StandardInput.Flush();
        }
        h.Interrupting = true;
        foreach (var pid in h.Perms.Keys.ToList()) Respond(h, pid, "deny", "Kullanıcı işi durdurdu.");
        CancelChain(h); // kullanıcı durdurdu: kaydet/temizle zinciri de durur
        return true;
    }

    /// <summary>Oturumu kapatır (konuşma kaydı diskte kalır, sonra sürdürülebilir).</summary>
    public bool Stop(string key) => Stop(key, forget: true);

    /// <summary>
    /// Boştaki panel oturumunu kapatıp aynı konuşmayı öteki hesapla açar (konuşma kayıtları iki hesapta ortak olmalı:
    /// ek hesabın projects klasörü varsayılanınkine bağlı). Hata kodu ya da null; yeni anahtar <paramref name="newKey"/>.
    /// </summary>
    public string? SwitchAccount(string key, string account, out string? newKey)
    {
        newKey = null;
        if (!_sessions.TryGetValue(key, out var h) || h.Hidden) return "missing";
        if (h.Status != "idle" || h.Task is not null) return "busy";
        if (h.SessionId is null) return "generic";
        var target = Accounts.Find(account);
        if (target is null) return "account";
        if ((target.IsDefault ? null : target.Id) == h.Account) return "same";
        var (cwd, model, name, sid, eff, pm) = (h.Cwd, h.Model, h.Name, h.SessionId, h.Effort, h.Mode);
        Stop(key, forget: true);
        newKey = Start(cwd, null, model, name, sid, account: target.Id, effort: eff, mode: pm);
        ProjectAccounts.Set(cwd, target.Id); // proje bundan sonra bu hesapla açılır
        log.LogInformation("Panel oturumu hesap değiştirdi: oturum {Sid} → {Account}", sid, target.Id);
        return null;
    }

    /// <param name="forget">true: kullanıcı kapattı, açılışta geri getirilmez. false: panel kapanıyor, listede kalır.</param>
    bool Stop(string key, bool forget)
    {
        if (!_sessions.TryRemove(key, out var h)) return false;
        if (forget) Persist();
        try
        {
            h.Proc.StandardInput.Close();
            if (!h.Proc.WaitForExit(3000)) h.Proc.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { /* zaten kapanmış */ }
        h.Proc.Dispose();
        return true;
    }

    static void StartPump(Action pump, string name) => new Thread(() => pump()) { IsBackground = true, Name = "Oturum " + name }.Start();

    void PumpStdout(Hosted h)
    {
        try
        {
            string? line;
            while ((line = h.Proc.StandardOutput.ReadLine()) is not null)
                Handle(h, line);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            log.LogDebug("Akış kapandı {Key}: {Msg}", h.Key, ex.Message);
        }
        DropAllPerms(h);
        SetStatus(h, "ended");
    }

    void PumpStderr(Hosted h)
    {
        try
        {
            string? line;
            while ((line = h.Proc.StandardError.ReadLine()) is not null)
                if (!string.IsNullOrWhiteSpace(line)) h.LastError = line.Length > 400 ? line[..400] : line;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    void Handle(Hosted h, string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            var type = r.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (r.TryGetProperty("session_id", out var sid) && sid.ValueKind == JsonValueKind.String
                && sid.GetString() != h.SessionId)
            {
                h.SessionId = sid.GetString();
                Persist();
            }
            if (type == "system" && r.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String)
                h.Model = m.GetString();
            if (type is "control_request" or "control_cancel_request") { HandleControl(h, type, r); return; }
            if (type == "system" && r.TryGetProperty("mcp_servers", out var mcps) && mcps.ValueKind == JsonValueKind.Array)
                ReadMcp(h, mcps);
            if (type is "assistant" or "user") CaptureAuthUrl(h, r, type);
            // Oturumun kullanabildiği / komutları (init olayında gelir): panelde "/" listesi için
            if (type == "system" && r.TryGetProperty("slash_commands", out var sc) && sc.ValueKind == JsonValueKind.Array)
                h.Commands = sc.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()
                    : x.TryGetProperty("name", out var n) ? n.GetString() : null).OfType<string>().ToList();
            if (type == "result")
            {
                if (r.TryGetProperty("total_cost_usd", out var cost) && cost.ValueKind == JsonValueKind.Number)
                    h.Cost = cost.GetDouble();
                windows.LearnFromResult(h.SessionId, r);
                if (r.TryGetProperty("result", out var text) && text.ValueKind == JsonValueKind.String)
                    h.LastResult = text.GetString() is { Length: > 4000 } lr ? lr[..4000] : text.GetString();
                // Kullanıcının durdurduğu iş hata sayılmaz.
                var failed = false;
                h.LastFailed = false;
                var interrupted = h.Interrupting;
                if (h.Interrupting) h.Interrupting = false;
                else if (r.TryGetProperty("is_error", out var err) && err.ValueKind == JsonValueKind.True)
                {
                    h.LastError = r.TryGetProperty("result", out var res) ? res.ToString() : "error";
                    failed = true;
                    h.LastFailed = true;
                }
                MarkQuotaStop(h, r, interrupted, failed);
                SetStatus(h, "idle");
                // Kayıt başarısızsa oturum kapatılmaz/temizlenmez; hata kartta görünür.
                if (failed) CancelChain(h);
                else Advance(h);
            }
        }
        catch (JsonException)
        {
            // JSON olmayan satır: yok say (ör. uyarı metni)
        }
    }

    void SetStatus(Hosted h, string status)
    {
        if (h.Status == status) return;
        var wasBusy = h.Status == "busy";
        h.Status = status;
        h.StatusSince = Now();
        // Çalışıyor bilgisi diskte dursun: Windows yeniden başlarsa yarıda kalan iş açılışta sürdürülür.
        if (wasBusy != (status == "busy") && status != "ended") Persist();
    }

    /// <summary>Oturum hâlâ listede mi (kapatılmadı).</summary>
    public bool Has(string key) => _sessions.ContainsKey(key);

    public bool IsHidden(string key) => _sessions.TryGetValue(key, out var h) && h.Hidden;

    /// <summary>Arka plan işinin izlediği durum: oturum yoksa null.</summary>
    public (string Status, string? LastResult, bool Failed, string? LastError)? Peek(string key) =>
        _sessions.TryGetValue(key, out var h) ? (h.Status, h.LastResult, h.LastFailed, h.LastError) : null;

    /// <summary>Arka plan işini görünen oturuma çevirir (kullanıcının kararı gerekiyor); bundan sonra açılışta da geri gelir.</summary>
    public bool Unhide(string key)
    {
        if (!_sessions.TryGetValue(key, out var h)) return false;
        h.Hidden = false;
        Persist();
        return true;
    }

    /// <summary>Gece modunun okuduğu son yanıt metni.</summary>
    public string? LastResultOf(string key) => _sessions.TryGetValue(key, out var h) ? h.LastResult : null;

    public void SetNight(string key, string? state)
    {
        if (_sessions.TryGetValue(key, out var h)) h.Night = state;
    }

    /// <summary>
    /// Yanıt kota yüzünden mi bitti (QuotaResume.cs): öyleyse oturum "kota bekliyor" olur, kota açılınca NightMode sürdürür.
    /// Kullanıcı durdurduysa, zincir (kaydet/kapat) sürüyorsa ya da karar bekliyorsa işaretlenmez.
    /// </summary>
    void MarkQuotaStop(Hosted h, JsonElement r, bool interrupted, bool isError)
    {
        if (h.Hidden || h.Mail || h.Task is not null || h.Night is not null and not QuotaResume.State) return;
        if (interrupted) { h.Night = null; return; }
        var text = r.TryGetProperty("result", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        var stopped = QuotaResume.LooksLimited(text, isError);
        if (!stopped)
        {
            var acct = Accounts.Find(h.Account);
            var q = acct is { IsDefault: false } ? Quota.Read(acct.Dir, fetch: false) : Quota.Read(fetch: false);
            stopped = QuotaResume.Exhausted(q);
        }
        h.Night = stopped ? QuotaResume.State : null;
        if (stopped) log.LogInformation("Oturum kota yüzünden durdu, kota açılınca sürdürülecek: {Key} {Cwd}", h.Key, h.Cwd);
    }

    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ---- Panel yeniden açılınca oturumları geri getirme ----
    // CLAUDE_PANEL_DATA: test kopyası canlı panelin oturum listesine dokunmasın diye ayrı klasör.
    static readonly string StateFile = Path.Combine(
        Environment.GetEnvironmentVariable("CLAUDE_PANEL_DATA") is { Length: > 0 } d ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudePanel"),
        "hosted.json");
    readonly object _persistLock = new();

    /// <param name="Busy">Kayıt anında çalışıyordu (eski dosyalarda yok → false).</param>
    sealed record Saved(string SessionId, string Cwd, string? Name, string? Model, bool Busy = false, string? Account = null, bool Mail = false, bool Connectors = false, string? Effort = null, string? Mode = null);
    volatile bool _closing; // panel kapanıyor: listeyi artık yeniden yazma (oturumlar tek tek düşerken liste boşalmasın)

    /// <summary>Açık panel oturumlarının listesini diske yazar (oturum kimliği belli olanlar).</summary>
    void Persist()
    {
        if (_closing) return;
        lock (_persistLock)
        {
            // Liste kilit içinde kurulur: RestorePending aynı anda _pending'i değiştirirse dolaşma hata verirdi.
            var list = _sessions.Values.Where(h => h.SessionId is not null && !h.Hidden)
                .Select(h => new Saved(h.SessionId!, h.Cwd, h.Name, h.Model, h.Status == "busy", h.Account, h.Mail, h.Connectors, h.Effort, h.Mode))
                .Concat(_pending) // henüz bağlanamamış olanlar da listede kalır
                .GroupBy(s => s.SessionId).Select(g => g.First()).ToList();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
                var tmp = StateFile + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(list));
                File.Move(tmp, StateFile, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("Panel oturum listesi yazılamadı: {Msg}", ex.Message);
            }
        }
    }

    /// <summary>Panel açılışında, kapanışta açık olan oturumları kaldıkları yerden yeniden bağlar.</summary>
    public int Restore()
    {
        if (!File.Exists(StateFile)) return 0;
        List<Saved>? saved;
        try { saved = JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(StateFile)); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            log.LogWarning("Panel oturum listesi okunamadı: {Msg}", ex.Message);
            return 0;
        }
        _pending = (saved ?? []).Where(s => Guid.TryParse(s.SessionId, out _) && Directory.Exists(s.Cwd)).ToList();
        var n = RestorePending();
        // Başka bir süreçte hâlâ açık olanlar beklemede kalır; o süreç bitince bağlanır (iki süreç aynı konuşmaya yazmasın).
        if (_pending.Count > 0)
            _retry = new Timer(_ => RestorePending(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
        return n;
    }

    List<Saved> _pending = [];
    Timer? _retry;

    int RestorePending()
    {
        var n = 0;
        lock (_persistLock)
        {
            var running = RunningClaude();
            foreach (var s in _pending.ToList())
            {
                if (_sessions.Values.Any(h => h.SessionId == s.SessionId)) { _pending.Remove(s); continue; }
                var other = running.Where(r => r.CommandLine.Contains(s.SessionId, StringComparison.OrdinalIgnoreCase)).ToList();
                // Önceki panelin sahipsiz kalan süreci: çıktısı hiçbir yere gitmiyor, kimse ona yazamıyor → kapat, biz bağlanalım.
                foreach (var r in other.Where(r => r.IsOrphanPanelProcess))
                {
                    log.LogWarning("Önceki panelden sahipsiz kalan oturum süreci kapatılıyor: PID {Pid}, oturum {Sid}", r.Pid, s.SessionId);
                    try { using var op = Process.GetProcessById(r.Pid); op.Kill(entireProcessTree: true); op.WaitForExit(5000); }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
                    { log.LogDebug("Sahipsiz süreç kapatılamadı {Pid}: {Msg}", r.Pid, ex.Message); }
                }
                if (other.Any(r => !r.IsOrphanPanelProcess)) continue;
                _pending.Remove(s);
                var model = s.Model is { } m && (Models.Contains(m) || System.Text.RegularExpressions.Regex.IsMatch(m, "^claude-[a-z0-9.-]+$")) ? m : null;
                // Kayıtta hesap yoksa varsayılan hesapta açılmıştı: projenin hesabına kaymasın.
                var acct = s.Account ?? Accounts.List()[0].Id;
                // Konuşma dosyası yoksa (hiç mesaj yazılmadan kapanan oturum) --resume claude'u hemen kapatıyor, kart boş "ended"
                // kalıyordu (13.12.2026, yeniden başlatma sonrası AI Projeleri kartı). O klasörde yeni oturum açılır.
                var resume = HasTranscript(acct, s.SessionId) ? s.SessionId : null;
                if (resume is null) log.LogWarning("Konuşma dosyası yok, oturum yeni açılıyor: {Sid} klasör={Cwd}", s.SessionId, s.Cwd);
                Start(s.Cwd, s.Busy && resume is not null ? ResumePrompt : null, model, s.Name, resume, account: acct, mail: s.Mail, connectors: s.Connectors, effort: s.Effort, mode: s.Mode);
                if (s.Busy) log.LogInformation("Yarıda kalan iş sürdürülüyor: oturum {Sid} klasör={Cwd}", s.SessionId, s.Cwd);
                n++;
            }
            if (_pending.Count == 0) { _retry?.Dispose(); _retry = null; }
        }
        if (n > 0) log.LogInformation("Panel oturumları geri getirildi: {N}, bekleyen: {P}", n, _pending.Count);
        return n;
    }

    /// <summary>Hesabın projects klasöründe bu oturumun konuşma dosyası var mı? Hesap klasörü bulunamazsa true (eski davranış).</summary>
    static bool HasTranscript(string account, string sessionId)
    {
        var projects = Accounts.Find(account)?.Dir is { } d ? Path.Combine(d, "projects") : null;
        if (projects is null || !Directory.Exists(projects)) return true;
        try { return Directory.EnumerateDirectories(projects).Any(p => File.Exists(Path.Combine(p, sessionId + ".jsonl"))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Geri getirilmeyi bekleyen oturumlar (arayüzde gösterilir).</summary>
    public int PendingCount => _pending.Count;

    /// <summary>Panel kapanırken oturumlar kapatılır ama listede kalır; açılışta geri gelir.</summary>
    public void Dispose()
    {
        Persist();
        _closing = true;
        foreach (var key in _sessions.Keys.ToList()) Stop(key, forget: false);
    }

    public bool AnyBusy => _sessions.Values.Any(h => h.Status == "busy");

    /// <summary>Çalışan panel oturumlarının adları (ad yoksa klasör adı); yeniden başlatma reddinde gösterilir.</summary>
    public IReadOnlyList<string> BusyNames => _sessions.Values.Where(h => h.Status == "busy").Select(NameOf).ToList();

    static string NameOf(Hosted h) => h.Name is { Length: > 0 } n ? n : Path.GetFileName(h.Cwd.TrimEnd('\\', '/'));

    /// <summary>
    /// Oturumların "boşta" olsa da içlerinde süren arka plan işleri (alt ajan, arka plan komutu): yeniden başlatma/kapatma bunları da keser.
    /// Gizli (planlı iş vb.) oturumlar da dahil: onların süreci de kapanır.
    /// </summary>
    public IReadOnlyList<BgJobOf> BackgroundJobs() => _sessions.Values
        .SelectMany(h => background.Of(h.SessionId).Select(j => new BgJobOf(NameOf(h), j))).ToList();
}
