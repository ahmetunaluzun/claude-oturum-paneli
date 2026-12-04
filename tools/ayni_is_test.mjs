// window.PanelSameWork (wwwroot/followup.js): kart rozeti "Bu projede N oturum" ve Takip'teki "Çakışma" maddesi
// yalnız aynı kökte İÇ İÇE klasördeki oturumları sayar; tek depodaki kardeş alt klasörler çakışmaz (ProjectRoots.SameWork).
// Tarayıcı açmaz: followup.js'in baş kısmı Node'da değerlendirilir. Kullanım: node tools/ayni_is_test.mjs
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const src = readFileSync(fileURLToPath(new URL("../src/ClaudePanel/wwwroot/followup.js", import.meta.url)), "utf8");
const head = src.split("window.PanelFollowUp = function")[0];
const window = {};
new Function("window", head)(window);
const W = window.PanelSameWork;

const R = "c:\\ai\\belgeler";
const at = (cwd, root = R) => ({ root, cwd });
const cases = [
  ["kardeş alt klasörler çakışmaz", at("C:\\AI\\Belgeler\\Protel Loyalty"), at("C:\\AI\\Belgeler\\Simphony Mutiboard"), false],
  ["depo kökü ile alt klasör çakışır", at("C:\\AI\\Belgeler"), at("C:\\AI\\Belgeler\\Ürün A"), true],
  ["alt klasörün alt klasörü çakışır (/ ve sondaki ayraç)", at("C:/AI/Belgeler/Ürün A/"), at("C:\\AI\\Belgeler\\Ürün A\\alt"), true],
  ["adı benzeyen kardeş (Ürün AB / Ürün A) çakışmaz", at("C:\\AI\\Belgeler\\Ürün AB"), at("C:\\AI\\Belgeler\\Ürün A"), false],
  ["aynı klasör, harf büyüklüğü farklı", at("C:\\AI\\Belgeler\\Ürün A"), at("c:\\ai\\belgeler\\ürün a"), true],
  ["farklı kök çakışmaz", at("C:\\x", "a"), at("C:\\x", "b"), false],
  ["klasör bilinmiyorsa temkinli: çakışır", at(""), at("C:\\AI\\Belgeler\\Ürün A"), true],
  ["kök yoksa çakışmaz", { cwd: "C:\\x" }, { cwd: "C:\\x" }, false],
];
let fail = 0;
for (const [name, a, b, want] of cases) {
  const got = W(a, b) === want && W(b, a) === want;
  console.log(`${got ? "GEÇTİ" : "KALDI"}  ${name}`);
  if (!got) fail = 1;
}
console.log(fail ? "HATA VAR" : "TÜMÜ GEÇTİ");
process.exit(fail);
