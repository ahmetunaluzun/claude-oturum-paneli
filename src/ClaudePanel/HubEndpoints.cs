namespace ClaudePanel;

public sealed record HubKeyRequest(string? Provider, string? Key);
public sealed record HubProfileRequest(string? Dir);
public sealed record HubWorkerRequest(string? Id, bool? Enabled);
public sealed record HubRouteRequest(string? Job, List<string>? Order);
public sealed record HubAccountRequest(string? Id, string? Name, string? Project);
public sealed record HubLoginCodeRequest(string? Id, string? Code);
public sealed record HubCliLoginRequest(string? Tool, string? Code);
public sealed record HubQuotaGuardRequest(string? Id, bool? Enabled);
public sealed record HubGeminiAccountRequest(string? Action, string? Email);

/// <summary>
/// Ayarlar sekmesinin "Hesaplar" bölümü: /api/hub. Claude hesapları (Accounts.cs) kotaları ve varsayılan projeleriyle
/// (ProjectAccounts.cs); tek hesap varken de liste döner (/api/state'teki "accounts" tek hesapta null'dır).
/// Dış servis anahtarları (ApiKeys.cs): durum herkese, bağlama/kaldırma/sayfa açma yalnız bilgisayardan (telefondan 403).
/// Hiçbir yanıtta anahtarın kendisi yoktur.
/// </summary>
public static class HubEndpoints
{
    public static void MapHub(this WebApplication app, Func<HttpContext, bool> authorized, Func<HttpContext, bool> isLocal)
    {
        bool Admin(HttpContext ctx) => isLocal(ctx) && authorized(ctx);

        app.MapGet("/api/hub", (HttpContext ctx, SessionStore store, NightMode night, MailSettings mail) => Results.Json(new
        {
            accounts = AccountCards(store, night),
            keys = KeyCards(),
            // Chrome profil adları ve e-postaları yalnız bilgisayardaki arayüze gider.
            chrome = isLocal(ctx) ? ChromeCard(mail) : null
        }));

        // ---- Claude hesabını düzenleme: görünen ad (boş = Claude'daki ad), hesaba kayıtlı projeyi çıkarma ----
        app.MapPost("/api/hub/account/name", async (HttpContext ctx, SessionStore store, NightMode night) =>
        {
            if (!authorized(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubAccountRequest>();
            if (req?.Id is not { } id || Accounts.Find(id) is null) return Results.NotFound();
            if (!Accounts.Rename(id, req.Name)) return Results.Json(new { error = "name" }, statusCode: 400);
            return Results.Json(new { accounts = AccountCards(store, night) });
        });

        app.MapPost("/api/hub/account/project-remove", async (HttpContext ctx, SessionStore store, NightMode night) =>
        {
            if (!authorized(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubAccountRequest>();
            if (req?.Id is not { } id || req.Project is not { Length: > 0 } p) return Results.BadRequest();
            if (!ProjectAccounts.Remove(id, p)) return Results.NotFound();
            return Results.Json(new { accounts = AccountCards(store, night) });
        });

        app.MapPost("/api/hub/account/quota-guard", async (HttpContext ctx, SessionStore store, NightMode night) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubQuotaGuardRequest>();
            if (req?.Id is not { } id) return Results.NotFound();
            if (Accounts.Find(id) is not { } account) return Results.NotFound();
            if (req.Enabled is not { } enabled) return Results.BadRequest();
            if (!QuotaGuard.Set(account, enabled)) return Results.Json(new { error = "io" }, statusCode: 500);
            return Results.Json(new { accounts = AccountCards(store, night) });
        });

        // Hesabın girişini yeniler: o hesabın klasörüyle terminalde `claude auth login` (ClaudeAuth.cs). Yalnız bilgisayardan.
        app.MapPost("/api/hub/account/login", async (HttpContext ctx, SessionStore store, NightMode night, MailSettings mail) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubAccountRequest>();
            if (req?.Id is not { } id || Accounts.Find(id) is not { } account) return Results.NotFound();
            if (!ClaudeAuth.OpenLogin(account, mail)) return Results.Json(new { error = "terminal" }, statusCode: 500);
            return Results.Json(new { accounts = AccountCards(store, night) });
        });

        // Panelde yürüyen giriş akışının durumu ve kod kutusu (LoginFlow.cs). Kod yanıta/loga girmez.
        app.MapPost("/api/hub/account/login-status", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubAccountRequest>();
            if (req?.Id is not { } id || Accounts.Find(id) is not { } account) return Results.NotFound();
            var st = LoginFlow.Status(ClaudeAuth.LoginKey(account));
            return Results.Json(new { state = st.State, urlOpened = st.UrlOpened, host = st.Host });
        });

        app.MapPost("/api/hub/account/login-code", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubLoginCodeRequest>();
            if (req?.Id is not { } id || Accounts.Find(id) is not { } account) return Results.NotFound();
            return LoginFlow.SendInput(ClaudeAuth.LoginKey(account), req.Code) ? Results.Json(new { ok = true }) : Results.BadRequest();
        });

        app.MapPost("/api/hub/account/login-cancel", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubAccountRequest>();
            if (req?.Id is not { } id || Accounts.Find(id) is not { } account) return Results.NotFound();
            LoginFlow.Cancel(ClaudeAuth.LoginKey(account));
            return Results.Json(new { ok = true });
        });

        // GitHub girişi panelde: gizli süreçte `gh auth login --web`, tek seferlik kod panelde gösterilir, adres kişisel Chrome profilinde açılır.
        app.MapPost("/api/hub/github/login", (HttpContext ctx, MailSettings mail) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            if (GitHubWatch.FindExe() is not { } gh) return Results.Json(new { error = "nogh" }, statusCode: 404);
            var psi = new System.Diagnostics.ProcessStartInfo(gh);
            foreach (var a in new[] { "auth", "login", "--web", "--hostname", "github.com", "--git-protocol", "https" }) psi.ArgumentList.Add(a);
            var profile = ProfileForAccount(null, mail);
            var ok = LoginFlow.Start("github", psi, ["github.com"], url => ChromeProfiles.Open(url, profile), GhCodeRx());
            return ok ? Results.Json(new { ok = true }) : Results.Json(new { error = "start" }, statusCode: 500);
        });

        app.MapPost("/api/hub/github/login-status", (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var st = LoginFlow.Status("github");
            return Results.Json(new { state = st.State, urlOpened = st.UrlOpened, host = st.Host, code = st.Code });
        });

        app.MapPost("/api/hub/github/login-cancel", (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            LoginFlow.Cancel("github");
            return Results.Json(new { ok = true });
        });

        // Codex / Gemini girişi panelde (CliLogins.cs, LoginFlow.cs): {tool:"codex"|"gemini"}. Kod yanıta/loga girmez (Codex cihaz kodu hariç: tek kullanımlık, gösterilir).
        app.MapPost("/api/hub/cli-login/start", async (HttpContext ctx, MailSettings mail) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubCliLoginRequest>();
            if (CliLogins.Get(req?.Tool) is not { } spec) return Results.Json(new { error = "notfound" }, statusCode: 404);
            return CliLogins.Start(spec, SelectedProfile(mail)) ? Results.Json(new { ok = true }) : Results.Json(new { error = "start" }, statusCode: 500);
        });

        app.MapPost("/api/hub/cli-login/status", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubCliLoginRequest>();
            if (req?.Tool is not ("codex" or "gemini")) return Results.NotFound();
            var st = LoginFlow.Status("login:" + req.Tool);
            return Results.Json(new { state = st.State, urlOpened = st.UrlOpened, host = st.Host, code = st.Code });
        });

        app.MapPost("/api/hub/cli-login/code", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubCliLoginRequest>();
            if (req?.Tool is not ("codex" or "gemini")) return Results.NotFound();
            return LoginFlow.SendInput("login:" + req.Tool, req.Code) ? Results.Json(new { ok = true }) : Results.BadRequest();
        });

        app.MapPost("/api/hub/cli-login/cancel", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubCliLoginRequest>();
            if (req?.Tool is not ("codex" or "gemini")) return Results.NotFound();
            LoginFlow.Cancel("login:" + req.Tool);
            return Results.Json(new { ok = true });
        });

        // ---- Yapay zekâ işçileri (Workers.cs) ve iş yönlendirme (Routing.cs) ----
        app.MapGet("/api/workers", () => Results.Json(WorkerCards()));

        app.MapPost("/api/workers", async (HttpContext ctx) =>
        {
            if (!authorized(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubWorkerRequest>();
            if (req?.Id is not { } id || !Workers.Ids.Contains(id) || req.Enabled is not { } on) return Results.BadRequest();
            Workers.Set(id, on);
            return Results.Json(WorkerCards());
        });

        // Antigravity CLI'yi (agy) hemen yeniden dener (kurulumdan sonra); en çok zaman aşımı kadar sürer.
        app.MapPost("/api/workers/gemini/check", async (HttpContext ctx) =>
        {
            if (!authorized(ctx)) return Results.StatusCode(403);
            await Workers.RecheckGemini();
            return Results.Json(WorkerCards());
        });

        app.MapPost("/api/workers/gemini/account", async (HttpContext ctx) =>
        {
            if (!authorized(ctx)) return Results.StatusCode(403);
            if (!GeminiAccounts.Supported) return Results.BadRequest();
            var req = await ctx.Request.ReadFromJsonAsync<HubGeminiAccountRequest>();
            var ok = req?.Action switch { "switch" => GeminiAccounts.Switch(req.Email), "add" => GeminiAccounts.BeginAdd(), "forget" => GeminiAccounts.Forget(req.Email), _ => false };
            if (!ok) return Results.BadRequest();
            if (req!.Action is "switch" or "add") await Workers.RecheckGemini();
            return Results.Json(WorkerCards());
        });

        // project: oturumun klasörü; şirket işiyse kişisel araçlar (Gemini, Higgsfield) atlanır.
        app.MapGet("/api/routing", (string? project) => Results.Json(Routing.Snapshot(project)));

        app.MapPost("/api/routing", async (HttpContext ctx) =>
        {
            if (!authorized(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubRouteRequest>();
            if (Routing.Find(req?.Job) is not { } job || !Routing.SetOrder(job, req!.Order)) return Results.BadRequest();
            return Results.Json(Routing.Snapshot(null));
        });

        // Anahtar sayfasını seçili Chrome profilinde açar. Panel anahtar oluşturmaz.
        app.MapPost("/api/hub/key/open", async (HttpContext ctx, MailSettings mail) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            if (ApiKeys.Find((await ctx.Request.ReadFromJsonAsync<HubKeyRequest>())?.Provider) is not { } p) return Results.BadRequest();
            var opened = ChromeProfiles.Open(p.KeyPage, SelectedProfile(mail));
            return Results.Json(new { opened, url = p.KeyPage });
        });

        // Dene ve kaydet: geçmezse neden ("badkey" | "noperm" | "nobalance" | "network" | "http" | "store"), eski anahtar yerinde kalır.
        app.MapPost("/api/hub/key/save", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var req = await ctx.Request.ReadFromJsonAsync<HubKeyRequest>();
            if (ApiKeys.Find(req?.Provider) is not { } p) return Results.BadRequest();
            return KeyResult(await ApiKeys.TestAndSave(p, req!.Key));
        });

        // Kayıtlı anahtarı yeniden dener (kalan karakter/limit yenilenir).
        app.MapPost("/api/hub/key/check", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            if (ApiKeys.Find((await ctx.Request.ReadFromJsonAsync<HubKeyRequest>())?.Provider) is not { } p) return Results.BadRequest();
            return KeyResult(await ApiKeys.Recheck(p));
        });

        app.MapPost("/api/hub/key/remove", async (HttpContext ctx) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            if (ApiKeys.Find((await ctx.Request.ReadFromJsonAsync<HubKeyRequest>())?.Provider) is not { } p) return Results.BadRequest();
            ApiKeys.Remove(p);
            return Results.Json(new { keys = KeyCards() });
        });

        // Anahtar sayfalarının açılacağı Chrome profili ("" = varsayılan tarayıcı).
        app.MapPost("/api/hub/chrome-profile", async (HttpContext ctx, MailSettings mail) =>
        {
            if (!Admin(ctx)) return Results.StatusCode(403);
            var dir = (await ctx.Request.ReadFromJsonAsync<HubProfileRequest>())?.Dir;
            if (dir is null || (dir is not ("" or DefaultBrowser) && ChromeProfiles.List().All(p => p.Dir != dir))) return Results.BadRequest();
            HubSettings.Update(s => s with { ChromeProfile = dir.Length == 0 ? null : dir });
            return Results.Json(ChromeCard(mail));
        });
    }

    static object WorkerCards()
    {
        var (plan, version) = CodexEndpoints.Info();
        var g = Workers.Gemini();
        return new
        {
            codex = new { enabled = Workers.Enabled("codex"), installed = CodexSessions.Installed, plan, version, account = CodexSessions.AccountEmail(), job = WorkerJobs.Last("codex") },
            gemini = new { enabled = Workers.Enabled("gemini"), state = g.State, version = g.Version, apiKey = ApiKeys.Has("gemini"), job = WorkerJobs.Last("gemini"),
                quota = g.Quota?.Select(q => new { name = q.Name, window = q.Window, remaining = q.Remaining, resetAt = q.ResetAt }), account = GeminiAccounts.Active(), accounts = GeminiAccounts.Saved(), accountSwitch = GeminiAccounts.Supported }
        };
    }

    static IResult KeyResult(ApiKeys.Result r) => r.Error is null
        ? Results.Json(new { keys = KeyCards() })
        : Results.Json(new { error = r.Error, status = r.Status, keys = KeyCards() }, statusCode: 400); // keys: geçmeyen yeniden deneme kayda yazıldı

    static object KeyCards()
    {
        var status = ApiKeys.Status();
        return ApiKeys.Providers.Select(p =>
        {
            var i = status.GetValueOrDefault(p.Id);
            return new
            {
                id = p.Id, name = p.Name, connected = i is not null, last4 = i?.Last4, at = i?.At,
                remaining = i?.Remaining, limit = i?.Limit, tier = i?.Tier, balance = i?.Balance, noLimit = i?.NoLimit, models = i?.Models,
                failAt = i?.FailAt, fail = i?.Fail, failStatus = i?.FailStatus
            };
        }).ToList();
    }

    /// <summary>Ayarlarda açıkça "Varsayılan tarayıcı" seçimi (hub.json ChromeProfile).</summary>
    const string DefaultBrowser = "-";

    /// <summary>
    /// Seçili profil: kullanıcı elle seçtiyse o ("-" = varsayılan tarayıcı → null); seçmediyse otomatik (AutoProfile).
    /// </summary>
    internal static string? SelectedProfile(MailSettings mail)
    {
        if (HubSettings.Get().ChromeProfile is { Length: > 0 } chosen)
            return chosen != DefaultBrowser && ChromeProfiles.List().Any(p => p.Dir == chosen) ? chosen : null;
        return AutoProfile(mail);
    }

    /// <summary>
    /// claude.ai / Claude hesabı sayfaları (bağlayıcılar, yetkilendirme) oturumun KENDİ hesabının Chrome profilinde açılır: şirket
    /// hesabı (Protel) oturumunda kişisel profil açılırsa bağlayıcılar yanlış hesaba bağlanır (13.12.2026). Hesabın giriş e-postası
    /// hiçbir profilde yoksa genel seçime (SelectedProfile) düşer.
    /// </summary>
    static System.Text.RegularExpressions.Regex GhCodeRx() => new(@"\b[A-Z0-9]{4}-[A-Z0-9]{4}\b");

    internal static string? ProfileForAccount(Account? account, MailSettings mail) =>
        account is not null && Accounts.Email(account) is { } email
            && ChromeProfiles.List().FirstOrDefault(p => p.Email?.Equals(email, StringComparison.OrdinalIgnoreCase) == true) is { } p
            ? p.Dir : SelectedProfile(mail);

    /// <summary>
    /// Otomatik profil (kullanıcı 2026-11-26: "ilgili oturuma göre kendisi otomatik davranması lazım"): anahtar sayfaları kişisel
    /// servislerdir (Gemini, OpenRouter, ElevenLabs; şirket verisi bu servislere gitmez), bu yüzden kişisel Claude hesabının
    /// (kuruluş adı olmayan; yoksa varsayılan hesap) giriş e-postasıyla oturum açılmış Chrome profili seçilir. Profil klasörü
    /// ("Profile 1") kuruluma özeldir, e-postadan bulunur. Eşleşme yoksa panelde bağlı Gmail hesabının profili, o da yoksa
    /// varsayılan tarayıcı (null).
    /// </summary>
    static string? AutoProfile(MailSettings mail)
    {
        var profiles = ChromeProfiles.List().Where(p => p.Email is not null).ToList();
        var accts = Accounts.List();
        var personal = accts.FirstOrDefault(a => a.OrgLabel is null) ?? accts.FirstOrDefault();
        if (personal is not null && Accounts.Email(personal) is { } email
            && profiles.FirstOrDefault(p => p.Email!.Equals(email, StringComparison.OrdinalIgnoreCase)) is { } byAccount)
            return byAccount.Dir;
        var emails = mail.Accounts.Select(a => a.Email).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return profiles.FirstOrDefault(p => emails.Contains(p.Email!))?.Dir;
    }

    static object ChromeCard(MailSettings mail)
    {
        var chosen = HubSettings.Get().ChromeProfile;
        var list = ChromeProfiles.List();
        return new
        {
            profiles = list.Select(p => new { dir = p.Dir, name = p.Name, email = p.Email }),
            // "" = otomatik, "-" = varsayılan tarayıcı, ya da elle seçilen profil klasörü
            selected = chosen is { Length: > 0 } c && (c == DefaultBrowser || list.Any(p => p.Dir == c)) ? c : "",
            auto = AutoProfile(mail) ?? ""
        };
    }

    static object AccountCards(SessionStore store, NightMode night)
    {
        var byAccount = ProjectAccounts.All().GroupBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(p => RealCase(p.Key)).Order(StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase);
        return Accounts.List().Select(a => new
        {
            id = a.Id, label = a.Label, isDefault = a.IsDefault, orgLabel = a.OrgLabel, custom = a.Custom, quotaGuard = QuotaGuard.IsOn(a),
            usage = a.IsDefault ? store.Usage(night.RefreshUsageSoon) : store.Usage(a.Dir, () => night.RefreshUsageSoon(a.Dir)),
            login = ClaudeAuth.Get(a) is { } l ? new { state = l.State, expiresAt = l.ExpiresAt } : null,
            // Varsayılan hesapta kayıt tutulmaz: kaydı olmayan her proje onundur.
            projects = a.IsDefault ? [] : byAccount.GetValueOrDefault(a.Id) ?? []
        }).ToList();
    }

    /// <summary>
    /// Proje kayıtları küçük harfle saklanır; gösterim için son klasör adının diskteki yazımı alınır (klasör yoksa kayıttaki hali).
    /// </summary>
    static string RealCase(string path)
    {
        try
        {
            var parent = Path.GetDirectoryName(path);
            var name = Path.GetFileName(path);
            if (parent is null || name.Length == 0 || !Directory.Exists(parent)) return path;
            return Directory.EnumerateDirectories(parent, name).FirstOrDefault() ?? path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return path; }
    }
}
