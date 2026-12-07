// Son oturumlar toplama arayüz testi (07.12.2026): ×N düğmesi, açılır eski oturum listesi, sağ kenar hizası, eski kopyayı
// seçip açma penceresi, ?open=<eski kopya> bağlantısı, başlıkta HTML kaçışı, İngilizce, 1280 koyu/açık + 390 telefon taşma.
// tools/son_oturumlar_test.sh kurar (uydurma kayıtlar: tools/son_oturumlar_ortam.py). Oturum AÇILMAZ (onay penceresinde Vazgeç).
// Kullanım: node son_oturumlar_ui_test.mjs <debugPort> <url> <çıktıÖneki>
import { writeFileSync } from "node:fs";
const [port, url, out] = process.argv.slice(2);
const page = (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find(t => t.type === "page");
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
const until = async (expr, ms = 20000) => { for (let i = 0; i < ms / 250; i++) { if (await ev(expr)) return true; await sleep(250); } return false; };
const g = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, "0")}`;
const INJECT = (lang, light) => `(() => {
  localStorage.setItem("panel.settings", JSON.stringify({ lang: "${lang}", light: ${light}, notify: false, sound: false }));
  window.__n = { confirm: 0, alert: 0, prompt: 0 };
  for (const k of ["confirm", "alert", "prompt"]) window[k] = () => { window.__n[k]++; return k === "confirm" ? false : null; };
  window.addEventListener("error", e => (window.__errors ||= []).push(String(e.message)));
  window.addEventListener("unhandledrejection", e => (window.__errors ||= []).push(String(e.reason)));
})();`;
await send("Page.enable");
await send("Emulation.setFocusEmulationEnabled", { enabled: true });
let injected = null;
const native = { confirm: 0, alert: 0, prompt: 0 }, errors = [];
const tally = async () => { const n = await ev(`window.__n`); for (const k in native) native[k] += n[k]; errors.push(...await ev(`window.__errors || []`)); };
async function open(width, { lang = "tr", light = false, query = "?view=recent" } = {}) {
  if (injected) { await tally(); await send("Page.removeScriptToEvaluateOnNewDocument", { identifier: injected }); }
  injected = (await send("Page.addScriptToEvaluateOnNewDocument", { source: INJECT(lang, light) })).result.identifier;
  await send("Emulation.setDeviceMetricsOverride", { width, height: width < 500 ? 844 : 900, deviceScaleFactor: 1, mobile: width < 500 });
  await send("Page.navigate", { url: url + query });
  await until(`document.querySelectorAll("#recentList .recent-item").length >= 40`);
  await sleep(700);
}
const shot = async (name) => {
  await sleep(450);
  const s = await Promise.race([send("Page.captureScreenshot", { format: "png" }), sleep(8000)]);
  if (s?.result?.data) writeFileSync(`${out}_${name}.png`, Buffer.from(s.result.data, "base64")); else check(`görüntü alınamadı: ${name}`, false, true);
};
const mores = () => ev(`[...document.querySelectorAll("#recentList .r-more:not(.r-more-empty)")].map(b => [b.textContent, b.getAttribute("aria-expanded"), b.title])`);
const subs = () => ev(`[...document.querySelectorAll("#recentList .recent-sub")].map(s => s.querySelectorAll(".recent-item").length)`);
const click = async (expr, ms = 400) => { await ev(`(${expr}).click()`); await sleep(ms); };
const MORE = (n) => `document.querySelectorAll("#recentList .r-more:not(.r-more-empty)")[${n}]`;
// Taşma + hiza: yatay kaydırma yok; her satırın sağ kenarı aynı; düğmeler ≥ 44 px.
const measure = () => ev(`(() => {
  const w = document.documentElement.clientWidth, items = [...document.querySelectorAll("#recentList > .recent-item")];
  const rights = new Set(items.map(i => Math.round(i.getBoundingClientRect().right)));
  const small = [...document.querySelectorAll("#recentList .r-more:not(.r-more-empty)")].filter(b => b.getBoundingClientRect().height < 44 || b.getBoundingClientRect().width < 44).length;
  return { tasma: document.documentElement.scrollWidth > w || items.some(i => i.getBoundingClientRect().right > w + 1), hiza: rights.size, kucukDugme: small };
})()`);
const CLEAN = { tasma: false, hiza: 1, kucukDugme: 0 };

// ================= 1280 koyu =================
await open(1280);
check("40 satır (toplanmış), eski oturumlar kapalı", [await ev(`document.querySelectorAll("#recentList > .recent-item").length`), await subs()], [40, []]);
check("×N düğmeleri: sayı = toplam oturum, kapalı, açıklama", await mores(), [
  ["×6", "false", "Aynı işin 5 eski oturumu: göster"], ["×2", "false", "Aynı işin 1 eski oturumu: göster"], ["×2", "false", "Aynı işin 1 eski oturumu: göster"]]);
check("toplanmamış satırlarda boş yer (görünmez, tıklanamaz)", await ev(`(() => { const e = document.querySelector("#recentList .r-more-empty"); return [e.tagName, getComputedStyle(e).visibility]; })()`), ["SPAN", "hidden"]);
check("başlıktaki HTML metin olarak görünür", await ev(`[...document.querySelectorAll("#recentList .r-main b")].some(b => b.textContent === "Başlıkta <b>kalın</b> etiket") && !document.querySelector("#recentList .r-main b b")`), true);
check("1280 koyu, kapalı: taşma yok, satırlar hizalı", await measure(), CLEAN);
await click(MORE(0));
check("×6 açıldı: 5 eski oturum, düğme açık ve odakta", [await subs(), (await mores())[0].slice(1), await ev(`document.activeElement === ${MORE(0)}`)], [[5], ["true", "Eski oturumları gizle"], true]);
check("eski oturumlar ana satırın hemen altında, en yeni üstte", await ev(`(() => { const s = document.querySelector("#recentList .recent-sub");
  return [s.previousElementSibling.dataset.id, [...s.querySelectorAll(".recent-item")].map(i => i.dataset.id)]; })()`), [g(1), [4, 5, 6, 7, 8].map(g)]);
check("eski oturum satırlarında da seçim kutusu", await ev(`document.querySelectorAll("#recentList .recent-sub .r-pick:not([disabled])").length`), 5);
check("1280 koyu, açık: taşma yok, satırlar hizalı", await measure(), CLEAN);
await shot("1280_koyu_acik");
// eski kopyayı seç → açma penceresi o oturumu listeler → Vazgeç
await click(`document.querySelectorAll("#recentList .recent-sub .r-pick")[4]`);
check("eski kopya seçildi: çubukta 1 oturum", await ev(`[document.getElementById("recentBar").hidden, document.getElementById("recentCount").textContent]`), [false, "1 oturum seçili"]);
await click(`document.getElementById("btnRecentOpen")`);
check("açma penceresi eski kopyayı listeler", await ev(`[...document.querySelectorAll("#dlgAsk[open] li")].map(l => l.textContent)`), ["Talimat dosyasını oku ve uygula"]);
await click(`document.querySelector('#dlgAsk[open] button[value="cancel"], #dlgAsk[open] button:not(.primary)')`);
check("Vazgeç: pencere kapandı, seçim duruyor", [await ev(`!!document.querySelector("#dlgAsk[open]")`), await ev(`document.getElementById("recentCount").textContent`)], [false, "1 oturum seçili"]);
await click(MORE(0));
check("×6 kapandı", [await subs(), (await mores())[0][1]], [[], "false"]);
// arama: toplanmış satır süzgeçte de toplu kalır
await ev(`(() => { const s = document.getElementById("search"); s.value = "Talimat"; s.dispatchEvent(new Event("input")); })()`); await sleep(400);
check("arama: iki 'Talimat' satırı, birinde ×6", [await ev(`document.querySelectorAll("#recentList > .recent-item").length`), (await mores()).map(m => m[0])], [2, ["×6"]]);
await ev(`(() => { const s = document.getElementById("search"); s.value = ""; s.dispatchEvent(new Event("input")); })()`); await sleep(400);

// ================= ?open=<eski kopya> =================
await open(1280, { query: `?open=${g(6)}` });
check("?open= eski kopyayı da açar (konuşma çekmecesi)", await until(`document.body.classList.contains("drawer-open")`, 8000), true);

// ================= açık tema, telefon, İngilizce =================
await open(1280, { light: true });
await click(MORE(1));
check("1280 açık tema, ×2 açık: taşma yok, hizalı", await measure(), CLEAN);
await open(390);
await click(MORE(0));
check("390 telefon, ×6 açık: taşma yok, hizalı, düğme ≥ 44 px", await measure(), CLEAN);
await shot("390_telefon");
await open(1280, { lang: "en" });
check("İngilizce açıklama", (await mores())[0][2], "5 older session(s) of the same task: show");

await tally();
check("tarayıcının confirm / alert / prompt penceresi hiç açılmadı", native, { confirm: 0, alert: 0, prompt: 0 });
check("sayfada betik hatası yok", errors, []);
console.log(`\n${pass} geçti, ${fail} kaldı`);
ws.close();
process.exit(fail ? 1 : 0);
