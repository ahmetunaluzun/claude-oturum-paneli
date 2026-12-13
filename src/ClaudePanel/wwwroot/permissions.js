// Panel oturumlarında izin kartı, MCP durumu ve bağlayıcı anahtarı (sunucu: HostedPermissions.cs, 0.38.0).
// Başsız oturumda onay isteyen araç eskiden sessizce reddediliyordu; artık claude izin isteğini panele yollar ve burada kart olarak
// görünür (telefonda da): "İzin ver / Bu oturumda hep izin ver / Reddet". Cevap gelmezse panel isteği reddeder (onaylamaz).
// Kart ve çekmece aynı kapsayıcı doldurucuyu kullanır; düğmeler yalnız içerik değişince yeniden kurulur (tıklama kaybolmasın).
(() => {
  "use strict";
  Object.assign(window.I18N.tr, {
    permReason: "izin bekliyor", permTitle: "İzin bekliyor: {0}", permAllow: "İzin ver", permAlways: "Bu oturumda hep izin ver", permDeny: "Reddet",
    permHint: "Cevap vermezseniz {0} dk sonra reddedilir.", permGone: "Bu istek artık geçerli değil.",
    permFail: "İzin cevabı gönderilemedi.", permServer: "Sunucu: {0}",
    mcpTitle: "MCP sunucuları", mcpConnected: "bağlı", mcpFailed: "bağlanamadı", mcpNeedsAuth: "yetki gerekli", mcpPending: "bağlanıyor",
    mcpAuth: "Yetkilendir", mcpAuthOpen: "Yetkilendirme sayfasını aç", mcpAuthAsked: "Oturumdan yetkilendirme adresi isteniyor; birkaç saniye sonra \"Yetkilendirme sayfasını aç\" görünecek.",
    mcpAuthFail: "Yetkilendirme başlatılamadı.", mcpOpened: "Yetkilendirme sayfası Chrome'da açıldı.",
    mcpCaiNeeds: "{0} claude.ai bağlayıcısı bağlı değil", mcpCaiOpen: "claude.ai'de bağla",
    mcpOkCount: "{0} sunucu bağlı", mcpShow: "Göster", mcpHide: "Gizle",
    connectorsOn: "claude.ai bağlayıcıları açık", connectorsOff: "claude.ai bağlayıcıları kapalı",
    connectorsHint: "Mail, takvim, Drive gibi claude.ai bağlayıcılarını bu oturum için aç/kapat. Değişince oturum aynı konuşmayla yeniden başlar (iş sürerken olmaz).",
    connectorsTurnOn: "Bağlayıcıları aç", connectorsTurnOff: "Bağlayıcıları kapat", connectorsBusy: "Oturum çalışıyor; iş bitince deneyin.",
    connectorsFail: "Bağlayıcı ayarı değiştirilemedi.", connectorsDone: "Oturum bağlayıcı ayarıyla yeniden başladı.",
    newConnectors: "claude.ai bağlayıcılarını (mail, takvim, Drive…) bu oturumda aç"
  });
  Object.assign(window.I18N.en, {
    permReason: "waiting for permission", permTitle: "Waiting for permission: {0}", permAllow: "Allow", permAlways: "Always allow in this session", permDeny: "Deny",
    permHint: "If you don't answer, it is denied after {0} min.", permGone: "This request is no longer valid.",
    permFail: "Could not send the answer.", permServer: "Server: {0}",
    mcpTitle: "MCP servers", mcpConnected: "connected", mcpFailed: "failed", mcpNeedsAuth: "needs sign-in", mcpPending: "connecting",
    mcpAuth: "Sign in", mcpAuthOpen: "Open sign-in page", mcpAuthAsked: "Asking the session for the sign-in address; \"Open sign-in page\" appears in a few seconds.",
    mcpAuthFail: "Could not start sign-in.", mcpOpened: "Sign-in page opened in Chrome.",
    mcpCaiNeeds: "{0} claude.ai connectors not connected", mcpCaiOpen: "Connect on claude.ai",
    mcpOkCount: "{0} servers connected", mcpShow: "Show", mcpHide: "Hide",
    connectorsOn: "claude.ai connectors on", connectorsOff: "claude.ai connectors off",
    connectorsHint: "Turn claude.ai connectors (mail, calendar, Drive…) on or off for this session. The session restarts with the same conversation (not while it is working).",
    connectorsTurnOn: "Turn connectors on", connectorsTurnOff: "Turn connectors off", connectorsBusy: "The session is working; try when it finishes.",
    connectorsFail: "Could not change the connector setting.", connectorsDone: "Session restarted with the new connector setting.",
    newConnectors: "Turn on claude.ai connectors (mail, calendar, Drive…) in this session"
  });
})();

window.PanelPerms = function (d) {
  "use strict";
  const { t, api, toast, REMOTE, reload, openSession, lang } = d;
  const TIMEOUT_MIN = 10; // sunucudaki varsayılan zaman aşımı (HostedPermissions.PermTimeout)

  const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
  const btn = (label, cls, onClick) => {
    const b = el("button", "btn small " + (cls || ""), label);
    b.type = "button";
    b.addEventListener("click", (e) => { e.stopPropagation(); onClick(b); });
    return b;
  };
  const statusText = (s) => ({ connected: t("mcpConnected"), failed: t("mcpFailed"), "needs-auth": t("mcpNeedsAuth"), pending: t("mcpPending") }[s] || s);

  const okOpen = new Set(); // bağlı sunucu listesi açık olan oturumlar (anahtar)

  async function answer(s, p, decision, b) {
    b.parentElement.querySelectorAll("button").forEach(x => { x.disabled = true; });
    const r = await api(`/api/hosted/${encodeURIComponent(s.key)}/permission`, { id: p.id, decision });
    if (!r.ok) toast(t(r.status === 404 ? "permGone" : "permFail"));
    reload();
  }

  async function authenticate(s, m, b) {
    b.disabled = true;
    const r = await api(`/api/hosted/${encodeURIComponent(s.key)}/mcp-auth`, { server: m.name });
    toast(t(r.ok ? "mcpAuthAsked" : "mcpAuthFail"));
    reload();
  }

  async function openAuth(s, m) {
    const r = await api(`/api/hosted/${encodeURIComponent(s.key)}/mcp-auth-open`, { server: m.name });
    toast(t(r.ok ? "mcpOpened" : "mcpAuthFail"));
  }

  async function toggleConnectors(s) {
    if (s.lane === "busy") { toast(t("connectorsBusy")); return; }
    const r = await api(`/api/hosted/${encodeURIComponent(s.key)}/connectors`, { on: !s.connectors });
    if (!r.ok) { toast(t(r.status === 409 ? "connectorsBusy" : "connectorsFail")); return; }
    toast(t("connectorsDone"));
    if (r.data?.key && openSession) openSession(r.data.key);
    reload();
  }

  // İzin kartları (her zaman görünür) + MCP satırı (yalnız `withMcp`: çekmece ve açık kart).
  function fill(box, s, withMcp) {
    if (!box) return;
    const perms = s.kind === "panel" ? (s.perms || []) : [];
    const mcp = s.kind === "panel" && withMcp ? (s.mcp || []) : [];
    const sig = [s.key, s.lane, !!s.connectors, perms.map(p => p.id).join(","), mcp.map(m => m.name + m.status + (m.hasAuthUrl ? "u" : "")).join(","), lang?.() || "", okOpen.has(s.key)].join("|");
    if (box.dataset.sig === sig) return;
    box.dataset.sig = sig;
    box.replaceChildren();
    box.hidden = !perms.length && !mcp.length && !(withMcp && s.kind === "panel");
    if (box.hidden) return;
    for (const p of perms) {
      const card = el("div", "perm-card");
      card.setAttribute("role", "alertdialog");
      card.append(el("strong", "perm-title", t("permTitle", p.display || p.tool)));
      if (p.server) card.append(el("div", "perm-server", t("permServer", p.server)));
      if (p.summary) card.append(el("pre", "perm-summary", p.summary));
      const row = el("div", "perm-actions");
      row.append(btn(t("permAllow"), "primary", (b) => answer(s, p, "allow", b)));
      if (p.canAlways) row.append(btn(t("permAlways"), "", (b) => answer(s, p, "always", b)));
      row.append(btn(t("permDeny"), "danger", (b) => answer(s, p, "deny", b)));
      card.append(row, el("div", "perm-hint", t("permHint", TIMEOUT_MIN)));
      box.append(card);
    }
    if (!withMcp || s.kind !== "panel") return;
    // Bağlanmamış claude.ai bağlayıcıları tek çipte: hepsi claude.ai'nin aynı ayar sayfasında bağlanır (şirket hesabında 13 ayrı
    // "Yetkilendir" çıkıyordu, başsız oturumda hiçbiri çalışmıyordu; 13.12.2026).
    const isCai = (m) => m.status === "needs-auth" && m.name.startsWith("claude.ai ");
    const cai = mcp.filter(isCai);
    const rest = mcp.filter(m => !isCai(m));
    if (mcp.length) {
      const row = el("div", "mcp-row");
      row.title = t("mcpTitle");
      if (cai.length) {
        const chip = el("span", "mcp-chip");
        chip.dataset.status = "needs-auth";
        chip.title = cai.map(m => m.name.slice(10)).join(", ");
        chip.append(el("i", "mcp-dot"), document.createTextNode(t("mcpCaiNeeds", cai.length)));
        if (!REMOTE) chip.append(btn(t("mcpCaiOpen"), "", () => openAuth(s, cai[0])));
        row.append(chip);
      }
      // Bağlı sunucular tek çipte ("N sunucu bağlı", Göster/Gizle); yalnız sorunlular (bağlanamadı, yetki, bağlanıyor) ayrı çip.
      const ok = rest.filter(m => m.status === "connected");
      const shown = okOpen.has(s.key);
      if (ok.length) {
        const chip = el("span", "mcp-chip");
        chip.dataset.status = "connected";
        chip.title = ok.map(m => m.name).join(", ");
        chip.append(el("i", "mcp-dot"), document.createTextNode(t("mcpOkCount", ok.length)));
        chip.append(btn(t(shown ? "mcpHide" : "mcpShow"), "", () => {
          if (shown) okOpen.delete(s.key); else okOpen.add(s.key);
          fill(box, s, withMcp);
        }));
        row.append(chip);
      }
      for (const m of rest) {
        if (m.status === "connected" && !shown) continue;
        const chip = el("span", "mcp-chip");
        chip.dataset.status = m.status;
        chip.append(el("i", "mcp-dot"), document.createTextNode(`${m.name}: ${statusText(m.status)}`));
        if (m.status === "needs-auth") {
          chip.append(m.hasAuthUrl && !REMOTE
            ? btn(t("mcpAuthOpen"), "primary", () => openAuth(s, m))
            : btn(t("mcpAuth"), "", (b) => authenticate(s, m, b)));
        }
        row.append(chip);
      }
      box.append(row);
    }
    const conn = btn(s.connectors ? t("connectorsTurnOff") : t("connectorsTurnOn"), "", () => toggleConnectors(s));
    conn.title = t("connectorsHint");
    const crow = el("div", "conn-row");
    crow.append(el("span", "conn-state", s.connectors ? t("connectorsOn") : t("connectorsOff")), conn);
    box.append(crow);
  }

  return { fill };
};
