// md.js birim testi: dosya sahte window ile çalıştırılır, çıkan HTML karşılaştırılır. Kullanım: node tools/md_test.mjs
import { readFileSync } from "node:fs";
const window = {};
new Function("window", readFileSync(new URL("../src/ClaudePanel/wwwroot/md.js", import.meta.url), "utf8"))(window);
let fail = 0, passed = 0;
const check = (name, src, want) => {
  const got = window.md(src);
  if (got === want) passed++; else fail++;
  console.log(got === want ? `GEÇTİ  ${name}` : `KALDI  ${name}\n  beklenen ${want}\n  gelen    ${got}`);
};
const a = (url, label) => `<a class="md-link" href="${url}" title="${url}" target="_blank" rel="noopener noreferrer">${label}</a>`;
const U = "https://ornek.test/x";
check("kalın, italik, kod", "**k** *i* `c`", "<p><strong>k</strong> <em>i</em> <code>c</code></p>");
check("bağlantı", `bak [ad](${U}).`, `<p>bak ${a(U, "ad")}.</p>`);
check("maddede bağlantı", `- [ad](${U})`, `<ul><li>${a(U, "ad")}</li></ul>`);
check("tabloda bağlantı", `| [ad](${U}) |`, `<div class="tbl"><table><thead><tr><th>${a(U, "ad")}</th></tr></thead><tbody></tbody></table></div>`);
check("satırda iki bağlantı", `[a](${U}) [b](${U}/2)`, `<p>${a(U, "a")} ${a(U + "/2", "b")}</p>`);
check("adda kalın ve kod", `[**k** \`c\`](${U})`, `<p>${a(U, "<strong>k</strong> <code>c</code>")}</p>`);
check("kalın içinde bağlantı", `**[ad](${U})**`, `<p><strong>${a(U, "ad")}</strong></p>`);
check("adreste * biçimlenmez", `[a](${U}?q=**b**)`, `<p>${a(U + "?q=**b**", "a")}</p>`);
check("adreste parantez", `[a](${U}_(b))`, `<p>${a(U + "_(b)", "a")}</p>`);
check("adreste &", `[a](${U}?a=1&b=2)`, `<p>${a(U + "?a=1&amp;b=2", "a")}</p>`);
check("kodun içindeki örnek bağlantı olmaz", `\`[a](${U})\``, `<p><code>[a](${U})</code></p>`);
check("kodun içindeki ** aynen kalır", "`**a**`", "<p><code>**a**</code></p>");
check("kod bloğunda bağlantı olmaz", "```\n[a](" + U + ")\n```", `<pre><code>[a](${U})</code></pre>`);
for (const kotu of ["javascript:alert(1)", "data:text/html,x", "file:///C:/x", "//ornek.test", "C:/x.md"])
  check(`bağlantı olmaz: ${kotu}`, `[a](${kotu})`, `<p>[a](${kotu})</p>`);
check("adresten öznitelik kaçamaz", `[a](${U}"onmouseover="alert(1))`, `<p>${a(U + "&quot;onmouseover=&quot;alert(1)", "a")}</p>`);
check("adda HTML kaçışlı", `[<img src=x>](${U})`, `<p>${a(U, "&lt;img src=x&gt;")}</p>`);
check("sahte yer tutucu etkisiz", "\u00000\u0000 `c`", "<p>0 <code>c</code></p>");
const t0 = Date.now(); window.md("[a](https://" + "(".repeat(50000) + "[".repeat(50000));
if (Date.now() - t0 < 1000) { passed++; console.log("GEÇTİ  bozuk uzun girdi hızlı"); } else { fail++; console.log(`KALDI  bozuk uzun girdi ${Date.now() - t0} ms`); }
console.log(`${passed} geçti, ${fail} kaldı`);
process.exit(fail ? 1 : 0);
