using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ClaudePanel;

/// <summary>Kartta gösterilen bekleyen izin isteği (araç adı, kısa özet; tam girdi sunucuda kalır).</summary>
public sealed record PermInfo(string Id, string Tool, string? Display, string? Server, string Summary, bool CanAlways, long Since);

/// <summary>Oturumun init mesajındaki MCP sunucusu: connected | failed | needs-auth | pending ...</summary>
public sealed record McpInfo(string Name, string Status, bool HasAuthUrl);

/// <summary>
/// Panel oturumlarında izin akışı ve MCP durumu (0.38.0). Başsız `claude -p` onay isteyen aracı (MCP, dosya yazma vb.) sessizce
/// reddediyordu. `--permission-prompt-tool stdio` ile claude izin isteğini stdout'a `control_request / can_use_tool` olarak yazar;
/// panel bunu kartta gösterir, kullanıcının cevabını `control_response` olarak stdin'e geri yazar.
///   • settings.json kuralları ve NightGuard hook'u claude içinde ÖNCE çalışır: izin verilen/engellenen araç buraya hiç gelmez.
///   • Cevap gelmezse (zaman aşımı, oturum kapanması, kesme) istek REDDEDİLİR; hiçbir yolla kendiliğinden onaylanmaz.
///   • Gizli (arka plan) ve mail özeti oturumlarında bayrak verilmez: onları izleyen kimse yok, eskisi gibi reddedilir.
/// </summary>
public sealed partial class HostedSessions
{
    /// <summary>Cevapsız izin isteği bu süre sonra reddedilir (test için CLAUDE_PANEL_PERM_TIMEOUT_SEC).</summary>
    static readonly TimeSpan PermTimeout = TimeSpan.FromSeconds(
        int.TryParse(Environment.GetEnvironmentVariable("CLAUDE_PANEL_PERM_TIMEOUT_SEC"), out var s) && s > 0 ? s : 600);
    const int MaxPendingPerms = 20;

    sealed class PermRequest(string id, string tool, string? display, string? server, string summary, string inputRaw, string? suggestionsRaw, long since)
    {
        public readonly string Id = id, Tool = tool, Summary = summary, InputRaw = inputRaw;
        public readonly string? Display = display, Server = server, SuggestionsRaw = suggestionsRaw;
        public readonly long Since = since;
        public Timer? Timer;
    }

    IReadOnlyList<PermInfo>? PermsOf(Hosted h) => h.Perms.IsEmpty ? null
        : h.Perms.Values.OrderBy(p => p.Since).Select(p => new PermInfo(p.Id, p.Tool, p.Display, p.Server, p.Summary, p.SuggestionsRaw is not null, p.Since)).ToList();

    static IReadOnlyList<McpInfo>? McpOf(Hosted h) => h.Mcp.Count == 0 ? null
        : h.Mcp.Select(m => new McpInfo(m.Name, m.Status, h.AuthUrls.ContainsKey(m.Name) || (m.Status == "needs-auth" && IsClaudeAiServer(m.Name)))).ToList();

    /// <summary>claude'dan gelen kontrol isteği: can_use_tool → bekleyen izin; control_cancel_request → düşür.</summary>
    void HandleControl(Hosted h, string? type, JsonElement r)
    {
        if (type == "control_cancel_request")
        {
            if (r.TryGetProperty("request_id", out var cid) && cid.GetString() is { } c) DropPerm(h, c);
            return;
        }
        if (type != "control_request" || !r.TryGetProperty("request", out var req)
            || !r.TryGetProperty("request_id", out var ridEl) || ridEl.GetString() is not { Length: > 0 and <= 200 } rid) return;
        var subtype = req.TryGetProperty("subtype", out var st) ? st.GetString() : null;
        if (subtype != "can_use_tool")
        {
            // Tanımadığımız istek: claude cevap beklemesin, hatayla kapat.
            WriteControl(h, new JsonObject { ["subtype"] = "error", ["request_id"] = rid, ["error"] = "unsupported" });
            return;
        }
        var tool = req.TryGetProperty("tool_name", out var tn) ? tn.GetString() ?? "" : "";
        var input = req.TryGetProperty("input", out var inp) ? inp.GetRawText() : "{}";
        // Çok fazla bekleyen istek (kontrolden çıkmış döngü): yenisini hemen reddet.
        if (h.Perms.Count >= MaxPendingPerms || tool.Length == 0 || tool.Length > 200)
        {
            WriteControl(h, ControlResponse(rid, DenyBody("Panel: bekleyen izin isteği sınırı aşıldı.")));
            return;
        }
        var display = req.TryGetProperty("display_name", out var dn) && dn.ValueKind == JsonValueKind.String ? Trim(dn.GetString(), 120) : null;
        string? server = null;
        if (req.TryGetProperty("mcp_server", out var ms) && ms.ValueKind == JsonValueKind.Object && ms.TryGetProperty("name", out var msn))
            server = Trim(msn.GetString(), 120);
        var suggestions = req.TryGetProperty("permission_suggestions", out var ps) && ps.ValueKind == JsonValueKind.Array && ps.GetArrayLength() > 0
            ? ps.GetRawText() : null;
        var p = new PermRequest(rid, tool, display, server, Trim(MaskSecrets(input), 600) ?? "", input, suggestions, Now());
        h.Perms[rid] = p;
        // Cevapsız kalırsa reddet (onaylama değil).
        p.Timer = new Timer(_ => Respond(h, rid, "deny", "Panel: izin isteği zaman aşımına uğradı."), null, PermTimeout, Timeout.InfiniteTimeSpan);
        log.LogInformation("İzin isteği {Key}: araç {Tool}", h.Key, tool); // girdi (komut, yol) loglanmaz
    }

    static readonly Regex SecretValue = new(
        "(\"[^\"]*(?:pass|parola|sifre|şifre|token|secret|key|anahtar|auth|bearer|credential)[^\"]*\"\\s*:\\s*)\"(?:[^\"\\\\]|\\\\.)*\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    /// <summary>Kartta görünen özetten parola/token/anahtar değerlerini gizler (ekran paylaşımı, telefon); ham girdi sunucuda kalır.</summary>
    internal static string MaskSecrets(string input)
    {
        try { return SecretValue.Replace(input, "$1\"***\""); }
        catch (RegexMatchTimeoutException) { return "(özet gizlendi)"; }
    }

    static string? Trim(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max] + "…";

    static JsonObject DenyBody(string message) => new() { ["behavior"] = "deny", ["message"] = message };

    static JsonObject ControlResponse(string rid, JsonObject body) => new()
    {
        ["subtype"] = "success", ["request_id"] = rid, ["response"] = body
    };

    void WriteControl(Hosted h, JsonObject response)
    {
        var line = new JsonObject { ["type"] = "control_response", ["response"] = response }.ToJsonString();
        try
        {
            lock (h.WriteLock)
            {
                h.Proc.StandardInput.WriteLine(line);
                h.Proc.StandardInput.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            log.LogDebug("Kontrol cevabı yazılamadı {Key}: {Msg}", h.Key, ex.Message);
        }
    }

    void DropPerm(Hosted h, string id)
    {
        if (h.Perms.TryRemove(id, out var p)) p.Timer?.Dispose();
    }

    /// <summary>Oturum bitti/kesildi: bekleyen istekler düşer (cevaplayacak süreç yok).</summary>
    void DropAllPerms(Hosted h)
    {
        foreach (var id in h.Perms.Keys.ToList()) DropPerm(h, id);
    }

    /// <summary>Kullanıcının kararı: "allow" | "always" (bu oturumda hep) | "deny". Hata kodu ya da null.</summary>
    public string? RespondPermission(string key, string id, string decision)
    {
        if (!_sessions.TryGetValue(key, out var h)) return "missing";
        if (decision is not ("allow" or "always" or "deny")) return "decision";
        return Respond(h, id, decision, decision == "deny" ? "Kullanıcı izin vermedi (panel)." : null) ? null : "gone";
    }

    bool Respond(Hosted h, string id, string decision, string? denyMessage)
    {
        if (!h.Perms.TryRemove(id, out var p)) return false; // başkası (kullanıcı/zaman aşımı) zaten cevapladı
        p.Timer?.Dispose();
        JsonObject body;
        if (decision == "deny") body = DenyBody(denyMessage ?? "Reddedildi.");
        else
        {
            body = new JsonObject { ["behavior"] = "allow", ["updatedInput"] = JsonNode.Parse(p.InputRaw) };
            // "Bu oturumda hep": claude'un önerdiği kural, yalnız bu oturum için (kalıcı ayar dosyasına yazılmaz).
            if (decision == "always" && p.SuggestionsRaw is not null && JsonNode.Parse(p.SuggestionsRaw) is JsonArray sug)
            {
                foreach (var s in sug.OfType<JsonObject>()) s["destination"] = "session";
                body["updatedPermissions"] = sug;
            }
        }
        WriteControl(h, ControlResponse(p.Id, body));
        log.LogInformation("İzin cevabı {Key}: {Tool} → {Decision}", h.Key, p.Tool, decision);
        return true;
    }

    // ---- MCP durumu ----

    static readonly Regex ServerName = new(@"^[A-Za-z0-9_.:\- ]{1,100}$", RegexOptions.Compiled);
    static readonly Regex UrlRe = new(@"https://[^\s""'<>\\)\]]+", RegexOptions.Compiled);

    static string ToolSegment(string server) => Regex.Replace(server, "[^A-Za-z0-9_-]", "_");

    /// <summary>init mesajındaki mcp_servers: ad + durum.</summary>
    static void ReadMcp(Hosted h, JsonElement servers)
    {
        var list = new List<(string, string)>();
        foreach (var s in servers.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Object) continue;
            var name = s.TryGetProperty("name", out var n) ? n.GetString() : null;
            var status = s.TryGetProperty("status", out var st) ? st.GetString() : null;
            if (name is { Length: > 0 and <= 100 } && status is { Length: > 0 and <= 40 }) list.Add((name, status));
        }
        h.Mcp = list;
    }

    /// <summary>"Yetkilendir": oturuma sunucunun authenticate aracını çağırtır; dönen adres Handle'da yakalanır.</summary>
    public string? McpAuthenticate(string key, string server)
    {
        if (!_sessions.TryGetValue(key, out var h) || h.Proc.HasExited) return "missing";
        if (!ServerName.IsMatch(server) || !h.Mcp.Any(m => m.Name == server && m.Status == "needs-auth")) return "server";
        h.AuthServer = server;
        h.AuthUrls.TryRemove(server, out _);
        var tool = $"mcp__{ToolSegment(server)}__authenticate";
        return Send(key, $"{tool} aracını çağır ve yalnız dönen yetkilendirme adresini yaz; başka işlem yapma.") ? null : "missing";
    }

    /// <summary>Yetkilendirme adresi (yalnız https) ve oturum; yoksa null.</summary>
    public string? McpAuthUrl(string key, string server) =>
        !_sessions.TryGetValue(key, out var h) ? null
        : h.AuthUrls.TryGetValue(server, out var u) ? u
        // claude.ai bağlayıcısı claude.ai'de bağlanır; başsız oturumda authenticate aracı yok (13.12.2026, şirket hesabında
        // 13 bağlayıcı tek tek "Yetkilendir" istiyor, hiçbiri çalışmıyordu).
        : IsClaudeAiServer(server) && h.Mcp.Any(m => m.Name == server && m.Status == "needs-auth") ? ClaudeAiConnectorsUrl : null;

    /// <summary>Oturumun Claude hesabı (varsayılan hesapta listedeki varsayılan); oturum yoksa null.</summary>
    public Account? AccountOf(string key) =>
        !_sessions.TryGetValue(key, out var h) ? null : Accounts.Find(h.Account) ?? Accounts.List().FirstOrDefault(a => a.IsDefault);

    internal const string ClaudeAiConnectorsUrl = "https://claude.ai/settings/connectors";
    internal static bool IsClaudeAiServer(string server) => server.StartsWith("claude.ai ", StringComparison.Ordinal);

    /// <summary>Oturumdaki araç sonucunda authenticate aracının döndürdüğü adresi yakalar (yalnız kullanıcının başlattığı sunucu için).</summary>
    static void CaptureAuthUrl(Hosted h, JsonElement r, string? type)
    {
        if (h.AuthServer is not { } server || r.ValueKind != JsonValueKind.Object
            || !r.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object
            || !msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
        var tool = $"mcp__{ToolSegment(server)}__authenticate";
        foreach (var c in content.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            var ctype = c.TryGetProperty("type", out var ct) ? ct.GetString() : null;
            if (type == "assistant" && ctype == "tool_use" && c.TryGetProperty("name", out var nm) && nm.GetString() == tool
                && c.TryGetProperty("id", out var id) && id.GetString() is { } tid)
                h.AuthToolIds.Add(tid);
            else if (type == "user" && ctype == "tool_result" && c.TryGetProperty("tool_use_id", out var rid)
                     && rid.GetString() is { } uid && h.AuthToolIds.Contains(uid))
            {
                var text = FlattenText(c.TryGetProperty("content", out var cc) ? cc : default);
                var m = UrlRe.Match(text);
                if (m.Success && Uri.TryCreate(m.Value, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0)
                    h.AuthUrls[server] = u.AbsoluteUri;
            }
        }
    }

    static string FlattenText(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String) return e.GetString() ?? "";
        if (e.ValueKind != JsonValueKind.Array) return "";
        var sb = new StringBuilder();
        foreach (var x in e.EnumerateArray())
            if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString()).Append('\n');
        return sb.ToString();
    }

    /// <summary>Bağlayıcıları (claude.ai MCP) aç/kapat: boştaki oturum aynı konuşmayla yeniden başlar.</summary>
    public string? SetConnectors(string key, bool on, out string? newKey)
    {
        newKey = null;
        if (!_sessions.TryGetValue(key, out var h) || h.Hidden || h.Mail) return "missing";
        if (h.Status != "idle" || h.Task is not null) return "busy";
        if (h.SessionId is null) return "generic";
        if (h.Connectors == on) return "same";
        var (cwd, model, name, sid, acct, eff, pm) = (h.Cwd, h.Model, h.Name, h.SessionId, h.Account ?? Accounts.List()[0].Id, h.Effort, h.Mode);
        Stop(key, forget: true);
        newKey = Start(cwd, null, model, name, sid, account: acct, connectors: on, effort: eff, mode: pm);
        return null;
    }

    /// <summary>Panelin MCP sunucusunun (PanelMcp.cs) oturum anahtarı → durum/ad bilgisi için.</summary>
    internal (string Key, string? SessionId, string Cwd, string? Name, string Status, string? Account, string? Model)? InfoOf(string key) =>
        _sessions.TryGetValue(key, out var h) && !h.Hidden ? (h.Key, h.SessionId, h.Cwd, h.Name, h.Status, h.Account, h.Model) : null;
}
