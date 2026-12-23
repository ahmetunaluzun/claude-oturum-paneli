#!/usr/bin/env bash
# Panel oturumu özgürlüğü (0.38.0): izin kartı (can_use_tool), MCP durumu, bağlayıcı anahtarı, panelin yerel MCP sunucusu.
# Sahte claude (tools/sahte_claude.py) "IZIN-ISTE" / "IZIN-SESSIZ" / "MCP-CAGRI <json>" mesajlarına göre davranır.
# Gerçek ~/.claude'a ve canlı panele dokunmaz: geçici veri klasörü, boş port, sahte claude.
# Kullanım: tools/izin_test.sh [exe]   (varsayılan: Release derlemesi)
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"
P="$T/home/.claude"
mkdir -p "$P/sessions" "$T/data" "$T/proje" "$T/proje2" "$T/proje3"
unset CLAUDE_CONFIG_DIR
export CLAUDE_PANEL_DATA="$T/data" CLAUDE_PANEL_CLAUDE_DIR="$P" CLAUDE_PANEL_PERM_TIMEOUT_SEC=4
fail=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
has() { case "$2" in *"$3"*) echo "GEÇTİ  $1";; *) echo "KALDI  $1 ('$3' yok: ${2:0:300})"; fail=1;; esac; }
hasnt() { case "$2" in *"$3"*) echo "KALDI  $1 ('$3' bulundu)"; fail=1;; *) echo "GEÇTİ  $1";; esac; }
echo '{"claudeAiOauth":{"accessToken":"sahte","subscriptionType":"max"}}' > "$P/.credentials.json"
printf '{"_test":"gece-modu-koruma quota-guard project-guard"}' > "$P/settings.json"
# claude.ai bağlayıcı sayfası oturumun KENDİ hesabının Chrome profilinde açılır (uydurma profil listesi, tarayıcı açılmaz).
# Varsayılan hesap kişisel (kisi@ornek.org), ek hesap .claude-is şirket (sirket@ornek.com, kuruluş adlı).
echo '{"oauthAccount":{"emailAddress":"kisi@ornek.org"}}' > "$T/home/.claude.json"
mkdir -p "$T/home/.claude-is"
echo '{"claudeAiOauth":{"accessToken":"sahte"}}' > "$T/home/.claude-is/.credentials.json"
echo '{"oauthAccount":{"emailAddress":"sirket@ornek.com","organizationName":"Sirket AS"}}' > "$T/home/.claude-is/.claude.json"
printf '{"profile":{"info_cache":{"Default":{"name":"Sirket","user_name":"sirket@ornek.com"},"Profile 1":{"name":"Kisisel","user_name":"kisi@ornek.org"}}}}' > "$T/chrome-state.json"
export CLAUDE_PANEL_CHROME_STATE="$T/chrome-state.json" CLAUDE_PANEL_HUB_OPEN_LOG="$T/acilan.log"
printf '@echo off\r\npy -3.13 "%s"\r\n' "$(cygpath -w "$PWD/tools/sahte_claude.py")" > "$T/sahte-claude.cmd"
PORT=$(pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()')
LOGF="$T/claude.log"; B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_CLAUDE_EXE="$(cygpath -w "$T/sahte-claude.cmd")" SAHTE_CLAUDE_LOG="$(cygpath -w "$LOGF")" \
  "$EXE" --no-window >/dev/null 2>&1 &
PID=$!
trap 'kill $PID 2>/dev/null; sleep 0.5; rm -rf "${T:?}"' EXIT
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && curl -s -o /dev/null "$B/api/state" && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { curl -s -o "$T/resp" -w '%{http_code}' -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d "$2"; }
hosted() { curl -s "$B/api/state" | PYTHONUTF8=1 py -3.13 -c "import json,sys;h=[x for x in json.load(sys.stdin)['hosted'] if x['key']==sys.argv[1]];print(json.dumps(h[0]) if h else '{}')" "$1"; }
field() { PYTHONUTF8=1 py -3.13 -c "import json,sys;d=json.loads(sys.argv[1]);print(eval(sys.argv[2]))" "$1" "$2"; }
bekle() { for _ in $(seq 1 80); do [ "$(field "$(hosted "$1")" "d.get('status')")" = "$2" ] && return; sleep 0.25; done; }
bekle_izin() { for _ in $(seq 1 80); do [ "$(field "$(hosted "$1")" "len(d.get('perms') or [])")" != 0 ] && return; sleep 0.25; done; }
cevaplar() { grep -c "^IZIN-CEVAP" "$LOGF"; }
son_cevap() { grep "^IZIN-CEVAP" "$LOGF" | tail -1; }
winp() { cygpath -w "$1" | sed 's/\\/\\\\/g'; }
PROJ=$(winp "$T/proje"); PROJ2=$(winp "$T/proje2"); PROJ3=$(winp "$T/proje3")

check "oturum açıldı" "$(post /api/hosted "{\"cwd\":\"$PROJ\",\"prompt\":\"merhaba\"}")" 200
K=$(sed 's/.*"key":"\([^"]*\)".*/\1/' "$T/resp"); bekle "$K" idle
H=$(hosted "$K")
check "init: 5 MCP sunucusu" "$(field "$H" "len(d['mcp'])")" 5
check "claude.ai bağlayıcısında ayar sayfası hazır (authenticate yok)" "$(field "$H" "[m['hasAuthUrl'] for m in d['mcp'] if m['name']=='claude.ai Gmail'][0]")" True
check "yerel needs-auth sunucuda adres yok" "$(field "$H" "[m['hasAuthUrl'] for m in d['mcp'] if m['name']=='cloudflare'][0]")" False
check "init: needs-auth durumu" "$(field "$H" "[m['status'] for m in d['mcp'] if m['name']=='cloudflare'][0]")" needs-auth
check "init: failed durumu" "$(field "$H" "[m['status'] for m in d['mcp'] if m['name']=='bozuk'][0]")" failed
check "oturum panel MCP belirtecini ortamdan aldı" "$(grep -c '^MCPENV.*var' "$LOGF")" 1
check "bağlayıcılar varsayılan kapalı" "$(field "$H" "d['connectors']")" False

# ---- izin ver ----
post "/api/hosted/$K/send" '{"text":"IZIN-ISTE bir"}' >/dev/null; bekle_izin "$K"
H=$(hosted "$K"); PID1=$(field "$H" "d['perms'][0]['id']")
hasnt "kart özetinde parola değeri maskeli (API yanıtı)" "$H" "PAROLA-LOGLANMAMALI"
check "izin bekliyor: araç adı" "$(field "$H" "d['perms'][0]['tool']")" mcp__sahte__arac
check "izin kartı 'hep izin' sunuyor" "$(field "$H" "d['perms'][0]['canAlways']")" True
check "oturum durumu izin beklerken çalışıyor" "$(field "$H" "d['status']")" busy
check "yetkisiz (belirteçsiz) izin cevabı 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hosted/$K/permission" -H "Origin: $B" -H 'Content-Type: application/json' -d "{\"id\":\"$PID1\",\"decision\":\"allow\"}")" 403
check "yanlış Origin 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hosted/$K/permission" -H "X-Panel-Token: $TOK" -H 'Origin: http://evil.example' -H 'Content-Type: application/json' -d "{\"id\":\"$PID1\",\"decision\":\"allow\"}")" 403
check "kötü karar 400" "$(post "/api/hosted/$K/permission" "{\"id\":\"$PID1\",\"decision\":\"belki\"}")" 400
check "bilinmeyen izin kimliği 404" "$(post "/api/hosted/$K/permission" '{"id":"yok","decision":"allow"}')" 404
check "bilinmeyen oturum 404" "$(post "/api/hosted/yok/permission" "{\"id\":\"$PID1\",\"decision\":\"allow\"}")" 404
check "bu aşamada cevap verilmedi" "$(cevaplar)" 0
check "izin ver" "$(post "/api/hosted/$K/permission" "{\"id\":\"$PID1\",\"decision\":\"allow\"}")" 200
bekle "$K" idle
has "claude'a allow gitti" "$(son_cevap)" "allow"
check "kart kalktı" "$(field "$(hosted "$K")" "len(d['perms'] or [])")" 0
check "aynı izne ikinci cevap 404" "$(post "/api/hosted/$K/permission" "{\"id\":\"$PID1\",\"decision\":\"allow\"}")" 404

# ---- reddet ----
post "/api/hosted/$K/send" '{"text":"IZIN-ISTE iki"}' >/dev/null; bekle_izin "$K"
P2=$(field "$(hosted "$K")" "d['perms'][0]['id']")
check "reddet" "$(post "/api/hosted/$K/permission" "{\"id\":\"$P2\",\"decision\":\"deny\"}")" 200
bekle "$K" idle
has "claude'a deny + ileti gitti" "$(son_cevap)" "deny"

# ---- bu oturumda hep izin ----
post "/api/hosted/$K/send" '{"text":"IZIN-ISTE uc"}' >/dev/null; bekle_izin "$K"
P3=$(field "$(hosted "$K")" "d['perms'][0]['id']")
check "hep izin ver" "$(post "/api/hosted/$K/permission" "{\"id\":\"$P3\",\"decision\":\"always\"}")" 200
bekle "$K" idle
S=$(son_cevap)
has "hep: allow gitti" "$S" "allow"
has "hep: kural oturum kapsamına çevrildi" "$S" '"destination": "session"'
hasnt "hep: localSettings'e yazılmadı" "$S" "localSettings"

# ---- zaman aşımı = REDDET ----
n=$(cevaplar)
post "/api/hosted/$K/send" '{"text":"IZIN-SESSIZ"}' >/dev/null; bekle_izin "$K"
sleep 6
check "zaman aşımında cevap gitti" "$(cevaplar)" $((n + 1))
has "zaman aşımı reddeder" "$(son_cevap)" "deny"
hasnt "zaman aşımı onaylamaz" "$(son_cevap)" "allow"
bekle "$K" idle

# ---- girdi (parola benzeri alan) panel günlüğüne yazılmaz ----
LOGS=$(cat "$T/data/"*.log 2>/dev/null; cat "$T/data/logs/"* 2>/dev/null)
hasnt "izin girdisi panel günlüğünde yok" "$LOGS" "PAROLA-LOGLANMAMALI"

# ---- MCP yetkilendirme / bağlayıcılar ----
check "mcp-auth: geçersiz sunucu adı" "$(post "/api/hosted/$K/mcp-auth" '{"server":"x; calc.exe"}')" 404
check "mcp-auth: needs-auth olmayan sunucu" "$(post "/api/hosted/$K/mcp-auth" '{"server":"panel"}')" 404
check "mcp-auth: needs-auth sunucu" "$(post "/api/hosted/$K/mcp-auth" '{"server":"cloudflare"}')" 200
bekle "$K" idle
has "oturuma authenticate aracı istendi" "$(grep '^MESAJ' "$LOGF" | tail -1)" "mcp__cloudflare__authenticate"
check "mcp-auth-open: adres yakalanmadıysa 404" "$(post "/api/hosted/$K/mcp-auth-open" '{"server":"cloudflare"}')" 404
check "claude.ai'de bağla (kişisel hesap oturumu): açıldı" "$(post "/api/hosted/$K/mcp-auth-open" '{"server":"claude.ai Gmail"}')" 200
check "kişisel hesap oturumu: kişisel profilde (Profile 1) açıldı" "$(tail -1 "$T/acilan.log")" "$(printf 'Profile 1\thttps://claude.ai/settings/connectors')"
check "şirket hesabı oturumu açıldı" "$(post /api/hosted "{\"cwd\":\"$PROJ3\",\"prompt\":\"merhaba\",\"account\":\".claude-is\"}")" 200
KS=$(sed 's/.*"key":"\([^"]*\)".*/\1/' "$T/resp"); bekle "$KS" idle
check "claude.ai'de bağla (şirket hesabı oturumu): açıldı" "$(post "/api/hosted/$KS/mcp-auth-open" '{"server":"claude.ai Gmail"}')" 200
check "şirket hesabı oturumu: şirket profilinde (Default) açıldı, kişisel profilde değil" "$(tail -1 "$T/acilan.log")" "$(printf 'Default\thttps://claude.ai/settings/connectors')"
check "bağlayıcı: eksik alan 400" "$(post "/api/hosted/$K/connectors" '{}')" 400
check "bağlayıcılar açıldı" "$(post "/api/hosted/$K/connectors" '{"on":true}')" 200
K2=$(sed 's/.*"key":"\([^"]*\)".*/\1/' "$T/resp"); bekle "$K2" idle
check "yeniden başlatılan oturumda bağlayıcı açık" "$(field "$(hosted "$K2")" "d['connectors']")" True
check "bilinmeyen oturumda bağlayıcı 404" "$(post "/api/hosted/yok/connectors" '{"on":true}')" 404

# ---- panelin yerel MCP sunucusu ----
mcp() { curl -s -o "$T/mresp" -w '%{http_code}' -X POST "$B/mcp" -H 'Content-Type: application/json' "${@:2}" -d "$1"; }
LISTE='{"jsonrpc":"2.0","id":1,"method":"tools/list"}'
check "MCP belirteçsiz 401" "$(mcp "$LISTE")" 401
check "MCP yanlış belirteç 401" "$(mcp "$LISTE" -H 'Authorization: Bearer yanlis')" 401
check "MCP panel belirteciyle de 401 (ayrı belirteç)" "$(mcp "$LISTE" -H "Authorization: Bearer $TOK")" 401
check "MCP GET 405" "$(curl -s -o /dev/null -w '%{http_code}' "$B/mcp")" 405
# oturumun kendi belirteciyle çağrı: sahte claude PANEL_MCP_TOKEN'ı kullanır
mcp_oturum() { # $1 oturum anahtarı, $2 json-rpc, $3 MCP-CAGRI | MCP-CAGRI-YANLIS → günlük satırı
  local n; n=$(grep -c '^MCPCEVAP' "$LOGF")
  post "/api/hosted/$1/send" "{\"text\":$(PYTHONUTF8=1 py -3.13 -c 'import json,sys;print(json.dumps(sys.argv[1]))' "$3 $2")}" >/dev/null
  for _ in $(seq 1 60); do [ "$(grep -c '^MCPCEVAP' "$LOGF")" -gt "$n" ] && break; sleep 0.25; done
  grep '^MCPCEVAP' "$LOGF" | tail -1
}
R=$(mcp_oturum "$K2" "$LISTE" MCP-CAGRI)
has "oturum MCP araç listesini aldı" "$R" "panel_oturum_baslat"
has "araç: panel_mesaj_gonder" "$R" "panel_mesaj_gonder"
has "araç: panel_oturum_listesi" "$R" "panel_oturum_listesi"
has "araç: panel_oturum_oku" "$R" "panel_oturum_oku"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$LISTE" MCP-CAGRI-YANLIS)
has "yanlış belirteç: 401" "$R" "401"
hasnt "yanlış belirteç: araç sızmadı" "$R" "panel_oturum_baslat"
call() { echo "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"$1\",\"arguments\":$2}}"; }
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_listesi '{}')" MCP-CAGRI)
has "oturum listesi: açık oturumu içeriyor" "$R" "$K2"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_baslat "{\"proje\":\"$PROJ2\",\"gorev\":\"merhaba\"}")" MCP-CAGRI)
has "hesap verilmeden başlatma reddedildi" "$R" "hesap zorunlu"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_baslat "{\"proje\":\"$PROJ2\",\"gorev\":\"merhaba\",\"hesap\":\"bilinmeyen-hesap\"}")" MCP-CAGRI)
has "bilinmeyen hesap reddedildi" "$R" "Bilinmeyen hesap"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_baslat '{"proje":"göreli\\\\yol","gorev":"merhaba","hesap":"kisisel"}')" MCP-CAGRI)
has "göreli yol reddedildi" "$R" "tam (mutlak) yol"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_baslat '{"proje":"\\\\\\\\sunucu\\\\paylasim","gorev":"merhaba","hesap":"kisisel"}')" MCP-CAGRI)
has "UNC yolu reddedildi" "$R" "tam (mutlak) yol"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_baslat "{\"proje\":\"$(winp "$T/yok-klasor")\",\"gorev\":\"merhaba\",\"hesap\":\"kisisel\"}")" MCP-CAGRI)
has "olmayan klasör reddedildi" "$R" "klasör yok"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_baslat "{\"proje\":\"$PROJ\",\"gorev\":\"merhaba\",\"hesap\":\"kisisel\"}")" MCP-CAGRI)
has "açık oturumu olan projede başlatma yapılmadı" "$R" "zaten açık oturum var"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_baslat "{\"proje\":\"$PROJ2\",\"gorev\":\"merhaba\",\"hesap\":\"kisisel\"}")" MCP-CAGRI)
has "geçerli istek: oturum başlatıldı" "$R" "oturum"
K3=$(PYTHONUTF8=1 py -3.13 -c "import json,sys;b=sys.argv[1].split('\t',3)[3];print(json.loads(json.loads(b)['result']['content'][0]['text'])['oturum'])" "$R")
bekle "$K3" idle
check "başlatılan oturum listede (klasör)" "$(field "$(hosted "$K3")" "d.get('cwd','').lower().endswith('proje2')")" True
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_mesaj_gonder "{\"oturum\":\"$K3\",\"metin\":\"ikinci mesaj\"}")" MCP-CAGRI)
has "mesaj gönderildi" "$R" "Gönderildi"
bekle "$K3" idle
has "hedef oturum mesajı aldı" "$(grep '^MESAJ' "$LOGF" | tail -3)" "ikinci mesaj"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_mesaj_gonder '{"oturum":"yok","metin":"x"}')" MCP-CAGRI)
has "olmayan oturuma mesaj reddedildi" "$R" "Oturum bulunamadı"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_oku "{\"oturum\":\"$K3\",\"son\":5}")" MCP-CAGRI)
has "oturum okundu" "$R" "mesajlar"
bekle "$K2" idle
R=$(mcp_oturum "$K2" "$(call panel_oturum_oku '{"oturum":"yok"}')" MCP-CAGRI)
has "olmayan oturum okunamaz" "$R" "Oturum bulunamadı"

# ---- hesap ve çaba araçları ----
arac() { bekle "$K2" idle; R=$(mcp_oturum "$K2" "$(call "$1" "$2")" MCP-CAGRI); }
arac panel_caba_degistir '{"oturum":"yok","caba":"high"}'
has "çaba aracı: olmayan oturum" "$R" "Oturum bulunamadı"
arac panel_caba_degistir "{\"oturum\":\"$K3\",\"caba\":\"aşırı\"}"
has "çaba aracı: geçersiz değer" "$R" "Geçersiz çaba"
arac panel_caba_degistir "{\"oturum\":\"$K3\",\"caba\":\"xhigh\"}"
has "çaba aracı: değişti" "$R" "Çaba değişti"
check "çaba aracı: kartta" "$(field "$(hosted "$K3")" "d['effort']")" xhigh
arac panel_hesap_degistir '{"oturum":"yok","hesap":"protel"}'
has "hesap aracı: olmayan oturum" "$R" "Oturum bulunamadı"
arac panel_hesap_degistir "{\"oturum\":\"$K3\",\"hesap\":\"bilinmeyen-hesap\"}"
has "hesap aracı: bilinmeyen hesap" "$R" "Bilinmeyen hesap"
arac panel_hesap_degistir "{\"oturum\":\"$K3\",\"hesap\":\"kisisel\"}"
has "hesap aracı: aynı hesap" "$R" "zaten bu hesapta"
arac panel_hesap_degistir "{\"oturum\":\"$K2\",\"hesap\":\"protel\"}"
has "hesap aracı: çalışan oturuma dokunmaz" "$R" "Oturum çalışıyor"
arac panel_hesap_degistir "{\"oturum\":\"$K3\",\"hesap\":\"protel\"}"
K4=$(PYTHONUTF8=1 py -3.13 -c "import json,sys;b=sys.argv[1].split('\t',3)[3];print(json.loads(json.loads(b)['result']['content'][0]['text'])['oturum'])" "$R")
bekle "$K4" idle
check "hesap aracı: yeni hesapta açıldı" "$(field "$(hosted "$K4")" "d['account']")" .claude-is
check "hesap aracı: çaba korundu" "$(field "$(hosted "$K4")" "d['effort']")" xhigh
check "hesap aracı: eski oturum kapandı" "$(hosted "$K3")" "{}"

# ---- /model: çalışan oturumun modeli değişir (set_model) ----
bekle "$K2" idle
check "model: eksik alan 400" "$(post "/api/hosted/$K2/model" '{}')" 400
check "model: bilinmeyen ad 404" "$(post "/api/hosted/$K2/model" '{"model":"gpt"}')" 404
check "model: bilinmeyen oturum 404" "$(post "/api/hosted/yok/model" '{"model":"opus"}')" 404
check "model: yetkisiz 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hosted/$K2/model" -H "Origin: $B" -H 'Content-Type: application/json' -d '{"model":"opus"}')" 403
check "model: opus" "$(post "/api/hosted/$K2/model" '{"model":"opus"}')" 200
sleep 1
has "claude'a set_model gitti" "$(grep '^MODEL' "$LOGF" | tail -1)" "opus"
check "kartta model güncellendi" "$(field "$(hosted "$K2")" "d['model']")" opus
check "model: önceki sürüm tam kimlikle (claude-opus-5-5)" "$(post "/api/hosted/$K2/model" '{"model":"claude-opus-5-5"}')" 200
sleep 1
has "tam kimlik claude'a gitti" "$(grep '^MODEL' "$LOGF" | tail -1)" "claude-opus-5-5"
check "model: başka aile kimliği 404" "$(post "/api/hosted/$K2/model" '{"model":"claude-gpt-5"}')" 404
check "model: kimliğe ek argüman 404" "$(post "/api/hosted/$K2/model" '{"model":"claude-opus-5-5 --x"}')" 404
check "model: yeni oturumda bozuk kimlik reddedilir" "$(post "/api/hosted" "{\"cwd\":\"$(pwd -W 2>/dev/null || pwd)\",\"prompt\":\"x\",\"model\":\"claude-opus-5-5;x\"}")" 400
check "model: varsayılan (boş)" "$(post "/api/hosted/$K2/model" '{"model":""}')" 200
sleep 1
has "varsayılana dönüş claude'a gitti" "$(grep '^MODEL' "$LOGF" | tail -1)" "None"
check "kartta model boşaldı" "$(field "$(hosted "$K2")" "d['model']")" None

# ---- araç satırı: çaba ve izin modu ----
check "çaba: eksik alan 400" "$(post "/api/hosted/$K2/effort" '{}')" 400
check "çaba: bilinmeyen değer 404" "$(post "/api/hosted/$K2/effort" '{"value":"aşırı"}')" 404
check "çaba: bilinmeyen oturum 404" "$(post "/api/hosted/yok/effort" '{"value":"high"}')" 404
check "çaba: yetkisiz 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hosted/$K2/effort" -H "Origin: $B" -H 'Content-Type: application/json' -d '{"value":"high"}')" 403
check "çaba: high" "$(post "/api/hosted/$K2/effort" '{"value":"high"}')" 200
sleep 1
has "claude'a effortLevel gitti" "$(grep '^AYAR' "$LOGF" | tail -1)" 'effortLevel": "high'
check "kartta çaba" "$(field "$(hosted "$K2")" "d['effort']")" high
check "mod: bilinmeyen değer 404" "$(post "/api/hosted/$K2/mode" '{"value":"bypassPermissions"}')" 404
check "mod: bilinmeyen oturum 404" "$(post "/api/hosted/yok/mode" '{"value":"plan"}')" 404
check "mod: yetkisiz 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hosted/$K2/mode" -H "Origin: $B" -H 'Content-Type: application/json' -d '{"value":"plan"}')" 403
check "mod: plan" "$(post "/api/hosted/$K2/mode" '{"value":"plan"}')" 200
sleep 1
has "claude'a izin modu gitti" "$(grep '^AYAR' "$LOGF" | tail -1)" "set_permission_mode	plan"
check "kartta mod" "$(field "$(hosted "$K2")" "d['mode']")" plan

# ---- tarayıcı kökenli (Origin'li) istek panel MCP'sine giremez ----
check "Origin'li istek /mcp'ye giremiyor" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/mcp" -H 'Content-Type: application/json' -H 'Origin: http://evil.example' -d "$LISTE")" 403
[ $fail -eq 0 ] && echo "TÜM TESTLER GEÇTİ" || echo "BAZI TESTLER KALDI"
exit $fail
