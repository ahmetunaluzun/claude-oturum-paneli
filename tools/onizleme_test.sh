#!/usr/bin/env bash
# Telefonda dosya önizleme testi (Preview.cs, /api/files/preview, /onizleme/<bilet>/…). Test kopyası boş bir portta, sahte
# dosya kökünde (CLAUDE_PANEL_FILES_ROOT) çalışır; canlı panele ve gerçek ~/.claude'a dokunmaz.
# Denetlenenler: bilet adresi, sandbox CSP, klasör içi alt kaynak ve aralık isteği, klasör dışına kaçış, gizli dosya,
# geçersiz bilet, önizlenemeyen uzantı, belirteçsiz 403, telefon adresinden çerezsiz bilet açılır ama API açılmaz, seçim kaydı.
# Kullanım: tools/onizleme_test.sh [exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"; TW=$(cygpath -w "$T")
unset CLAUDE_CONFIG_DIR
fail=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
freeport() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()' | tr -d '\r'; }
mkdir -p "$T/claude" "$T/data" "$T/tmp" "$T/kok/Proje/docs/aday" "$T/kok/Gizli"
printf '{"Notify":false,"Introduced":true}' > "$T/data/tray.json"
echo '{"claudeAiOauth":{"accessToken":"sahte"}}' > "$T/claude/.credentials.json"
echo '<!DOCTYPE html><title>secim</title><p>merhaba</p>' > "$T/kok/Proje/docs/secim.html"
head -c 5000 /dev/zero > "$T/kok/Proje/docs/aday/parca.mp3"
echo 'GIZLI=1' > "$T/kok/Proje/docs/.env"
echo 'not' > "$T/kok/Proje/docs/not.txt"
echo '<p>dis</p>' > "$T/kok/Gizli/dis.html"

PORT=$(freeport); B="http://127.0.0.1:$PORT"; RH=test.ts.net
CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" CLAUDE_PANEL_CLAUDE_DIR="$TW\\claude" CLAUDE_PANEL_CODEX_HOME="$TW\\codex" \
  CLAUDE_PANEL_FILES_ROOT="$TW\\kok" CLAUDE_PANEL_REMOTE_HOST=$RH TMP="$TW\\tmp" TEMP="$TW\\tmp" "$EXE" --no-window > "$T/panel.out" 2>&1 &
PID=$!
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
L=(-H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json")
prev() { curl -s -w '\n%{http_code}' -X POST "${L[@]}" -d "{\"path\":\"$(cygpath -w "$1" | sed 's/\\/\\\\/g')\"}" "$B/api/files/preview"; }

R=$(prev "$T/kok/Proje/docs/secim.html")
check "html için bilet adresi" "$(echo "$R" | tail -1)" "200"
U=$(py -3.13 -c "import json,sys; print(json.loads(sys.argv[1])['url'])" "$(echo "$R" | head -1)")
BASE="${U%/*}"
check "sayfa açılır" "$(curl -s -o /dev/null -w '%{http_code} %{content_type}' "$B$U")" "200 text/html; charset=utf-8"
check "sayfa sandbox CSP ile (panel kökeninde çalışmaz)" "$(curl -s -D - -o /dev/null "$B$U" | grep -ic '^content-security-policy: sandbox allow-scripts')" "1"
check "aynı klasörden ses dosyası" "$(curl -s -o /dev/null -w '%{http_code} %{content_type}' "$B$BASE/aday/parca.mp3")" "200 audio/mpeg"
check "ses dosyasında aralık isteği" "$(curl -s -o /dev/null -w '%{http_code}' -H 'Range: bytes=0-99' "$B$BASE/aday/parca.mp3")" "206"
check "klasör dışına kaçış yok (../)" "$(curl -s -o /dev/null -w '%{http_code}' --path-as-is "$B$BASE/../../Gizli/dis.html")" "404"
check "klasör dışına kaçış yok (%2e%2e)" "$(curl -s -o /dev/null -w '%{http_code}' --path-as-is "$B$BASE/%2e%2e/%2e%2e/Gizli/dis.html")" "404"
echo "kaynak" > "$T/kok/Proje/docs/kod.py"
check "biletle kaynak kod okunmaz" "$(curl -s -o /dev/null -w '%{http_code}' "$B$BASE/kod.py")" "404"
check "gizli dosya (.env) verilmez" "$(curl -s -o /dev/null -w '%{http_code}' "$B$BASE/.env")" "404"
check "geçersiz bilet" "$(curl -s -o /dev/null -w '%{http_code}' "$B/onizleme/yok/secim.html")" "404"
check "önizlenemeyen uzantıya bilet yok" "$(prev "$T/kok/Proje/docs/not.txt" | tail -1)" "404"
check "kök dışı dosyaya bilet yok" "$(prev "$T/data/tray.json" | tail -1)" "404"
check "belirteçsiz bilet isteği 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "Origin: $B" -H 'Content-Type: application/json' -d '{"path":"x"}' "$B/api/files/preview")" "403"
curl -s -o /dev/null -X POST "${L[@]}" -d '{"enabled":true}' "$B/api/remote/enable"
PC=$(curl -s -X POST "${L[@]}" "$B/api/remote/pair" | grep -o '"code":"[0-9]*' | cut -d'"' -f4)
HDR=$(mktemp)
curl -s -o /dev/null -D "$HDR" -X POST -H "Host: $RH" -H "Origin: https://$RH" -H 'Content-Type: application/json' -d "{\"code\":\"$PC\",\"name\":\"Test\"}" "$B/api/remote/claim"
CK=$(grep -i "^set-cookie: cp_dev" "$HDR" | tr -d '\r' | sed -E 's/^[^:]*: (cp_dev=[^;]*).*/\1/'); rm -f "$HDR"
RT=$(curl -s -H "Host: $RH" -b "$CK" "$B/" | grep -o 'panel-token" content="[^"]*' | cut -d'"' -f3)
RP=$(curl -s -w '\n%{http_code}' -X POST -H "Host: $RH" -H "Origin: https://$RH" -b "$CK" -H "X-Panel-Token: $RT" -H 'Content-Type: application/json' \
  -d "{\"path\":\"$(cygpath -w "$T/kok/Proje/docs/secim.html" | sed 's/\\/\\\\/g')\"}" "$B/api/files/preview")
check "eşleşmiş telefon bilet alır" "$(echo "$RP" | tail -1)" "200"
check "telefon adresinden çerezsiz bilet sayfası açılır" "$(curl -s -o /dev/null -w '%{http_code}' -H "Host: $RH" -H 'X-Forwarded-For: 100.1.1.1' "$B$U")" "200"
check "telefon adresinden çerezsiz API açılmaz" "$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "Host: $RH" -H 'X-Forwarded-For: 100.1.1.1' "${L[@]}" -d '{"path":"x"}' "$B/api/files/preview")" "401"
S=$(curl -s -w '\n%{http_code}' -X POST -H 'Content-Type: text/plain' -H 'Origin: null' -d '{"secim":["a","b"]}' "$B$BASE/_kaydet")
check "seçim kaydı" "$(echo "$S" | tail -1)" "200"
check "seçim secim/ altında" "$(ls "$T/kok/Proje/docs/secim/" | grep -c '^secim-.*\.json$')" "1"
check "seçim içeriği aynen" "$(cat "$T"/kok/Proje/docs/secim/secim-*.json)" '{"secim":["a","b"]}'
check "bozuk JSON kaydedilmez" "$(curl -s -o /dev/null -w '%{http_code}' -X POST -d 'bozuk{' "$B$BASE/_kaydet")" "400"
check "geçersiz biletle kayıt yok" "$(curl -s -o /dev/null -w '%{http_code}' -X POST -d '{}' "$B/onizleme/yok/_kaydet")" "404"

kill $PID 2>/dev/null; wait $PID 2>/dev/null
rm -rf "$T"
[ $fail = 0 ] && echo "TÜMÜ GEÇTİ" || { echo "HATA VAR"; exit 1; }
