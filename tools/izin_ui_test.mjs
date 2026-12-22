// İzin kartı arayüzü: bekleyen izin kartı (kartta ve çekmecede), düğmeler (İzin ver / Bu oturumda hep izin ver / Reddet), cevap sonrası kartın
// kalkması, MCP rozetleri (connected / needs-auth / failed), Yetkilendir düğmesi, bağlayıcı anahtarı, telefon görünümü (Yetkilendirme sayfasını aç
// gizli), TR/EN, 1280/390 ölçüm. Tarayıcı confirm/alert/prompt YOK. Girdi özetindeki gizli değer ekrana yazılmaz.
// Kullanım: node izin_ui_test.mjs <debugPort> <url> <çıktıÖneki> <oturum anahtarı>
import { writeFileSync } from "node:fs";
const [port, url, out, key0] = process.argv.slice(2);
let key = key0;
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
const J = JSON.stringify;
const base = url.replace(/\/$/, "");
const hosted = async () => (await (await fetch(base + "/api/state")).json()).hosted.find(h => h.key === key);
const apiPost = (path, body) => ev(`fetch(${J(path)}, { method: "POST", headers: { "X-Panel-Token": document.querySelector('meta[name="panel-token"]').content,
  "Content-Type": "application/json" }, body: ${J(body ? JSON.stringify(body) : null)} }).then(async r => ({ status: r.status, data: await r.json().catch(() => null) }))`);

const INJECT = (lang, remote) => `(() => {
  localStorage.setItem("panel.settings", JSON.stringify({ lang: "${lang}", light: false, notify: false, sound: false }));
  window.__n = { confirm: 0, alert: 0, prompt: 0 };
  for (const k of ["confirm", "alert", "prompt"]) window[k] = () => { window.__n[k]++; return k === "confirm" ? false : null; };
  window.addEventListener("error", e => (window.__errors ||= []).push(String(e.message)));
  window.addEventListener("unhandledrejection", e => (window.__errors ||= []).push(String(e.reason)));
  if (${remote}) new MutationObserver(() => document.querySelector('meta[name="panel-remote"]')?.setAttribute("content", "1")).observe(document, { childList: true, subtree: true });
})();`;
await send("Page.enable");
await send("Emulation.setFocusEmulationEnabled", { enabled: true });
let injected = null;
const native = { confirm: 0, alert: 0, prompt: 0 }, errors = [];
async function tally() {
  try { const n = await ev(`window.__n`); for (const k in native) native[k] += n[k]; errors.push(...await ev(`window.__errors || []`)); } catch { /* sayfa yenilenirken */ }
}
async function open(width, { lang = "tr", remote = false } = {}) {
  if (injected) { await tally(); await send("Page.removeScriptToEvaluateOnNewDocument", { identifier: injected }); }
  injected = (await send("Page.addScriptToEvaluateOnNewDocument", { source: INJECT(lang, remote) })).result.identifier;
  await send("Emulation.setDeviceMetricsOverride", { width, height: width < 500 ? 844 : 900, deviceScaleFactor: 1, mobile: width < 500 });
  await send("Page.navigate", { url: url + "?view=sessions" });
  await until(`!!document.querySelector(".card")`, 20000);
  await sleep(600);
}
const shot = async (name) => {
  await sleep(450);
  const s = await Promise.race([send("Page.captureScreenshot", { format: "png" }), sleep(8000)]);
  if (s?.result?.data) writeFileSync(`${out}_${name}.png`, Buffer.from(s.result.data, "base64"));
};
const send1 = (text) => apiPost(`/api/hosted/${key}/send`, { text });
const cardOf = `document.querySelector(".card")`;
const cardPerm = () => ev(`(() => { const c = ${cardOf}; const b = c?.querySelector(".perm-box"); return b ? { hidden: b.hidden, cards: b.querySelectorAll(".perm-card").length,
  buttons: [...b.querySelectorAll("button")].map(x => x.textContent), text: b.textContent } : null; })()`);
const drawerBox = () => ev(`(() => { const b = document.getElementById("dPerms"); return { hidden: b.hidden, cards: b.querySelectorAll(".perm-card").length,
  chips: [...b.querySelectorAll(".mcp-chip")].map(c => ({ status: c.dataset.status, text: c.firstChild.nextSibling?.textContent || c.textContent, buttons: [...c.querySelectorAll("button")].map(x => x.textContent) })),
  conn: b.querySelector(".conn-state")?.textContent || null, connBtn: b.querySelector(".conn-row button")?.textContent || null }; })()`);
const clickIn = (sel, label) => ev(`(() => { const b = [...document.querySelectorAll(${J(sel)})].find(x => x.textContent === ${J(label)}); if (!b) return false; b.click(); return true; })()`);

await open(1280);
check("kartta izin kutusu başta boş/gizli", (await cardPerm())?.hidden, true);

// ===== İzin kartı =====
await send1("IZIN-ISTE bir");
check("izin isteği kartta görünür", await until(`${cardOf}?.querySelector(".perm-box .perm-card")`), true);
let cp = await cardPerm();
check("kartta üç düğme (İzin ver / hep izin ver / Reddet)", cp.buttons, ["İzin ver", "Bu oturumda hep izin ver", "Reddet"]);
check("gizli girdi değeri ekrana yazılmadı", /PAROLA-LOGLANMAMALI/.test(cp.text), false);
await shot("karttaki_izin");
check("izin ver cevabı kabul edildi", await clickIn(".card .perm-box button", "İzin ver"), true);
check("cevaptan sonra kart kalkar", await until(`!${cardOf}?.querySelector(".perm-box .perm-card")`), true);
check("sunucuda bekleyen izin kalmadı", (await until(`true`), ((await hosted()).perms || []).length), 0);

await send1("IZIN-ISTE iki");
await until(`${cardOf}?.querySelector(".perm-box .perm-card")`);
check("Reddet düğmesi çalışır", await clickIn(".card .perm-box button", "Reddet"), true);
check("reddedince kart kalkar", await until(`!${cardOf}?.querySelector(".perm-box .perm-card")`), true);

await send1("IZIN-ISTE uc");
await until(`${cardOf}?.querySelector(".perm-box .perm-card")`);
check("Bu oturumda hep izin ver düğmesi çalışır", await clickIn(".card .perm-box button", "Bu oturumda hep izin ver"), true);
check("hep izinden sonra kart kalkar", await until(`!${cardOf}?.querySelector(".perm-box .perm-card")`), true);

// ===== Çekmece: MCP rozetleri + bağlayıcı =====
await ev(`${cardOf}.click()`); await sleep(900);
check("çekmecede MCP rozetleri (panel bağlı, cloudflare yetki gerekli, bozuk bağlanamadı, claude.ai'ler tek çip)", (await drawerBox()).chips.map(c => c.status).sort(), ["connected", "failed", "needs-auth", "needs-auth"]);
const db = await drawerBox();
check("needs-auth rozet düğmeleri (yerel: Yetkilendir, claude.ai: tek düğme)", db.chips.filter(c => c.status === "needs-auth").map(c => c.buttons.join()).sort(), ["Yetkilendir", "claude.ai'de bağla"]);
check("claude.ai bağlayıcıları tek çipte sayılır", await ev(`[...document.querySelectorAll("#dPerms .mcp-chip")].some(c => c.textContent.startsWith("2 claude.ai bağlayıcısı bağlı değil"))`), true);
check("bağlı sunucular tek çipte sayılır", await ev(`[...document.querySelectorAll("#dPerms .mcp-chip")].some(c => c.dataset.status === "connected" && c.textContent.startsWith("1 sunucu bağlı"))`), true);
check("bağlı sunucu adı başta gizli", await ev(`[...document.querySelectorAll("#dPerms .mcp-chip")].some(c => c.textContent.includes("panel: bağlı"))`), false);
await clickIn("#dPerms .mcp-chip button", "Göster");
check("Göster ile bağlı sunucu adı görünür", await ev(`[...document.querySelectorAll("#dPerms .mcp-chip")].some(c => c.textContent.includes("panel: bağlı"))`), true);
await clickIn("#dPerms .mcp-chip button", "Gizle");
check("Gizle ile yeniden katlanır", await ev(`[...document.querySelectorAll("#dPerms .mcp-chip")].some(c => c.textContent.includes("panel: bağlı"))`), false);
check("bağlayıcılar başlangıçta kapalı", db.conn, "claude.ai bağlayıcıları kapalı");
await shot("cekmece_mcp");

// ===== İzin kartı çekmecede de =====
await send1("IZIN-ISTE dort");
check("çekmecede de izin kartı görünür", await until(`document.querySelectorAll("#dPerms .perm-card").length === 1`), true);
check("çekmecedeki kartın düğmeleri tıklanır (Reddet)", await clickIn("#dPerms .perm-card button", "Reddet"), true);
check("çekmecedeki kart kalkar", await until(`document.querySelectorAll("#dPerms .perm-card").length === 0`), true);

// ===== Bağlayıcı anahtarı =====
check("bağlayıcıları aç düğmesi basıldı", await clickIn("#dPerms .conn-row button", "Bağlayıcıları aç"), true);
check("anahtar sonrası durum açık", await until(`document.querySelector("#dPerms .conn-state")?.textContent === "claude.ai bağlayıcıları açık"`, 20000), true);
key = (await (await fetch(base + "/api/state")).json()).hosted[0].key; // bağlayıcı değişince oturum yeni anahtarla yeniden başlar

// ===== Yazışma alanında /model (panel yakalar, mesaj olarak gitmez) =====
const typeIn = (v) => ev(`(() => { const e = document.getElementById("dInput"); e.focus(); e.value = ${J(v)}; e.selectionStart = e.selectionEnd = e.value.length; e.dispatchEvent(new Event("input", { bubbles: true })); })()`);
const submit = () => ev(`document.getElementById("dComposer").requestSubmit()`);
await typeIn("/mod");
check("\"/mod\" yazınca komut listesinde /model çıkar", await until(`[...document.querySelectorAll("#slashPop .sl-item b")].some(b => b.textContent === "/model")`), true);
await typeIn("/model"); await ev(`document.getElementById("slashPop").hidden = true`);
await submit();
check("/model model seçim penceresini açar", await until(`document.getElementById("dlgAsk").open`), true);
check("pencerede altı model + Varsayılan düğmesi", await ev(`[...document.querySelectorAll("#askButtons button")].map(b => b.textContent)`), ["Vazgeç", "Fable 5.2", "Opus 5.6", "Opus 5.5", "Sonnet 5.6", "Sonnet 5.5", "Haiku 5.5", "Varsayılan"]);
await shot("model_secimi");
await clickIn("#askButtons button", "Sonnet 5.6");
check("seçilen model oturuma uygulandı", await until(`true`) && (await sleep(800), (await hosted()).model), "sonnet");
check("/model yazısı mesaj olarak gitmedi (yankı yok)", await ev(`document.querySelectorAll("#dMessages .pending").length`), 0);
check("yazı alanı temizlendi", await ev(`document.getElementById("dInput").value`), "");
await typeIn("/model haiku"); await ev(`document.getElementById("slashPop").hidden = true`);
await submit();
check("/model haiku pencere açmadan uygular", (await sleep(800), (await hosted()).model), "haiku");
await typeIn("/model gpt"); await ev(`document.getElementById("slashPop").hidden = true`);
await submit(); await sleep(600);
check("bilinmeyen model değişikliği yapmaz", (await hosted()).model, "haiku");
check("bilinmeyen modelde yazı korunur", await ev(`document.getElementById("dInput").value`), "/model gpt");
await typeIn("/model claude-sonnet-5-5"); await ev(`document.getElementById("slashPop").hidden = true`);
await submit();
check("/model önceki sürümü tam kimlikle uygular", (await sleep(800), (await hosted()).model), "claude-sonnet-5-5");
await typeIn("/model haiku"); await ev(`document.getElementById("slashPop").hidden = true`);
await submit(); await sleep(800);
await typeIn(""); await ev(`document.getElementById("dInput").dispatchEvent(new Event("input", { bubbles: true }))`);
check("Yeni oturum formunda model listesi", await ev(`[...document.getElementById("fModel").options].map(o => o.textContent + "=" + o.value)`),
  ["Varsayılan=", "Fable 5.2=fable", "Opus 5.6=opus", "Opus 5.5=claude-opus-5-5", "Sonnet 5.6=sonnet", "Sonnet 5.5=claude-sonnet-5-5", "Haiku 5.5=haiku"]);
check("Planla formunda aynı liste", await ev(`[...document.getElementById("plModel").options].map(o => o.value)`),
  ["", "fable", "opus", "claude-opus-5-5", "sonnet", "claude-sonnet-5-5", "haiku"]);

// ===== Araç satırı: + menüsü, model (çaba alt menüsü), izin modu =====
const itemsOf = () => ev(`[...document.querySelectorAll("#ctMenu .ct-item")].map(b => b.firstChild.firstChild.textContent)`);
const pickItem = (label) => ev(`(() => { const b = [...document.querySelectorAll("#ctMenu .ct-item")].find(x => x.firstChild.firstChild.textContent === ${J(label)}); if (!b) return false; b.click(); return true; })()`);
const chipText = (id) => ev(`document.getElementById(${J(id)}).textContent`);
check("model seçici görünür ve oturumun modelini gösterir", await chipText("dModelChip"), "Haiku 5.5");
check("izin modu seçicisi başta 'Sor'", await chipText("dModeChip"), "Sor");
await ev(`document.getElementById("dModelChip").click()`);
check("model menüsü: altı model + Çaba", await itemsOf(), ["Fable 5.2", "Opus 5.6", "Opus 5.5", "Sonnet 5.6", "Sonnet 5.5", "Haiku 5.5", "Çaba"]);
check("model menüsünde seçili model tikli", await ev(`[...document.querySelectorAll("#ctMenu .ct-item")].filter(b => b.querySelector(".tick")).map(b => b.firstChild.firstChild.textContent)`), ["Haiku 5.5"]);
check("model satırlarında açıklama var", await ev(`document.querySelector("#ctMenu .ct-item .d").textContent`), "En zor işler için");
await shot("model_menusu");
check("Opus 5.6 seçilir", await pickItem("Opus 5.6"), true);
check("seçilen model oturuma uygulandı (menüden)", (await sleep(800), (await hosted()).model), "opus");
check("menü kapandı", await ev(`document.getElementById("ctMenu").hidden`), true);
check("seçici yeni modeli gösterir", await chipText("dModelChip"), "Opus 5.6");
await ev(`document.getElementById("dModelChip").click()`);
await pickItem("Çaba");
check("çaba alt menüsü beş seviye", await itemsOf(), ["Düşük", "Orta", "Yüksek", "Çok yüksek", "Maksimum"]);
await shot("caba_menusu");
await pickItem("Yüksek");
check("çaba oturuma uygulandı", (await sleep(800), (await hosted()).effort), "high");
check("seçicide çaba görünür", await chipText("dModelChip"), "Opus 5.6Yüksek");
await ev(`document.getElementById("dModeChip").click()`);
check("izin modu menüsü dört mod", await itemsOf(), ["Sor", "Düzenlemeleri kabul et", "Plan", "Otomatik"]);
await shot("mod_menusu");
await pickItem("Plan");
check("izin modu oturuma uygulandı", (await sleep(800), (await hosted()).mode), "plan");
check("izin modu seçicisi güncellendi", await chipText("dModeChip"), "Plan");
await ev(`document.getElementById("dPlus").click()`);
check("+ menüsü: yükle, panodan yol, komutlar", (await itemsOf()).length, 3);
await ev(`document.getElementById("dInput").dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);
await ev(`document.getElementById("dTools").dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);
check("Esc menüyü kapatır", await ev(`document.getElementById("ctMenu").hidden`), true);
await ev(`document.getElementById("dPlus").click()`);
await ev(`document.getElementById("dMessages").dispatchEvent(new MouseEvent("mousedown", { bubbles: true }))`);
check("dışarı tıklayınca menü kapanır", await ev(`document.getElementById("ctMenu").hidden`), true);
await ev(`document.getElementById("dPlus").click()`);
await pickItem("Komut ve beceri listesi");
check("komut listesi öğesi yazı alanına / koyar", await ev(`document.getElementById("dInput").value`), "/");
await typeIn("");

// ===== İngilizce =====
await open(1280, { lang: "en" });
await send1("IZIN-ISTE bes");
await until(`${cardOf}?.querySelector(".perm-box .perm-card")`);
cp = await cardPerm();
check("İngilizce düğme metinleri", cp.buttons, ["Allow", "Always allow in this session", "Deny"]);
await clickIn(".card .perm-box button", "Deny");
await until(`!${cardOf}?.querySelector(".perm-box .perm-card")`);

// ===== Telefon =====
await open(390, { remote: true });
await send1("IZIN-ISTE alti");
check("telefonda izin kartı görünür", await until(`${cardOf}?.querySelector(".perm-box .perm-card")`), true);
check("telefonda kart taşmıyor", await ev(`(() => { const b = ${cardOf}.querySelector(".perm-box"); return b.scrollWidth <= b.clientWidth + 1; })()`), true);
await shot("telefon_izin");
await clickIn(".card .perm-box button", "Deny");
await until(`!${cardOf}?.querySelector(".perm-box .perm-card")`);


// ===== Telefon: araç satırı sığıyor, menü ekran dışına taşmıyor =====
await ev(`${cardOf}.click()`); await sleep(900);
check("telefonda araç satırı görünür (+, model, mod)", await ev(`["dPlus","dModelChip","dModeChip"].every(id => { const r = document.getElementById(id).getBoundingClientRect(); return r.width > 0 && r.left >= 0 && r.right <= innerWidth; })`), true);
await ev(`document.getElementById("dModelChip").click()`);
check("telefonda model menüsü ekrana sığar", await ev(`(() => { const r = document.getElementById("ctMenu").getBoundingClientRect(); return r.left >= 0 && r.right <= innerWidth && r.top >= 0; })()`), true);
await shot("telefon_arac_satiri");

await tally();
check("tarayıcının yerleşik confirm/alert/prompt'u hiç çağrılmadı", native, { confirm: 0, alert: 0, prompt: 0 });
check("sayfa hatası yok", errors, []);
console.log(`${pass + fail} denetim, ${fail} hata`);
process.exit(fail ? 1 : 0);
