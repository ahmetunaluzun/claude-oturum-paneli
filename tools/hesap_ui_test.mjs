// İki hesaplı kota görünümü (Accounts.cs): üst çubukta her hesap adıyla iki halka; geniş, dar ve telefon ekranında
// görünür mü, taşma var mı, koyu/açık temada. Kullanım: node hesap_ui_test.mjs <debugPort> <url> <çıktı öneki>
import { writeFileSync } from "node:fs";
const [port, url, out] = process.argv.slice(2);
const targets = await (await fetch(`http://127.0.0.1:${port}/json`)).json();
const page = targets.find(t => t.type === "page");
const ws = new WebSocket(page.webSocketDebuggerUrl);
let id = 0; const wait = new Map();
ws.onmessage = (m) => { const d = JSON.parse(m.data); if (d.id && wait.has(d.id)) { wait.get(d.id)(d); wait.delete(d.id); } };
await new Promise(r => ws.onopen = r);
const send = (method, params = {}) => new Promise(r => { const i = ++id; wait.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const ev = async (expr) => (await send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true })).result?.result?.value;
let fail = 0;
const check = (name, got, want) => {
  const ok = JSON.stringify(got) === JSON.stringify(want);
  console.log(`${ok ? "GEÇTİ" : "KALDI"}  ${name}${ok ? "" : ` (beklenen ${JSON.stringify(want)}, gelen ${JSON.stringify(got)})`}`);
  if (!ok) fail = 1;
};
// Her halka ekranda ve üstünde başka öğe yok mu (elementFromPoint), üst çubuk yatay taşıyor mu
const measure = `(() => {
  const box = document.getElementById("usage");
  const names = [...box.querySelectorAll(".acct-name")].map(e => e.textContent);
  const rings = [...box.querySelectorAll(".ring")];
  const visible = rings.filter(r => { const b = r.getBoundingClientRect(); if (!b.width) return false;
    const x = b.left + Math.min(14, b.width / 2), y = b.top + b.height / 2;
    return x >= 0 && x <= innerWidth && r.contains(document.elementFromPoint(x, y)); }).length;
  const top = document.querySelector(".top");
  const clipped = [...box.querySelectorAll(".acct-name, .ring b")].filter(e => e.scrollWidth > e.clientWidth + 1).length;
  return { multi: box.classList.contains("multi"), names, rings: rings.length, visible,
    overflow: top.scrollWidth > top.clientWidth + 1, clipped, crit: box.querySelectorAll(".ring.crit").length,
    title: rings[0]?.title || "",
    // Yenilenme süresi ipucuna (title) bırakılmaz: telefonda fare yok, her halkada görünür metin olmalı
    resetIn: [...box.querySelectorAll(".ring .reset-in")].filter(e => { const r = e.getBoundingClientRect();
      return r.width > 0 && r.right <= innerWidth + 1 && /\d/.test(e.textContent) && e.contains(document.elementFromPoint(r.left + 2, r.top + r.height / 2)); }).length,
    // Yenilenme tarih-saati: telefonda her halkada görünür ("Yenilenme bugün 23:10"), masaüstünde ipucunda kalır
    resetAt: [...box.querySelectorAll(".ring .reset-at")].filter(e => { const r = e.getBoundingClientRect();
      return r.width > 0 && r.right <= innerWidth + 1 && /^Yenilenme .*\\d\\d[.:]\\d\\d/.test(e.textContent) && e.contains(document.elementFromPoint(r.left + 2, r.top + r.height / 2)); }).length,
    // Her hesapta ilk halka haftalık (kapalı özet çoğunlukla haftalığı gösterir)
    firstLabel: [...box.querySelectorAll(".acct")].map(a => a.querySelector(".ring small")?.textContent) };
})()`;
// 0.42.0 masaüstü: hesap kotası grup başlığında çubuk (.qb); üst çubuk (#usage) yalnız telefonda.
const measureBars = `(() => {
  const bars = [...document.querySelectorAll("#acctGroups .ag-rings .qb")];
  const seen = e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.right <= innerWidth + 1 && e.contains(document.elementFromPoint(r.left + Math.min(10, r.width / 2), r.top + r.height / 2)); };
  return { bars: bars.length, visible: bars.filter(seen).length, crit: document.querySelectorAll("#acctGroups .qb.crit").length,
    resetIn: [...document.querySelectorAll("#acctGroups .qb .reset-in")].filter(e => /\d/.test(e.textContent) && seen(e)).length,
    usageHidden: getComputedStyle(document.getElementById("usage")).display === "none",
    overflow: document.body.scrollWidth > innerWidth + 1, title: bars[0]?.title || "" };
})()`;
async function shot(w, h, mobile, name) {
  await send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: 1, mobile });
  await sleep(900);
  const m = await ev(measure);
  const s = await send("Page.captureScreenshot", { format: "png", clip: { x: 0, y: 0, width: w, height: mobile ? 260 : 120, scale: 1 } });
  writeFileSync(`${out}_${name}.png`, Buffer.from(s.result.data, "base64"));
  return m;
}
await send("Emulation.setDeviceMetricsOverride", { width: 1500, height: 900, deviceScaleFactor: 1, mobile: false });
await send("Page.navigate", { url });
await sleep(3500);
for (const light of [false, true]) {
  // 0.29.0: telefonda kota bölümü varsayılan kapalı (tek satır özet); halkaları ölçmek için açık başlatılır
  await ev(`localStorage.setItem("panel.settings", JSON.stringify(Object.assign(JSON.parse(localStorage.getItem("panel.settings")||"{}"), {light:${light}, lang:"tr", usageOpen:true}))); location.reload()`);
  await sleep(3500);
  const theme = light ? "acik" : "koyu";
  for (const [w, h, mob, n] of [[1500, 900, false, "genis"], [1100, 900, false, "dar"], [390, 844, true, "telefon"]]) {
    if (!mob) {
      await shot(w, h, mob, `${theme}_${n}`);
      const b = await ev(measureBars);
      check(`${theme} ${n}: 4 kota çubuğu hesap başlıklarında, hepsi görünür`, [b.bars, b.visible], [4, 4]);
      check(`${theme} ${n}: üstteki eski kota gizli, sayfa yana taşmıyor`, [b.usageHidden, b.overflow], [true, false]);
      check(`${theme} ${n}: 4 çubukta yenilenme süresi görünür`, b.resetIn, 4);
      if (n === "genis") {
        check(`${theme}: kişisel haftalık %1 kırmızı`, b.crit, 1);
        check(`${theme}: çubuğun ipucunda yenilenme saati`, b.title.includes("Yenilenme:"), true);
      }
      continue;
    }
    const m = await shot(w, h, mob, `${theme}_${n}`);
    check(`${theme} ${n}: iki hesap adıyla`, [m.multi, m.names], [true, ["Kişisel", "Örnek Şirket A.Ş."]]);
    check(`${theme} ${n}: 4 halka, hepsi görünür`, [m.rings, m.visible], [4, 4]);
    check(`${theme} ${n}: üst çubuk taşmıyor, metin kesilmiyor`, [m.overflow, m.clipped], [false, 0]);
    check(`${theme} ${n}: 4 halkada yenilenme süresi görünür`, m.resetIn, 4);
    check(`${theme} ${n}: her hesapta ilk halka haftalık`, m.firstLabel, ["Hafta", "Hafta"]);
    check(`${theme} ${n}: yenilenme tarih-saati ${mob ? "4 halkada görünür" : "masaüstünde gizli"}`, m.resetAt, mob ? 4 : 0);
    if (n === "genis") {
      check(`${theme}: kişisel haftalık %1 kırmızı`, m.crit, 1);
      check(`${theme}: halkanın üstünde yenilenme saati`, m.title.includes("Yenilenme:"), true);
    }
  }
}
// Yenilenme anı biçimi: aynı gün "bugün", ertesi gün "yarın" (gece yarısı sınırı), daha ilerisi gün.ay
check("yenilenme biçimi: bugün / yarın / ileri tarih / gece yarısı sınırı", await ev(`(() => {
  const now = new Date(2026, 11, 8, 21, 45), f = (y, mo, d, h, mi) => window.__resetWhen(new Date(y, mo, d, h, mi), now);
  return [f(2026, 11, 8, 23, 59), f(2026, 11, 9, 0, 0), f(2026, 11, 9, 23, 59), f(2026, 11, 10, 0, 0), f(2027, 0, 1, 9, 5)];
})()`), ["bugün 23:59", "yarın 00:00", "yarın 23:59", "10.12 00:00", "01.01 09:05"]);
// Kart: rozet hesap adını taşır, ⋯ menüsünde öteki hesaba geçiş
await send("Emulation.setDeviceMetricsOverride", { width: 1500, height: 900, deviceScaleFactor: 1, mobile: false });
await ev(`localStorage.setItem("panel.settings", JSON.stringify(Object.assign(JSON.parse(localStorage.getItem("panel.settings")||"{}"), {light:false}))); location.reload()`);
await sleep(3500);
check("kart rozeti: Terminal · şirket", await ev(`document.querySelector('.card .kind-badge')?.textContent`), "Terminal · Örnek Şirket A.Ş.");
// Konuşma çekmecesi: bilgi satırı oturumun hesabıyla başlar
await ev(`document.querySelector('.card').click()`);
await sleep(1200);
check("çekmece bilgi satırında hesap", (await ev(`document.getElementById("dMeta")?.textContent`) || "").startsWith("Örnek Şirket A.Ş."), true);
await ev(`document.dispatchEvent(new KeyboardEvent("keydown", {key: "Escape"}))`);
await sleep(500);
await ev(`document.querySelector('.card .more').click()`);
await sleep(500);
const items = await ev(`[...document.querySelectorAll('.pop-menu [role=menuitem]')].map(b => b.textContent)`);
check("⋯ menüsünde kişisel hesaba geçiş", items?.includes("Kişisel hesabında devam et"), true);
check("kendi hesabına geçiş yok", items?.some(x => x.includes("Örnek Şirket A.Ş. hesabında")), false);
const s2 = await send("Page.captureScreenshot", { format: "png" });
writeFileSync(`${out}_menu.png`, Buffer.from(s2.result.data, "base64"));
// Yeni oturum penceresi: hesap seçimi görünür; kayıtlı projede şirket hesabı, başka klasörde varsayılan hesap seçili
await ev(`document.dispatchEvent(new KeyboardEvent("keydown", {key: "Escape"}))`);
await sleep(300);
await ev(`document.getElementById("btnNew").click()`);
await sleep(1200);
const pickAcct = (p) => ev(`(() => { const c = document.getElementById("fCwd"); c.value = ${JSON.stringify(p)};
  c.dispatchEvent(new Event("input")); const s = document.getElementById("fAccount"), r = document.getElementById("fAccountRow");
  return { shown: !r.hidden && r.getBoundingClientRect().height > 0, picked: s.selectedOptions[0]?.textContent, n: s.options.length }; })()`);
check("yeni oturum: kayıtlı proje şirket hesabında", await pickAcct(process.env.HESAP_PROJ), { shown: true, picked: "Örnek Şirket A.Ş.", n: 2 });
check("yeni oturum: alt klasör de projenin hesabında", (await pickAcct(process.env.HESAP_PROJ + "\\alt")).picked, "Örnek Şirket A.Ş.");
check("yeni oturum: başka klasör kişisel hesapta", (await pickAcct(process.env.HESAP_BASKA)).picked, "Kişisel");
const s3 = await send("Page.captureScreenshot", { format: "png" });
writeFileSync(`${out}_yeni_oturum.png`, Buffer.from(s3.result.data, "base64"));
// Kota önerisi: kişisel hesapta boşta oturum yokken şerit yok; oturum gelince görünür, "Şimdi değil" susturur
await ev(`document.dispatchEvent(new KeyboardEvent("keydown", {key: "Escape"})); location.reload()`);
await sleep(3500);
const hint = () => ev(`(() => { const h = document.getElementById("quotaHint"), b = h.getBoundingClientRect();
  const btn = document.getElementById("btnQuotaMove"), r = btn.getBoundingClientRect();
  return { shown: !h.hidden && b.height > 0, text: document.getElementById("quotaHintText").textContent, move: btn.textContent,
    btnOnTop: !h.hidden && btn.contains(document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2)),
    overflow: h.scrollWidth > h.clientWidth + 1 }; })()`);
check("kota önerisi: kişisel hesapta oturum yokken görünmez", (await hint()).shown, false);
writeFileSync(process.env.HESAP_KISISEL_PATH, process.env.HESAP_KISISEL_JSON);
let hs;
for (let i = 0; i < 20; i++) { await sleep(500); hs = await hint(); if (hs.shown) break; }
check("kota önerisi: görünür, düğme tıklanabilir, taşmıyor", [hs.shown, hs.btnOnTop, hs.overflow], [true, true, false]);
check("kota önerisi metni", hs.text, "Kişisel hesabında %1 kota kaldı. Boştaki 1 oturum Örnek Şirket A.Ş. hesabına geçirilebilir (orada %92 var); konuşmalar kaybolmaz.");
check("kota önerisi düğmesi", hs.move, "Örnek Şirket A.Ş. hesabına geçir");
for (const [w, h, mob, n] of [[1500, 900, false, "genis"], [390, 844, true, "telefon"]]) {
  await send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: 1, mobile: mob });
  await sleep(700);
  const m = await hint();
  check(`kota önerisi ${n}: düğme görünür, taşma yok`, [m.btnOnTop, m.overflow], [true, false]);
  const s4 = await send("Page.captureScreenshot", { format: "png", clip: { x: 0, y: 0, width: w, height: mob ? 500 : 300, scale: 1 } });
  writeFileSync(`${out}_kota_onerisi_${n}.png`, Buffer.from(s4.result.data, "base64"));
}
await ev(`document.getElementById("btnQuotaLater").click()`);
await sleep(2500);
check("Şimdi değil: öneri susar (durum yenilense de)", (await hint()).shown, false);
// Hesaba göre gruplama: her hesap bir blok, başlığında iki kota halkası, altında kendi oturumları
const groups = () => ev(`[...document.querySelectorAll('#acctGroups .ag')].map(g => ({ name: g.querySelector('h3').textContent,
  rings: g.querySelectorAll('.ag-rings .qb').length,
  cards: [...g.querySelectorAll('.card .name')].map(e => e.textContent),
  marks: [...g.querySelectorAll('.card .acct-mm:not([hidden])')].map(e => e.textContent),
  counts: [...g.querySelectorAll('.lane .count')].map(e => e.textContent) }))`);
for (const [w, h, mob, n] of [[1500, 900, false, "genis"], [390, 844, true, "telefon"]]) {
  await send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: 1, mobile: mob });
  await sleep(900);
  const g = await groups();
  check(`grup ${n}: iki hesap, varsayılan önde`, g.map(x => x.name), ["Kişisel", "Örnek Şirket A.Ş."]);
  check(`grup ${n}: her başlıkta iki kota çubuğu`, g.map(x => x.rings), [2, 2]);
  check(`grup ${n}: oturum çalıştığı hesabın altında`, g.map(x => x.cards), [["Kisisel Proje"], ["Muhasebe Projesi"]]);
  check(`grup ${n}: yalnız eşlemesi farklı oturum işaretli`, g.map(x => x.marks), [["⚠ eşlemesi Örnek Şirket A.Ş."], []]);
  check(`grup ${n}: şerit sayaçları`, g.map(x => x.counts), [["1", "0"], ["1", "0"]]);
  check(`grup ${n}: eski şeritler gizli, sayfa yana taşmıyor`, await ev(`[[...document.querySelectorAll('#viewSessions > .lane:not(.codex-lane)')].every(l => l.hidden), document.body.scrollWidth <= innerWidth + 1]`), [true, true]);
  const s5 = await send("Page.captureScreenshot", { format: "png", captureBeyondViewport: false });
  writeFileSync(`${out}_grup_${n}.png`, Buffer.from(s5.result.data, "base64"));
}
await send("Emulation.setDeviceMetricsOverride", { width: 1500, height: 900, deviceScaleFactor: 1, mobile: false });
check("şerit başlığı yazı rengini sayfadan alır (koyu temada siyah kalmaz)", await ev(`[...document.querySelectorAll('#acctGroups .lane-fold [data-i18n]')].every(e => getComputedStyle(e).color === getComputedStyle(document.body).color)`), true);
check("toplu düğmeler grupların üstünde ve görünür", await ev(`(() => { const b = document.getElementById("btnBulk"); b.hidden = false; /* terminal oturumunda gizli: yeri ölçülsün */ b.scrollIntoView({ block: "center" }); const r = b.getBoundingClientRect();
  return [b.parentElement.id, b.contains(document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2))]; })()`), ["agTools", true]);
// 0.41.0 açılır-kapanır liste: tek satırlık satırlar, hesap bloğu ve şerit masaüstünde katlanır, Kart/Liste geçişi saklanır.
await ev(`scrollTo(0, 0)`);
const cardH = () => ev(`Math.round(document.querySelector('#acctGroups .card').getBoundingClientRect().height)`);
const compactH = await cardH();
// 0.44.2: kartta klasör yolu satırı var (+~20 px); eşik 160 → 185.
check(`0.42.0: kompakt kart ızgarası varsayılan (kart < 185 px, ölçülen ${compactH})`, [await ev(`document.getElementById("viewSessions").classList.contains("list-view")`), compactH < 185], [false, true]);
// 0.44.3: durum noktası alttaki satırın üstüne binmemeli (kullanıcı 17.12: "yazı ile o harf birbirine giriyor").
check("kartta durum noktası alt satırla çakışmıyor", await ev(`[...document.querySelectorAll('#acctGroups .card:not(.codex-card)')].every(c => { const d = c.querySelector('.pav .status-dot').getBoundingClientRect(); const n = [...c.querySelector('.card-top').parentElement.children].find(e => e !== c.querySelector('.card-top') && e.offsetParent && e.getBoundingClientRect().height > 0 && e.getBoundingClientRect().top >= c.querySelector('.card-top').getBoundingClientRect().top); return !n || d.bottom + 2 <= n.getBoundingClientRect().top; })`), true);
const fold = (sel) => ev(`document.querySelector(${JSON.stringify(sel)}).click()`);
const ag0 = `#acctGroups .ag:first-child`;
await fold(`${ag0} .ag-fold`); await sleep(300);
check("hesap katlanır: gövde gizli, başlıkta özet", await ev(`[getComputedStyle(document.querySelector('${ag0} .ag-body')).display, document.querySelector('${ag0} .ag-sum').textContent, document.querySelector('${ag0} .ag-fold').getAttribute('aria-expanded')]`), ["none", "1 bekliyor", "false"]);
const s7 = await send("Page.captureScreenshot", { format: "png", clip: { x: 0, y: 0, width: 1500, height: 520, scale: 1 } });
writeFileSync(`${out}_liste_katli.png`, Buffer.from(s7.result.data, "base64"));
await sleep(2700); // bir yenileme turu: katlı kalmalı
check("hesap katlı kalır (yenilemeden sonra) ve saklanır", await ev(`[document.querySelector('${ag0}').classList.contains('folded'), Object.values(JSON.parse(localStorage.getItem('panel.settings')).agFold || {}).includes(true)]`), [true, true]);
await fold(`${ag0} .ag-fold`); await sleep(300);
await fold(`${ag0} .lane[data-lane="idle"] .lane-fold`); await sleep(300);
check("şerit masaüstünde de katlanır", await ev(`getComputedStyle(document.querySelector('${ag0} .lane[data-lane="idle"] .cards')).display`), "none");
await fold(`${ag0} .lane[data-lane="idle"] .lane-fold`); await sleep(300);
check("öbür hesabın şeridi etkilenmez", await ev(`getComputedStyle(document.querySelector('#acctGroups .ag:nth-child(2) .lane[data-lane="idle"] .cards')).display`), "grid");
await fold(`${ag0} .card .card-fold`); await sleep(300);
check("⌄ kartı açar (ayrıntı alanları gizli değil)", await ev(`(() => { const c = document.querySelector("#acctGroups .card"); return [c.classList.contains("open"), getComputedStyle(c.querySelector(".age")).display !== "none"]; })()`), [true, true]);
await fold(`${ag0} .card .card-fold`); await sleep(300);
check("Liste düğmesi metni", await ev(`document.getElementById("btnView").textContent`), "Liste");
await fold(`#btnView`); await sleep(400);
check("Liste görünümüne geçer, tercih saklanır", [await ev(`document.getElementById("viewSessions").classList.contains("list-view")`), (await cardH()) < 70, await ev(`JSON.parse(localStorage.getItem('panel.settings')).listView`)], [true, true, true]);
await fold(`#btnView`); await sleep(400);
check("Kart ızgarasına döner", await ev(`document.getElementById("btnView").textContent`), "Liste");
// 0.42.0 toplu hesap değiştirme: seçim çubuğunda her hesaba bir düğme; yalnız geçebilecek oturum seçiliyken etkin
await ev(`(() => { const c = [...document.querySelectorAll("#acctGroups .card")].find(c => c.querySelector(".name").textContent === "Muhasebe Projesi");
  c.dispatchEvent(new MouseEvent("click", { bubbles: true, ctrlKey: true })); })()`);
await sleep(500);
check("toplu: hesaba geçir düğmeleri, yalnız öbür hesap etkin", await ev(`[...document.querySelectorAll("#bulkAcct button")].map(b => [b.textContent, b.disabled])`),
  [["→ Kişisel hesabına geçir", false], ["→ Örnek Şirket A.Ş. hesabına geçir", true]]);
const s8 = await send("Page.captureScreenshot", { format: "png", clip: { x: 0, y: 0, width: 1500, height: 420, scale: 1 } });
writeFileSync(`${out}_toplu_hesap.png`, Buffer.from(s8.result.data, "base64"));
await ev(`document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`); await sleep(400);
// 0.42.0 sol menü: düğmeyle ve Ctrl B ile daralır, tercih saklanır; dar pencerede (tercih yokken) kendiliğinden dar
const rail = () => ev(`[document.documentElement.classList.contains("rail-mini"), Math.round(document.getElementById("rail").getBoundingClientRect().width),
  getComputedStyle(document.querySelector("#nav button span[data-i18n]")).display, document.querySelector("#nav button").title, document.getElementById("viewTitle").textContent]`);
check("menü açık: başlıkta görünüm adı", await rail(), [false, 232, "block", "Oturumlar", "Oturumlar"]);
await ev(`document.getElementById("railToggle").click()`); await sleep(400);
check("menü daralır: yalnız simgeler, ad ipucunda, tercih saklanır", [...await rail(), await ev(`JSON.parse(localStorage.getItem('panel.settings')).railMini`)], [true, 64, "none", "Oturumlar", "Oturumlar", true]);
const s9 = await send("Page.captureScreenshot", { format: "png" });
writeFileSync(`${out}_menu_dar.png`, Buffer.from(s9.result.data, "base64"));
await ev(`document.dispatchEvent(new KeyboardEvent("keydown", { key: "b", ctrlKey: true, bubbles: true }))`); await sleep(400);
check("Ctrl B menüyü geri açar", (await rail())[0], false);
await ev(`(() => { const s = JSON.parse(localStorage.getItem("panel.settings")); delete s.railMini; localStorage.setItem("panel.settings", JSON.stringify(s)); location.reload(); })()`);
await send("Emulation.setDeviceMetricsOverride", { width: 900, height: 900, deviceScaleFactor: 1, mobile: false });
await sleep(3500);
check("900 px, tercih yok: menü dar açılır, sayfa yana taşmaz", [(await rail())[0], await ev(`document.body.scrollWidth <= innerWidth + 1`)], [true, true]);
const s10 = await send("Page.captureScreenshot", { format: "png" });
writeFileSync(`${out}_900.png`, Buffer.from(s10.result.data, "base64"));
await send("Emulation.setDeviceMetricsOverride", { width: 1500, height: 900, deviceScaleFactor: 1, mobile: false });
await sleep(600);
await ev(`document.getElementById("btnNew").click()`);
await sleep(1500);
check("proje listesi hesap başlıklarıyla", await ev(`[...document.querySelectorAll('#projList > *')].map(e => e.querySelector('b').textContent)`),
  ["Kişisel", "Baska Proje", "Örnek Şirket A.Ş.", "Muhasebe Projesi"]);
const s6 = await send("Page.captureScreenshot", { format: "png" });
writeFileSync(`${out}_grup_projeler.png`, Buffer.from(s6.result.data, "base64"));
ws.close();
process.exit(fail);
