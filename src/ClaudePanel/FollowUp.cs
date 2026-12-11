using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudePanel;

/// <param name="NoUpstream">Dalın izlediği uzak dal yok (uzak depo var).</param>
public sealed record FollowRepo(string Name, string Path, string Branch, int Dirty, int Ahead, bool NoUpstream);

/// <param name="State">"ok" | "nogit" (git bulunamadı).</param>
public sealed record FollowGit(string State, IReadOnlyList<FollowRepo> Repos, int Clean, int Failed);

/// <param name="Root">Proje kökü (git kökü; yoksa klasör): oturumdaki projeyi tanımak için.</param>
public sealed record FollowNext(string Name, string Cwd, long UpdatedAt, string Summary, string Root);

/// <param name="Drive">Güncelleme kütüklerindeki "Drive'a yüklenecek" satırları (DriveLedger.cs).</param>
/// <param name="Sched">Zamanlanmış işler: zamanlayıcı görevleri, Claude görev dosyaları, verilmiş sözler (ScheduledJobs.cs).</param>
/// <param name="Loops">Açık oturumlardaki tekrarlı işler; her okumada canlı hesaplanır (LoopScan.cs).</param>
/// <param name="QuotaLow">Kota düşükse kalan yüzdeler (tekrarlı iş uyarısı için); değilse null.</param>
/// <param name="Github">Kullanıcının depolarındaki açık issue ve PR'lar; her okumada son bilinen durum (GitHubWatch.cs).</param>
/// <param name="Mail">Mail hesaplarının süzgece uyan konuşmaları ve önümüzdeki 24 saatin etkinlikleri (Mail/MailWatch.cs).</param>
public sealed record FollowSnapshot(long CheckedAt, bool Scanning, FollowGit Git, IReadOnlyList<FollowNext> Next, UpdateInfo Updates, IReadOnlyList<FollowDrive> Drive,
    FollowSched Sched, IReadOnlyList<LoopInfo> Loops, SchedQuota? QuotaLow, ClaudeUpdateState? ClaudeUpdate = null, GhSnapshot? Github = null, MailSnapshot? Mail = null);

/// <summary>
/// "Takip" sekmesinin kota harcamayan kaynakları: bilinen projelerin git durumu, NEXT_SESSION.md dosyaları ve
/// güncellemeler (UpdateCheck). Tarama arka planda yapılır, sonuç önbellekte durur; ağ yalnız güncelleme denetiminde kullanılır
/// (git fetch yapılmaz). Yeni kaynak (takvim, mail) eklenirken: anlık görüntüye alan + Scan'e adım.
/// </summary>
public sealed partial class FollowUp(Transcripts transcripts, UpdateCheck updates, ClaudeUpdater claudeUpdater, ScheduledJobs sched, GitHubWatch github, MailWatch mail, ILogger<FollowUp> log)
{
    static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(150);
    const int GitTimeoutMs = 5000;
    const int SummaryMax = 140;
    const string NextFile = "NEXT_SESSION.md";

    static readonly FollowSnapshot Empty = new(0, true, new FollowGit("ok", [], 0, 0), [], UpdateInfo.Unknown, [], FollowSched.Empty, [], null);
    volatile FollowSnapshot _snap = Empty;
    volatile IReadOnlyDictionary<string, string> _ghRoots = new Dictionary<string, string>();
    int _scanning, _again;

    /// <summary>Son anlık görüntü; bayatsa (ya da hiç yoksa) arka planda yeniler.</summary>
    public FollowSnapshot Get()
    {
        var s = _snap;
        if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - s.CheckedAt > StaleAfter.TotalMilliseconds) Refresh();
        return s with { Scanning = _scanning == 1, Loops = sched.Loops(), QuotaLow = ScheduledJobs.QuotaLow(), ClaudeUpdate = claudeUpdater.State, Github = github.Snapshot(_ghRoots), Mail = mail.Snapshot() };
    }

    /// <summary>Yeniden tarar; tarama sürüyorsa o bitince bir kez daha (süren tarama değişiklikten önceki durumu okumuş olabilir).</summary>
    public void ForceRefresh()
    {
        Interlocked.Exchange(ref _again, 1);
        Refresh();
    }

    /// <summary>Arka planda yeniden tarar (aynı anda tek tarama).</summary>
    public void Refresh()
    {
        if (Interlocked.Exchange(ref _scanning, 1) == 1) return;
        Interlocked.Exchange(ref _again, 0);
        _ = Task.Run(async () =>
        {
            try { _snap = await Scan(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                log.LogWarning("Takip taraması yarıda kaldı: {Msg}", ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _scanning, 0);
                if (Interlocked.Exchange(ref _again, 0) == 1) Refresh();
            }
        });
    }

    async Task<FollowSnapshot> Scan()
    {
        var projects = transcripts.Projects();
        var roots = projects.Select(p => GitRoot(p.Cwd)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var git = ScanGit(roots);
        if (github.Enabled && git.State == "ok") _ghRoots = GitHubRoots(roots);
        var next = ScanNext(projects);
        // Kütükler proje klasörlerinde ve git köklerinde aranır (alt klasör taranmaz).
        var drive = DriveLedger.Scan(projects.SelectMany(p => new[] { p.Cwd, ProjectRoots.Of(p.Cwd) }).Where(Directory.Exists));
        var jobs = sched.Scan(projects);
        var upd = await updates.Check();
        // Yeni Claude Code sürümü: panel kendisi günceller (aynı sürüm için bir kez); bitince yeniden taranır.
        if (upd.Claude.Newer && upd.Claude.Latest is { } latest) claudeUpdater.Auto(latest, ForceRefresh);
        return new FollowSnapshot(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), false, git, next, upd, drive, jobs, [], null);
    }

    // ---- Git ----

    FollowGit ScanGit(List<string> roots)
    {
        var repos = new List<FollowRepo>();
        int clean = 0, failed = 0;
        foreach (var root in roots)
        {
            string? status;
            try { status = Git(root, [.. GitOps.RawPaths, "status", "--porcelain=v2", "--branch"]); }
            catch (Win32Exception)
            {
                log.LogInformation("Takip: git bulunamadı, depo durumu gösterilmiyor");
                return new FollowGit("nogit", [], 0, 0);
            }
            if (status is null) { failed++; continue; }
            var repo = ParseStatus(root, status, () => Git(root, [.. GitOps.RawPaths, "diff", "--name-only"]));
            // Uzak depo hiç yoksa "uzak dal yok" uyarısı anlamsız: yalnız commit'lenmemiş dosyalar sayılır.
            if (repo.NoUpstream && string.IsNullOrWhiteSpace(Git(root, "remote"))) repo = repo with { NoUpstream = false };
            if (repo.Dirty == 0 && repo.Ahead == 0 && !repo.NoUpstream) clean++;
            else repos.Add(repo);
        }
        return new FollowGit("ok", repos.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), clean, failed);
    }

    static string? GitRoot(string cwd) => ProjectRoots.GitRoot(cwd);

    static readonly TimeSpan OriginTtl = TimeSpan.FromHours(1);
    readonly Dictionary<string, (string? Repo, DateTime At)> _origins = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// "sahip/depo" (küçük harf) → yerel git kökü: origin uzak adresi GitHub olan depolar (Takip → GitHub satırındaki
    /// "Oturumda ele al" için). Adres depo başına saatte bir okunur (yalnız tarama iş parçacığından çağrılır).
    /// </summary>
    Dictionary<string, string> GitHubRoots(List<string> roots)
    {
        var map = new Dictionary<string, string>();
        foreach (var root in roots)
        {
            if (!_origins.TryGetValue(root, out var o) || DateTime.UtcNow - o.At > OriginTtl)
                _origins[root] = o = (GitHubWatch.RepoOf(Git(root, "config", "--get", "remote.origin.url")), DateTime.UtcNow);
            if (o.Repo is not null) map.TryAdd(o.Repo.ToLowerInvariant(), root);
        }
        return map;
    }

    /// <summary>`git status --porcelain=v2 --branch` çıktısı: başlık satırları (# branch.*) + dosya satırları.</summary>
    static FollowRepo ParseStatus(string root, string status, Func<string?> changedNames)
    {
        string branch = "";
        int ahead = 0;
        var files = new List<string>();
        var upstream = false;
        foreach (var raw in status.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.StartsWith("# branch.head ", StringComparison.Ordinal)) branch = line[14..];
            else if (line.StartsWith("# branch.upstream ", StringComparison.Ordinal)) upstream = true;
            else if (line.StartsWith("# branch.ab ", StringComparison.Ordinal))
            {
                var plus = line.Split(' ').FirstOrDefault(x => x.StartsWith('+'));
                if (plus is not null) int.TryParse(plus[1..], out ahead);
            }
            else if (line[0] != '#') files.Add(line);
        }
        // Yalnız zaman damgası değişmiş dosya ve Drive artığı sayılmaz (GitOps.CountDirty); commit işi de aynı sayımı kullanır.
        var dirty = files.Count == 0 ? 0 : GitOps.CountDirty(root, files, changedNames);
        return new FollowRepo(Path.GetFileName(root) is { Length: > 0 } n ? n : root, root, branch, dirty, ahead, !upstream);
    }

    /// <summary>
    /// git'i depo klasöründe zaman aşımıyla çalıştırır; başarısızsa null. Ağa çıkmaz, dizin kilidi almaz
    /// (GIT_OPTIONAL_LOCKS=0: çalışan bir oturumun git işlemiyle çakışmasın). git yoksa Win32Exception fırlatır.
    /// </summary>
    string? Git(string root, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var p = Process.Start(psi);
        if (p is null) return null;
        try
        {
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            var read = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(GitTimeoutMs) || !read.Wait(1000))
            {
                p.Kill(entireProcessTree: true);
                log.LogInformation("Takip: git {Cmd} zaman aşımına uğradı ({Root})", args[0], root);
                return null;
            }
            if (p.ExitCode != 0) { log.LogDebug("Takip: git {Cmd} çıkış {Code} ({Root})", args[0], p.ExitCode, root); return null; }
            return read.Result;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or AggregateException)
        {
            log.LogDebug("Takip: git çalıştırılamadı ({Root}): {Msg}", root, ex.Message);
            return null;
        }
    }

    // ---- Sıradaki işler (NEXT_SESSION.md) ----

    static List<FollowNext> ScanNext(IReadOnlyList<Transcripts.ProjectInfo> projects)
    {
        var list = new List<FollowNext>();
        foreach (var dir in projects.Select(p => p.Cwd.TrimEnd('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var f = new FileInfo(Path.Combine(dir, NextFile));
                if (!f.Exists) continue;
                list.Add(new FollowNext(Path.GetFileName(dir) is { Length: > 0 } n ? n : dir, dir,
                    new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds(), Summary(f.FullName), ProjectRoots.Of(dir)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* kayıt başına: sonraki proje */ }
        }
        return list.OrderByDescending(n => n.UpdatedAt).ToList();
    }

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")] private static partial Regex MdLink();
    [GeneratedRegex(@"^\s*(?:[-*+]\s+|\d+[.)]\s+|#+\s*)+")] private static partial Regex MdLead();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>
    /// Dosyanın ilk anlamlı satırı, markdown işaretleri temizlenmiş. Başlık, alıntı (>) ve çizgi satırları atlanır
    /// (şablonda ilk başlık hep "Sonraki Oturum Planı"dır, bilgi vermez); başka satır yoksa ilk başlık kullanılır.
    /// </summary>
    static string Summary(string file)
    {
        string? heading = null;
        using var r = new StreamReader(file, Encoding.UTF8);
        for (var i = 0; i < 80 && r.ReadLine() is { } raw; i++)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '>' || line.Trim('-', '=', '*', '_', ' ').Length == 0) continue;
            if (line[0] == '#') { heading ??= Clean(line); continue; }
            if (Clean(line) is { Length: > 0 } text) return text;
        }
        return heading ?? "";
    }

    static string Clean(string line)
    {
        var s = MdLink().Replace(line, "$1");
        s = MdLead().Replace(s, "");
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        s = Spaces().Replace(s, " ").Trim();
        return s.Length > SummaryMax ? s[..(SummaryMax - 1)].TrimEnd() + "…" : s;
    }
}
