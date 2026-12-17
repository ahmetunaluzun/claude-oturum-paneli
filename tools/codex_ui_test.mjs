// Codex oturumları arayüz testi (ortamı tools/codex_ui_test.sh kurar). Önce Codex yok → hiçbir Codex öğesi; sonra sahte ağaç
// (tools/codex_ortam.py kur): Codex şeridi (çalışan + açık; biten yok), rozet, düğmeler, sayaçlar Claude'u sayar, Klasörü aç
// (klasör yok → uyarı, pencere açılmaz), okuma görünümü (ortam metni/developer yok, yazma kapalı, devam komutu panoya),
// Son oturumlar'da Codex satırları + arama, kota (Go 30 gün, Plus 5 saat + hafta, yenilenmiş), İngilizce, 1280 koyu/açık +
// 390 telefon görüntüleri. Tarayıcı confirm/alert/prompt YOK; pano taklit edilir.
// Kullanım: node codex_ui_test.mjs <debugPort> <url> <çıktıÖneki> <codexKökü>
import { writeFileSync } from "node:fs";
import { execFileSync } from "node:child_process";
const [port, url, out, home] = process.argv.slice(2);
const BITTI = "019a2b3c-0000-7000-8000-0000000b1771";
const targets = await (await fetch(`http://127.0.0.1:${port}/json`)).json();
const page = targets.find(t => t.type === "page");
const ws = new WebSocket(page.webSocketDebuggerUrl);
let id = 0; const wait = new Map();
ws.onmessage = (m) => { const d = JSON.parse(m.data); if (d.id && wait.has(d.id)) { wait.get(d.id)(d); wait.delete(d.id); } };
await new Promise(r => ws.onopen = r);
const send = (method, params = {}) => new Promise(r => { const i = ++id; wait.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const ev = async (expr) => {
  const r = (await send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true })).result;
  if (r?.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
  return r?.result?.value;
};
let pass = 0, fail = 0;
const check = (name, got, want) => {
  const ok = JSON.stringify(got) === JSON.stringify(want);
  ok ? pass++ : fail++;
  console.log(`${ok ? "GEÇTİ " : "KALDI "} ${name}${ok ? "" : ` (beklenen ${JSON.stringify(want)}, gelen ${JSON.stringify(got)})`}`);
};
const until = async (expr, ms = 15000) => { for (let i = 0; i < ms / 250; i++) { if (await ev(expr)) return true; await sleep(250); } return false; };
const ortam = (...a) => execFileSync("py", ["-3.13", "-I", "tools/codex_ortam.py", home, ...a]);

const INJECT = (lang, light) => `(() => {
  localStorage.setItem("panel.settings", JSON.stringify({ lang: "${lang}", light: ${light}, notify: false, sound: false }));
  window.__n = { confirm: 0, alert: 0, prompt: 0 };
  for (const k of ["confirm", "alert", "prompt"]) window[k] = () => { window.__n[k]++; return k === "confirm" ? false : null; };
  window.addEventListener("error", e => (window.__errors ||= []).push(String(e.message)));
  Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: async (x) => { window.__clip = x; } } });
  // Claude kota halkaları da görünsün (üst çubukta Codex göstergesiyle birlikte sığıyor mu): /api/state'e kullanım eklenir.
  const real = window.fetch.bind(window);
  window.fetch = async (u, init = {}) => {
    const r = await real(u, init);
    if (String(u) !== "/api/state") return r;
    const d = await r.json(), h = 3600_000;
    d.usage = { five_hour: { used: 42, resetsAt: new Date(Date.now() + 2 * h).toISOString() },
      seven_day: { used: 18, resetsAt: new Date(Date.now() + 80 * h).toISOString() } };
    // Kalabalık kota satırı (telefonda 02.12'de sağdaki hesap ekrandan taşıyordu): iki Claude hesabı + Gemini + Codex.
    if (window.__crowd) {
      const at = (x) => new Date(Date.now() + x * h).toISOString();
      d.accounts = [{ id: ".claude", label: "Kişisel", isDefault: true, usage: d.usage },
        { id: ".claude-protel", label: "Protel A.Ş.", isDefault: false, usage: { five_hour: { used: 0, resetsAt: at(4) }, seven_day: { used: 3, resetsAt: at(100) } } }];
      d.aiQuotas = [{ id: "gemini", name: "Gemini", account: null, windows: [{ label: "week", used: 3, resetsAt: at(166), windowMs: 604800000 }, { label: "five_hour", used: 4, resetsAt: at(4.8), windowMs: 18000000 }] },
        ...(d.aiQuotas || []).filter(x => x.id !== "gemini")];
      // Boşa giden kota: Gemini haftası 30 saat sonra yenilenir, %90 boş → uyarı; aynı durumdaki Claude hesabı uyarılmaz.
      if (window.__waste) {
        d.aiQuotas[0].windows[0] = { label: "week", used: 10, resetsAt: at(30), windowMs: 604800000 };
        d.accounts[1].usage.seven_day = { used: 3, resetsAt: at(30) };
      }
    }
    return new Response(JSON.stringify(d), { status: r.status, headers: { "Content-Type": "application/json" } });
  };
})();`;

await send("Page.enable");
let injected = null;
async function load(lang, light, w = 1280, h = 860) {
  if (injected) await send("Page.removeScriptToEvaluateOnNewDocument", { identifier: injected });
  injected = (await send("Page.addScriptToEvaluateOnNewDocument", { source: INJECT(lang, light) })).result.identifier;
  await send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: 1, mobile: w < 500 });
  await send("Page.navigate", { url });
  await sleep(500);
  await until(`document.querySelectorAll(".card:not(.codex-card)").length === 1`);
}
const shot = async (name) => {
  await sleep(450); // giriş animasyonları bitsin
  const r = await send("Page.captureScreenshot", { format: "png" });
  writeFileSync(`${out}_${name}.png`, Buffer.from(r.result.data, "base64"));
};
const visible = (sel) => `(() => { const e = document.querySelector(${JSON.stringify(sel)}); if (!e || e.closest("[hidden]")) return false;
  const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0; })()`;
const cards = () => ev(`[...document.querySelectorAll(".codex-card")].map(c => ({ name: c.querySelector(".name").textContent,
  lane: c.dataset.lane, badge: c.querySelector(".codex-badge").textContent, state: c.querySelector(".codex-state").textContent,
  ask: c.querySelector(".codex-ask").hidden ? null : c.querySelector(".codex-ask").textContent,
  last: c.querySelector(".last").hidden ? null : c.querySelector(".last").textContent,
  actions: [...c.querySelectorAll(".card-actions > *")].map(b => b.textContent) }))`);
const msgs = () => ev(`[...document.querySelectorAll("#dMessages .msg")].map(m => m.className.split(" ")[1] + ":" +
  [...m.childNodes].filter(n => !n.classList?.contains("msg-time")).map(n => n.textContent).join("").trim())`);
const drawerActions = () => ev(`[...document.querySelectorAll("#dActions button")].map(b => b.textContent)`);
// Codex kotası üstteki ortak halkalarda (Claude hesapları ve Gemini ile aynı biçim): ad + [yüzde, pencere, düzey].
const CQ = '#usage [data-acct="ai:codex"]';
const quota = () => ev(`(() => { const q = document.querySelector('${CQ}'); if (!q || document.querySelector("#usage").hidden) return null;
  return { name: q.querySelector(".acct-name").textContent, rings: [...q.querySelectorAll(".ring")].map(r =>
    [r.querySelector("b").textContent, r.querySelector("small").textContent, r.className.replace("ring ", "")]) }; })()`);
const setView = (v) => ev(`document.querySelector('#nav button[data-view="${v}"]').click()`);

// ---- 1. Codex yok: hiçbir öğe ----
await load("tr", false);
await sleep(5600); // en az bir Codex yoklaması
const summary0 = await ev(`document.querySelector("#summary").textContent`);
check("Codex yok: şerit gizli", await ev(visible("#codexLane")), false);
check("Codex yok: kota gizli", await ev(`!!document.querySelector('${CQ}')`), false);
check("Codex yok: sayfada 'Codex' yazısı yok", await ev(`document.body.innerText.includes("Codex")`), false);
await setView("recent"); await sleep(600);
check("Codex yok: Son oturumlar'da Codex yok", await ev(`document.querySelectorAll(".codex-recent").length`), 0);
await setView("sessions");

// ---- 2. Sahte ağaç: çalışan + açık + biten ----
ortam("kur");
check("Codex kartları geldi", await until(`document.querySelectorAll(".codex-card").length === 2`), true);
check("kartlar: çalışan önce, açık sonra; biten yok", await cards(), [
  { name: "Codex Calisan (yok)", lane: "busy", badge: "Codex", state: "çalışıyor", ask: "Ödeme ekranındaki çift tıklama hatasını düzelt",
    last: null, actions: ["Konuşma", "Klasörü aç", "Oturum açık · devam komutu kapanınca"] },
  { name: "Codex Acik", lane: "idle", badge: "Codex", state: "açık", ask: "README'yi güncelle",
    last: "README güncellendi; kurulum adımlarına Windows notu eklendi.", actions: ["Konuşma", "Klasörü aç", "Oturum açık · devam komutu kapanınca"] }]);
check("Codex şeridi sayısı", await ev(`document.querySelector("#countCodex").textContent`), "2");
check("üst özet ve sekme sayısı yalnız Claude", await ev(`[document.querySelector("#summary").textContent, document.querySelector("#navCount").textContent]`), [summary0, "1"]);
check("model rozeti", await ev(`document.querySelector(".codex-card .model .long")?.textContent`), "gpt-6-luna");
check("kota: Go 30 gün", await quota(), { name: "Codex Go", rings: [["%97", "Ay", "ok"]] });
check("kart son yazma zamanı", await ev(`/^son yazma \\d+ (sn|dk) önce$/.test(document.querySelector(".codex-card .codex-age").textContent)`), true);
await shot("1280_koyu");

// Klasörü aç: çalışan oturumun klasörü yok → uyarı, pencere açılmaz
await ev(`[...document.querySelectorAll(".codex-card")][0].querySelector(".card-actions button:nth-child(2)").click()`);
check("klasör yok uyarısı", await until(`[...document.querySelectorAll(".toast")].some(x => x.textContent === "Klasör bu bilgisayarda bulunamadı")`, 4000), true);

// Okuma görünümü: çalışan oturum
await ev(`document.querySelector(".codex-card").click()`);
await until(`document.querySelectorAll("#dMessages .msg").length > 0`);
check("çalışan: mesajlar (ortam metni yok)", await msgs(), ["user:Ödeme ekranındaki çift tıklama hatasını düzelt", "assistant:Düğmeyi işlem sürerken kilitliyorum."]);
check("çalışan: devam komutu yok", await drawerActions(), ["Klasörü aç"]);
check("çalışan: yazma kapalı + not", await ev(`[document.querySelector("#dInput").disabled, document.querySelector("#dSend").disabled, document.querySelector("#dNote").textContent]`),
  [true, true, "Codex oturumu terminalde açık; burada yalnız okunur."]);
check("çekmece Codex rozeti + başlık", await ev(`[document.querySelector("#dModel .codex-badge")?.textContent, document.querySelector("#dTitle").textContent]`),
  ["Codex", "Ödeme ekranındaki çift tıklama hatasını düzelt"]);
await ev(`document.querySelector("#dClose").click()`); await sleep(300);

// ---- 3. Son oturumlar ----
await setView("recent");
await until(`document.querySelectorAll(".codex-recent").length === 3`);
check("Son oturumlar: 3 Codex satırı, en yeni önce", await ev(`[...document.querySelectorAll(".codex-recent")].map(r =>
  [r.querySelector("b").textContent, r.querySelector(".codex-badge").textContent, r.querySelector("em")?.textContent ?? null])`), [
  ["Ödeme ekranındaki çift tıklama hatasını düzelt", "Codex", "çalışıyor"], ["README'yi güncelle", "Codex", "açık"],
  ["Testleri çalıştır ve sonucu özetle", "Codex", null]]);
check("Codex satırında seçim kutusu yok", await ev(`[...document.querySelectorAll(".codex-recent")].every(r => !r.querySelector("input") && getComputedStyle(r.querySelector(".codex-nopick")).visibility === "hidden")`), true);
await ev(`(() => { const s = document.querySelector("#search"); s.value = "readme"; s.dispatchEvent(new Event("input")); })()`);
check("arama Codex satırını süzer", await ev(`[...document.querySelectorAll(".codex-recent b")].map(b => b.textContent)`), ["README'yi güncelle"]);
await ev(`(() => { const s = document.querySelector("#search"); s.value = ""; s.dispatchEvent(new Event("input")); })()`);
await ev(`[...document.querySelectorAll(".codex-recent .recent-row")][2].click()`);
await until(`document.querySelectorAll("#dMessages .msg").length === 4`);
check("biten: kullanıcı/asistan mesajları (developer, ortam, araç yok)", await msgs(), [
  "user:Testleri çalıştır ve sonucu özetle", "assistant:Tüm testler geçti (42/42).", "user:Teşekkürler, İyi çalışmalar", "assistant:Rica ederim."]);
check("biten: Klasörü aç + Devam komutunu kopyala", await drawerActions(), ["Klasörü aç", "Devam komutunu kopyala"]);
await ev(`[...document.querySelectorAll("#dActions button")].find(b => b.textContent === "Devam komutunu kopyala").click()`);
await sleep(300);
check("panoya codex resume <id>", await ev(`window.__clip`), `codex resume ${BITTI}`);
check("biten: not", await ev(`document.querySelector("#dNote").textContent`), "Codex oturumu; burada yalnız okunur. Sürdürmek için devam komutunu terminalde çalıştırın.");
await shot("okuma");
await ev(`document.querySelector("#dClose").click()`); await sleep(300);
await setView("sessions");

// ---- 4. Açık tema + kota: Plus 5 saat + hafta ----
await load("tr", true);
await until(`document.querySelectorAll(".codex-card").length === 2`);
ortam("kota", "plus");
check("kota: Plus hafta + 5 saat (uzun pencere önde)", await until(`document.querySelector('${CQ} .ring b')?.textContent === "%25"`), true);
check("kota ayrıntısı (Plus)", await quota(), { name: "Codex Plus", rings: [["%25", "Hafta", "warn"], ["%60", "5 saat", "ok"]] });
await shot("1280_acik");

// ---- 5. Telefon 390 ----
await load("tr", false, 390, 844);
await until(`document.querySelectorAll(".codex-card").length === 2`);
await until(`!!document.querySelector('${CQ} .ring')`);
check("390: kota varsayılan kapalı, özet tek satır görünür, halkalar gizli", await ev(`(() => { const s = document.querySelector("#usage .usage-sum"), r = s.getBoundingClientRect();
  return [s.getAttribute("aria-expanded"), r.height <= 48, document.elementFromPoint(r.left + 20, r.top + r.height / 2)?.closest(".usage-sum") === s,
    document.querySelector('${CQ}').getBoundingClientRect().height, [...s.querySelectorAll(".us-list > span")].map(x => x.textContent)]; })()`),
  ["false", true, true, 0, ["Claude %58", "Codex Plus %25"]]);
await ev(`document.querySelector("#usage .usage-sum").click()`);
check("390: dokununca açılır, durum kalıcı", await ev(`[document.querySelector("#usage .usage-sum").getAttribute("aria-expanded"), JSON.parse(localStorage.getItem("panel.settings")).usageOpen]`), ["true", true]);
check("390: yatay taşma yok", await ev(`document.documentElement.scrollWidth <= 390`), true);
check("390: kota ekranda ve görünür", await ev(`(() => { const r = document.querySelector('${CQ} .ring').getBoundingClientRect();
  const e = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2); return r.left >= 0 && r.right <= 390 && !!e?.closest('${CQ}'); })()`), true);
check("390: aynı halkalar", await quota(), { name: "Codex Plus", rings: [["%25", "Hafta", "warn"], ["%60", "5 saat", "ok"]] });
check("390: kartlar ekran içinde", await ev(`[...document.querySelectorAll(".codex-card")].every(c => { const r = c.getBoundingClientRect(); return r.left >= 0 && r.right <= 390; })`), true);
await ev(`document.querySelector("#codexLane").scrollIntoView()`);
await shot("390");
await setView("recent");
await until(`document.querySelectorAll(".codex-recent").length === 3`);
check("390 Son oturumlar: taşma yok", await ev(`document.documentElement.scrollWidth <= 390 && [...document.querySelectorAll(".codex-recent")].every(r => r.getBoundingClientRect().right <= 390)`), true);
await shot("390_son");
await setView("sessions");
await ev(`window.__crowd = true`);
await until(`document.querySelectorAll("#usage .acct").length === 4`, 8000);
check("390 kalabalık kota: 4 grup, hepsi ekran içinde, yatay taşma yok", await ev(`[document.documentElement.scrollWidth <= 390,
  [...document.querySelectorAll("#usage .acct, #usage .ring")].every(e => { const r = e.getBoundingClientRect(); return r.left >= 0 && r.right <= 390; })]`), [true, true]);
check("390 kalabalık kota: Gemini iki halka, 5 saat etiketi", await ev(`[...document.querySelectorAll('#usage [data-acct="ai:gemini"] .ring small:first-of-type')].map(x => x.textContent)`), ["Hafta", "5 saat"]);
await ev(`document.querySelector("#usage").scrollIntoView()`);
await shot("390_kalabalik_kota");
await ev(`document.querySelector("#usage .usage-sum").click()`);
check("390 kalabalık kota kapalı: özet tek satır", await ev(`[...document.querySelectorAll("#usage .us-list > span")].map(x => x.textContent).join(" · ") + " / " + (document.querySelector("#usage .usage-sum").getBoundingClientRect().height <= 48)`), "Kişisel %58 · Protel A.Ş. %97 · Gemini %96 · Codex Plus %25 / true");
await shot("390_kota_kapali");
// ---- Boşa giden kota uyarısı (Codex/Gemini): sınır değerler saf fonksiyonda, sonra halka ve özet ----
const W = 604800000, D = 86400000, NOW = Date.UTC(2026, 11, 7);
const wq = (used, leftMs, len) => ev(`window.__quotaWaste({ used: ${used}, resetsAt: new Date(${NOW + leftMs}).toISOString() }, ${len}, ${NOW})`);
check("boşa kota: hafta, 42 sa kala %50 boş → uyarı", await wq(50, W / 4, W), true);
check("boşa kota: hafta, 42 sa + 1 dk kala → uyarı yok", await wq(10, W / 4 + 60000, W), false);
check("boşa kota: hafta, %51 kullanılmış → uyarı yok", await wq(51, 3600000, W), false);
check("boşa kota: yenilenme geçmiş → uyarı yok", await wq(0, -1000, W), false);
check("boşa kota: gün penceresi 6 sa kala %80 boş → uyarı", await wq(20, D / 4, D), true);
check("boşa kota: 5 saatlik pencere sayılmaz", await wq(0, 60000, 18000000), false);
check("boşa kota: yenilenme anı yok / kullanım yok → uyarı yok", await ev(`[window.__quotaWaste({ used: 0, resetsAt: null }, ${W}, ${NOW}), window.__quotaWaste({ used: null, resetsAt: new Date(${NOW + 1000}).toISOString() }, ${W}, ${NOW})]`), [false, false]);
await ev(`window.__waste = true`);
await until(`!!document.querySelector('#usage [data-acct="ai:gemini"] .ring.waste')`, 8000);
check("boşa kota: yalnız Gemini haftası işaretli (Claude hesabı aynı durumda işaretsiz)", await ev(`[...document.querySelectorAll("#usage .ring.waste")].map(r => r.closest(".acct").dataset.acct + ":" + r.querySelector("small").textContent)`), ["ai:gemini:Hafta"]);
check("boşa kota: halkada kısa uyarı ve açıklama", await ev(`(() => { const r = document.querySelector("#usage .ring.waste"); return [r.querySelector("small.waste").textContent, r.title.includes("işi bu araca")]; })()`), ["Boşa gidiyor", true]);
check("boşa kota: telefon özetinde Gemini yanında", await ev(`[...document.querySelectorAll("#usage .us-list .us-waste")].map(e => e.parentElement.textContent)`), ["Gemini %90 Boşa gidiyor"]);
await ev(`document.querySelector("#usage").scrollIntoView()`);
await shot("390_bosa_kota");
await ev(`window.__waste = false`);
await ev(`window.__crowd = false`);

// ---- 5b. Telefon: tek satır bekleyen kart + açılır-kapanır şeritler (0.29.0) ----
const KC = `document.querySelector('.card[data-lane="idle"]:not(.codex-card)')`;
await until(`!!${KC}`, 8000);
await ev(`${KC}.scrollIntoView({ block: "center" })`);
check("390 bekleyen kart: tek satır (≤ 72 px), proje adı + süre + ana düğme görünür, konuşma düğmesi/yol/son mesaj gizli", await ev(`(() => { const c = ${KC}, r = c.getBoundingClientRect();
  const shown = (s) => { const e = c.querySelector(s); return !!e && !e.hidden && e.getBoundingClientRect().height > 0; };
  return [r.height <= 72, shown(".card-proj"), shown(".state-time"), shown(".card-actions .btn.primary, .card-actions .btn"), shown(".card-fold"), shown(".conv-btn"), shown(".last"), shown(".ctx")]; })()`),
  [true, true, true, true, true, false, false, false]);
await shot("390_kart_tek_satir");
await ev(`${KC}.querySelector(".card-fold").click()`);
check("390 bekleyen kart: ⌄ ayrıntıyı açar, konuşma çekmecesi açılmaz", await ev(`[${KC}.classList.contains("open"), ${KC}.querySelector(".card-fold").getAttribute("aria-expanded"),
  !!${KC}.querySelector(".conv-btn").getBoundingClientRect().height, document.body.classList.contains("drawer-open")]`), [true, "true", true, false]);
await shot("390_kart_acik");
await ev(`${KC}.querySelector(".card-fold").click()`);
// 0.40.0'dan beri iki hesapta şeritler hesap bloğunda, katlama anahtarı "<hesap>:idle": görünen her bekleyen şerit kapatılır
await ev(`[...document.querySelectorAll('.lane[data-lane="idle"]')].filter(l => l.offsetParent).forEach(l => l.querySelector(".lane-fold").click())`);
await ev(`document.querySelector('.lane-fold[data-fold="codex"]').click()`);
check("390 şerit kapandı: kartlar gizli, sayaç görünür, tercih kalıcı", await ev(`(() => { // iki hesapta şeritler hesap bloklarının içinde: görünen her "Sizi bekliyor" şeridi ölçülür
  const lanes = [...document.querySelectorAll('.lane[data-lane="idle"]')].filter(l => l.offsetParent);
  return [lanes.reduce((n, l) => n + l.querySelector(".cards").getBoundingClientRect().height, 0), document.querySelector("#cardsCodex").getBoundingClientRect().height,
  lanes.length > 0 && lanes.every(l => l.querySelector(".count").getBoundingClientRect().height > 0), lanes.every(l => l.querySelector(".lane-fold").getAttribute("aria-expanded") === "false"),
  lanes.every(l => JSON.parse(localStorage.getItem("panel.settings")).laneFold[l.querySelector(".lane-fold").dataset.fold] === true) && JSON.parse(localStorage.getItem("panel.settings")).laneFold.codex]; })()`), [0, 0, true, true, true]);
await ev(`window.scrollTo(0, 0); document.body.scrollTop = 0`);
await shot("390_serit_kapali");
await ev(`[...document.querySelectorAll('.lane[data-lane="idle"]')].filter(l => l.offsetParent).forEach(l => l.querySelector(".lane-fold").click()); document.querySelector('.lane-fold[data-fold="codex"]').click()`);
// ---- 5c. Yeni oturum penceresi: 📎 Dosya ekle + 🎤 Sesle yaz (0.29.0) ----
await ev(`document.getElementById("btnNew").click()`);
await until(`document.getElementById("dlgNew").open`, 5000);
await ev(`document.getElementById("fPrompt").value = "Şuna bak: "`);
check("390 yeni oturum: 📎 ve 🎤 görünür, ekran içinde, dokunma hedefi ≥ 40 px", await ev(`["fAttach", "fMic"].map(i => { const r = document.getElementById(i).getBoundingClientRect();
  return r.height >= 40 && r.left >= 0 && r.right <= 390 && document.getElementById(i).textContent.trim(); })`), ["📎 Dosya ekle", "🎤 Sesle yaz"]);
await ev(`(() => { const dt = new DataTransfer(); dt.items.add(new File(["merhaba"], "not dosyası.txt", { type: "text/plain" }));
  const f = document.getElementById("fFile"); f.files = dt.files; f.dispatchEvent(new Event("change")); })()`);
check("390 yeni oturum: seçilen dosyanın yolu görev kutusuna eklendi (tırnaklı, konuşma kutusu boş)", await until(`/^Şuna bak: ".*not dosyası\\.txt" $/.test(document.getElementById("fPrompt").value) && !document.getElementById("dInput").value`, 6000), true);
// Dikte: model hazır sayılır, ses sahte (osilatör), panelin yazıya çevirmesi taklit edilir; yazı fPrompt'a düşmeli.
await ev(`(() => { const rf = window.fetch, J = (o) => new Response(JSON.stringify(o), { headers: { "Content-Type": "application/json" } });
  window.fetch = async (u, o = {}) => { const s = String(u);
    if (s === "/api/dictation" && (o.method || "GET") === "GET") return J({ ready: true });
    if (s.startsWith("/api/dictation/warm")) return J({});
    if (s.startsWith("/api/dictation?")) return J({ text: "testi koş" });
    return rf(u, o); };
  navigator.mediaDevices.getUserMedia = async () => { const c = new AudioContext(), o = c.createOscillator(), d = c.createMediaStreamDestination(); o.connect(d); o.start(); return d.stream; };
})()`);
const gesture = (expr) => send("Runtime.evaluate", { expression: expr, userGesture: true, awaitPromise: true });
await gesture(`document.getElementById("fMic").click()`);
check("390 yeni oturum: 🎤 kayıtta (⏹, kırmızı)", await until(`document.getElementById("fMic").classList.contains("rec") && document.querySelector("#fMic .ic").textContent === "⏹"`, 5000), true);
await sleep(1500);
await gesture(`document.getElementById("fMic").click()`);
check("390 yeni oturum: söylenen görev kutusuna yazıldı, düğme 🎤'a döndü, konuşma 🎤'ı etkilenmedi", await until(`document.getElementById("fPrompt").value.endsWith(" testi koş") && document.querySelector("#fMic .ic").textContent === "🎤" && document.getElementById("dMic").textContent === "🎤"`, 6000), true);
await shot("390_yeni_oturum_ek");
await ev(`document.getElementById("btnCancel").click()`);
check("390 şerit yeniden açıldı",await ev(`[...document.querySelectorAll('.lane[data-lane="idle"]')].filter(l => l.offsetParent).every(l => l.querySelector(".cards").getBoundingClientRect().height > 0) && document.querySelector("#cardsCodex").getBoundingClientRect().height > 0`), true);

// ---- 6. Kota yenilenmiş: bayat yüzde gösterilmez ----
ortam("kota", "reset");
check("kota yenilendi: bayat yüzde yerine dolu", await until(`document.querySelector('${CQ} .ring b')?.textContent === "%100"`), true);
check("yenilenmiş kota ayrıntısı", await quota(), { name: "Codex Go", rings: [["%100", "Ay", "ok"]] });
await setView("sessions");
await shot("390_kota_yenilendi");

// ---- 7. İngilizce ----
ortam("kota", "go");
await load("en", false);
await until(`document.querySelectorAll(".codex-card").length === 2`);
await until(`document.querySelector('${CQ} .ring b')?.textContent === "97%"`);
check("EN: şerit başlığı", await ev(`[document.querySelector("#codexLane h2 [data-i18n]").textContent, document.querySelector("#codexLane .hint").textContent]`),
  ["Codex", "Codex CLI sessions · watch only, the panel doesn't send messages"]);
check("EN: kart", await ev(`[...document.querySelector(".codex-card").querySelectorAll(".codex-state, .card-actions > *")].map(e => e.textContent)`),
  ["working", "Conversation", "Open folder", "Session open · resume command once it's closed"]);
check("EN: son yazma", await ev(`/^last write \\d+ (s|min) ago$/.test(document.querySelector(".codex-card .codex-age").textContent)`), true);
await ev(`document.querySelector('.lane-fold[data-fold="codex"]').click()`);
// 0.41.0'dan beri şerit masaüstünde de katlanır: başlığa tık Codex şeridini kapatır, ok görünür; ikinci tık geri açar
check("1280: şerit başlığı masaüstünde de katlar, ok görünür", await ev(`[document.querySelector("#cardsCodex").getBoundingClientRect().height > 0,
  document.querySelector('.lane-fold[data-fold="codex"] .fu-chev').getBoundingClientRect().height > 0]`), [false, true]);
await ev(`document.querySelector('.lane-fold[data-fold="codex"]').click()`);
check("EN: kota", await quota(), { name: "Codex Go", rings: [["97%", "Month", "ok"]] });
await setView("recent");
await until(`document.querySelectorAll(".codex-recent").length === 3`);
await ev(`[...document.querySelectorAll(".codex-recent .recent-row")][2].click()`);
await until(`document.querySelectorAll("#dMessages .msg").length === 4`);
check("EN: okuma eylemleri + not", await ev(`[...[...document.querySelectorAll("#dActions button")].map(b => b.textContent), document.querySelector("#dNote").textContent]`),
  ["Open folder", "Copy resume command", "Codex session; read-only here. To continue, run the resume command in a terminal."]);
await ev(`document.querySelector("#dClose").click()`);

check("tarayıcı penceresi açılmadı (confirm/alert/prompt)", await ev(`window.__n`), { confirm: 0, alert: 0, prompt: 0 });
check("sayfa hatası yok", await ev(`window.__errors || []`), []);
console.log(`Codex arayüz: ${pass} geçti, ${fail} kaldı`);
ws.close();
process.exit(fail ? 1 : 0);
