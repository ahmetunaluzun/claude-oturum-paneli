// Hesaba göre gruplama (birden çok Claude hesabı): her hesap bir blok; başlıkta 5 saatlik + haftalık kota, altında o
// hesapta çalışan oturumların "Sizi bekliyor" / "Çalışıyor" şeritleri. Tek hesapta panel eski düzeninde kalır.
// 0.41.0: hesap bloğu başlığa tıklayınca katlanır (settings.agFold), şeritler hesap başına ayrı katlanır ("<hesap>:idle"),
// boş şerit gösterilmez; katlı blokta başlık "N bekliyor · M çalışıyor" özetini taşır.
window.PanelAcctGroups = ({ t, esc, accounts, mapping, accountName, bar, windowMs, folded, toggleFold, need }) => {
  const $ = (id) => document.getElementById(id);
  const active = () => accounts().length > 1;
  const byId = (id) => accounts().find(a => a.id === id);
  const fallback = () => accounts().find(a => a.isDefault)?.id || accounts()[0]?.id;
  // Klasörün eşli hesabı (ProjectAccounts.cs ile aynı kural): en uzun eşleşen üst klasör; kayıt yoksa varsayılan.
  function mapped(path) {
    const p = String(path || "").toLowerCase().replace(/[\\/]+$/, ""), m = mapping();
    let best = "";
    for (const k of Object.keys(m))
      if ((p === k || p.startsWith(k + "\\") || p.startsWith(k + "/")) && byId(m[k]) && k.length > best.length) best = k;
    return best ? m[best] : fallback();
  }
  // Oturum gerçekte çalıştığı hesabın altında durur; hesabı bilinmiyorsa projenin eşlemesine bakılır.
  const acctOf = (s) => byId(s.account) ? s.account : mapped(s.rootPath || s.cwd);
  // Eşlemesinden farklı hesapta çalışan oturum (ör. eşleme değişmeden önce açılmış): kartta küçük işaret.
  function paintMark(card, s) {
    const el = card.querySelector(".acct-mm");
    const want = active() && byId(s.account) ? byId(mapped(s.rootPath || s.cwd)) : null;
    const off = !!want && want.id !== s.account;
    el.hidden = !off;
    el.textContent = off ? t("acctMismatch", accountName(want)) : "";
    el.title = off ? t("acctMismatchHint", accountName(want), accountName(byId(s.account))) : "";
  }

  function lane(name, key, acct) {
    return `<section class="lane" data-lane="${name}"><h2><button type="button" class="lane-fold" data-fold="${esc(acct)}:${name}"><span class="dot ${name}"></span><span data-i18n="${key}"></span><span class="count">0</span><i class="fu-chev" aria-hidden="true"></i></button></h2><div class="cards"></div></section>`;
  }
  function group(box, a) {
    let g = box.querySelector(`.ag[data-acct="${CSS.escape(a.id)}"]`);
    if (!g) {
      g = document.createElement("section");
      g.className = "ag";
      g.dataset.acct = a.id;
      g.innerHTML = `<header class="ag-head"><button type="button" class="ag-fold" aria-expanded="true"><i class="fu-chev" aria-hidden="true"></i><h3></h3><span class="ag-sum"></span></button><div class="ag-rings"></div></header><div class="ag-body"><p class="ag-none muted" data-i18n="acctNone"></p>${lane("idle", "laneIdle", a.id)}${lane("busy", "laneBusy", a.id)}</div>`;
      g.querySelector(".ag-fold").addEventListener("click", () => toggleFold(a.id));
      box.appendChild(g);
    }
    return g;
  }
  // Toplu düğmeler (hepsini sürdür, seç, görünüm) tüm oturumlara aittir: 0.42.0'dan beri hep araç çubuğunda (durum süzgecinin yanında).
  function moveTools() {
    const to = $("agTools");
    for (const id of ["btnResumeAll", "btnBulk", "btnView"]) if ($(id).parentElement !== to) to.appendChild($(id));
  }
  // idle/busy: gruplarda gösterilecekler ("Senden bir şey bekleyenler"e çıkanlar hariç); all: süzgeçten geçen tüm oturumlar (özet sayılar).
  function render(idle, busy, sync, total, all) {
    const on = active() && total > 0, box = $("acctGroups");
    box.hidden = !on;
    moveTools();
    if (!on) return false;
    for (const g of [...box.children]) if (!byId(g.dataset.acct)) g.remove();
    for (const a of accounts()) {
      const g = group(box, a);
      g.querySelector("h3").textContent = accountName(a);
      const u = a.usage || {};
      const html = bar(t("qFive"), u.five_hour, windowMs.five_hour) + bar(t("qWeek"), u.seven_day, windowMs.seven_day);
      const rings = g.querySelector(".ag-rings");
      if (rings.dataset.sig !== html) { rings.dataset.sig = html; rings.innerHTML = html; }
      for (const el of g.querySelectorAll("[data-i18n]")) el.textContent = t(el.dataset.i18n);
      const n = {};
      for (const [name, list] of [["idle", idle], ["busy", busy]]) {
        const l = g.querySelector(`.lane[data-lane="${name}"]`), mine = list.filter(s => acctOf(s) === a.id);
        n[name] = mine.length;
        l.querySelector(".count").textContent = mine.length;
        l.hidden = mine.length === 0;
        sync(l.querySelector(".cards"), mine);
      }
      const mineAll = (all || [...idle, ...busy]).filter(s => acctOf(s) === a.id);
      const c = { perm: 0, ask: 0, idle: 0, busy: 0 };
      for (const s of mineAll) c[need(s) || s.lane]++;
      // Hesabın bütün oturumları üstteki "Senden bir şey bekleyenler" bölümündeyse gövde boş kalmasın, nerede oldukları yazılır.
      const none = g.querySelector(".ag-none");
      none.hidden = n.idle + n.busy > 0;
      none.textContent = t(mineAll.length ? "agAllFocus" : "acctNone");
      const shut = !!folded(a.id), fb = g.querySelector(".ag-fold"), sum = g.querySelector(".ag-sum");
      g.classList.toggle("folded", shut);
      fb.setAttribute("aria-expanded", String(!shut));
      fb.title = t("acctFold");
      sum.innerHTML = !mineAll.length ? esc(t("acctNone"))
        : [c.idle ? esc(t("agIdleN", c.idle)) : "", c.perm ? `<span class="p">${esc(t("agPermN", c.perm))}</span>` : "",
          c.ask ? `<span class="a">${esc(t("agAskN", c.ask))}</span>` : "", c.busy ? `<span class="b">${esc(t("agBusyN", c.busy))}</span>` : ""]
          .filter(Boolean).join(" · ");
      sum.dataset.idle = c.idle ? "1" : "";
    }
    return true;
  }
  // Yeni oturum penceresindeki proje listesi: eşlemeye göre başlıklar.
  function projects(box, list, button) {
    if (!active()) { list.forEach(p => box.appendChild(button(p))); return; }
    const pct = (w) => w && w.used != null ? t("pct", Math.round(Math.max(0, 100 - w.used))) : "—";
    for (const a of accounts()) {
      const mine = list.filter(p => mapped(p.cwd) === a.id);
      if (!mine.length) continue;
      const h = document.createElement("p");
      h.className = "proj-group";
      h.innerHTML = `<b>${esc(accountName(a))}</b> <small>${esc(t("fiveHour"))} ${esc(pct(a.usage?.five_hour))} · ${esc(t("week"))} ${esc(pct(a.usage?.seven_day))}</small>`;
      box.appendChild(h);
      mine.forEach(p => box.appendChild(button(p)));
    }
  }
  return { render, paintMark, projects };
};
