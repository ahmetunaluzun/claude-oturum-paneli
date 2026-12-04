// Ayarlar → Hesaplar kartında Claude girişi (ClaudeAuth.cs): rozet, durum metni, "Giriş yap" düğmesi; geniş ve telefon
// ekranında görünür mü, taşma var mı, koyu/açık temada. Düğmeye basınca bildirim çıkar mı.
// Kullanım: node giris_ui_test.mjs <debugPort> <url> <çıktı öneki>   (tools/giris_test.sh çağırır)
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
const until = async (expr, ms = 15000) => { for (let t = 0; t < ms; t += 250) { if (await ev(expr)) return true; await sleep(250); } return false; };
let fail = 0;
const check = (name, got, want) => {
  const ok = JSON.stringify(got) === JSON.stringify(want);
  console.log(`${ok ? "GEÇTİ" : "KALDI"}  ${name}${ok ? "" : ` (beklenen ${JSON.stringify(want)}, gelen ${JSON.stringify(got)})`}`);
  if (!ok) fail = 1;
};
const card = (id) => `document.querySelector('#setClaude [data-acct="${id}"]')`;
// Öğe ekranda ve üstünde başka öğe yok (elementFromPoint), metin kesilmiyor, kart yatay taşmıyor
const seen = (sel) => `(() => { const e = ${sel}; if (!e) return false; const r = e.getBoundingClientRect(); if (!r.width) return false;
  const x = r.left + Math.min(8, r.width / 2), y = r.top + r.height / 2; e.scrollIntoView({ block: "center" });
  const r2 = e.getBoundingClientRect(); return e.contains(document.elementFromPoint(r2.left + Math.min(8, r2.width / 2), r2.top + r2.height / 2)); })()`;
const measure = `(() => {
  const cards = [...document.querySelectorAll("#setClaude .set-card")];
  return { overflow: cards.filter(c => c.scrollWidth > c.clientWidth + 1).length,
    clipped: [...document.querySelectorAll("#setClaude .acct-login-badge, #setClaude [data-act=acct-login]")].filter(e => e.scrollWidth > e.clientWidth + 1).length };
})()`;

await send("Emulation.setDeviceMetricsOverride", { width: 1500, height: 900, deviceScaleFactor: 1, mobile: false });
await send("Page.navigate", { url });
await sleep(3000);
for (const light of [false, true]) {
  await ev(`localStorage.setItem("panel.settings", JSON.stringify(Object.assign(JSON.parse(localStorage.getItem("panel.settings")||"{}"), {light:${light}, lang:"tr"}))); location.reload()`);
  await sleep(3000);
  await ev(`document.getElementById("btnSettings").click()`);
  await until(`!document.getElementById("viewSettings").hidden`);
  check(`kartlarda giriş durumu geldi (${light ? "açık" : "koyu"})`, await until(`document.querySelectorAll("#setClaude .acct-login small").length >= 4 && ![...document.querySelectorAll("#setClaude .acct-login small")].some(s => s.textContent.includes("okunuyor"))`), true);
  if (!light) {
    check("rozetler: iki 'Giriş gerekli', bir 'Giriş bitiyor'", await ev(`[...document.querySelectorAll("#setClaude .acct-login-badge")].map(b => b.textContent + (b.classList.contains("bad") ? "!" : "")).sort()`),
      ["Giriş bitiyor", "Giriş gerekli!", "Giriş gerekli!"]);
    check("süresi dolan hesapta metin", await ev(`${card(".claude-is")}.querySelector(".acct-login small").textContent.startsWith("Girişin süresi doldu (")`), true);
    check("giriş yok metni", await ev(`${card(".claude-cikis")}.querySelector(".acct-login small").textContent`), "Bu hesapta giriş yok. Giriş yap'a basın.");
    check("geçerli hesapta bitiş tarihi", await ev(`/^Giriş geçerli, bitiş: \\d{2} \\S+ \\d{4}? ?/.test(${card(".claude")}.querySelector(".acct-login small").textContent) || ${card(".claude")}.querySelector(".acct-login small").textContent.startsWith("Giriş geçerli, bitiş: ")`), true);
    check("sorunlu hesapta düğme vurgulu, geçerlide sade", await ev(`[".claude-is", ".claude-cikis", ".claude-yakin", ".claude"].map(i => document.querySelector('#setClaude [data-acct="' + i + '"] [data-act=acct-login]').classList.contains("primary"))`), [true, true, true, false]);
  }
  for (const [w, h, mobile, name] of [[1500, 900, false, "genis"], [390, 844, true, "telefon"]]) {
    await send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: 1, mobile });
    await sleep(700);
    const m = await ev(measure);
    check(`${name} ${light ? "açık" : "koyu"}: taşma yok`, m, { overflow: 0, clipped: 0 });
    check(`${name} ${light ? "açık" : "koyu"}: düğme ve rozet görünür`, [await ev(seen(`${card(".claude-is")}.querySelector("[data-act=acct-login]")`)), await ev(seen(`${card(".claude-is")}.querySelector(".acct-login-badge")`))], [true, true]);
    await ev(`${card(".claude-is")}.scrollIntoView({ block: "center" })`); await sleep(300);
    const s = await send("Page.captureScreenshot", { format: "png" });
    writeFileSync(`${out}_${name}_${light ? "acik" : "koyu"}.png`, Buffer.from(s.result.data, "base64"));
  }
  await send("Emulation.setDeviceMetricsOverride", { width: 1500, height: 900, deviceScaleFactor: 1, mobile: false });
}
// Düğmeye bas: bildirim çıkar, düğme yeniden açılır
await ev(`${card(".claude-yakin")}.querySelector("[data-act=acct-login]").click()`);
check("Giriş yap → bildirim", await until(`[...document.querySelectorAll(".toast, #toast, [role=status]")].some(e => e.textContent.includes("Giriş penceresi açıldı"))`, 5000), true);
check("düğme yeniden basılabilir", await ev(`!${card(".claude-yakin")}.querySelector("[data-act=acct-login]").disabled`), true);
ws.close();
process.exit(fail);
