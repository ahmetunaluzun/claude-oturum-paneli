#!/usr/bin/env bash
# Panelde yürütülen Codex ve Gemini (agy) girişi: sahte komutlar (tools/sahte_cli_giris.py); Codex cihaz kodu (renk kodlarına rağmen) durumda
# görünür, agy yetki kodu süreç girdisine ulaşır, adres seçili Chrome profilinde açılır, izinsiz sunucu açılmaz, bilinmeyen araç 404,
# belirteçsiz istek 403. Gerçek codex/agy/tarayıcıya dokunulmaz. Kullanım: tools/cli_giris_test.sh [exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"
P="$T/home/.claude"
mkdir -p "$P/sessions" "$T/data" "$T/data2"
unset CLAUDE_CONFIG_DIR
export CLAUDE_PANEL_DATA="$T/data" CLAUDE_PANEL_CLAUDE_DIR="$P"
fail=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
echo '{"claudeAiOauth":{"accessToken":"sahte","subscriptionType":"max"}}' > "$P/.credentials.json"
printf '{"_test":"gece-modu-koruma quota-guard project-guard"}' > "$P/settings.json"
printf '{"profile":{"info_cache":{"Default":{"name":"Sirket","user_name":"sirket@ornek.com"},"Profile 1":{"name":"Kisisel","user_name":"kisi@ornek.org"}}}}' > "$T/chrome-state.json"
export CLAUDE_PANEL_CHROME_STATE="$(cygpath -w "$T/chrome-state.json")" CLAUDE_PANEL_HUB_OPEN_LOG="$(cygpath -w "$T/acilan.log")"
export SAHTE_CLI_ARGS_CODEX="$(cygpath -w "$T/args-codex.txt")" SAHTE_CLI_ARGS_AGY="$(cygpath -w "$T/args-agy.txt")"
export SAHTE_CLI_BEKLE="$(cygpath -w "$T/bitir")" SAHTE_CLI_KOD="$(cygpath -w "$T/kod.txt")"
printf '@echo off\r\npy -3.13 "%s" codex %%*\r\n' "$(cygpath -w "$PWD/tools/sahte_cli_giris.py")" > "$T/codex.cmd"
printf '@echo off\r\npy -3.13 "%s" agy %%*\r\n' "$(cygpath -w "$PWD/tools/sahte_cli_giris.py")" > "$T/agy.cmd"
export CLAUDE_PANEL_CODEX_EXE="$(cygpath -w "$T/codex.cmd")" CLAUDE_PANEL_AGY_EXE="$(cygpath -w "$T/agy.cmd")"
port() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()'; }
PORT=$(port); B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT "$EXE" --no-window >/dev/null 2>&1 &
PANEL=$!
PORT2=$(port); B2="http://127.0.0.1:$PORT2"
trap 'taskkill //F //FI "PID eq $PANEL" >/dev/null 2>&1; pwsh -NoProfile -c "Get-Process ClaudePanel -ErrorAction SilentlyContinue | ? { \$_.Path -like \"*bin\\Release*\" } | Stop-Process -Force" >/dev/null 2>&1; rm -rf "${T:?}"' EXIT
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && curl -s -o /dev/null "$B/api/state" && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { curl -s -o "$T/resp" -w '%{http_code}' -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d "$2"; }
alan() { post /api/hub/cli-login/status "{\"tool\":\"$1\"}" >/dev/null; py -3.13 -c "import json,sys;print(json.load(open(sys.argv[1])).get(sys.argv[2]))" "$(cygpath -w "$T/resp")" "$2"; }
bekle_adres() { for _ in $(seq 1 60); do [ -s "$T/acilan.log" ] && return; sleep 0.25; done; }

check "kişisel Chrome profili seçildi" "$(post /api/hub/chrome-profile '{"dir":"Profile 1"}')" 200

# ---- Codex ----
check "codex: giriş başladı" "$(post /api/hub/cli-login/start '{"tool":"codex"}')" 200
bekle_adres
check "codex: adres Profile 1'de açıldı" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f1)" "Profile 1"
check "codex: renk kodlu adres temiz açıldı" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f2)" "https://auth.openai.com/codex/device"
check "codex: cihaz girişiyle çağrıldı" "$(cat "$T/args-codex.txt")" "login --device-auth"
check "codex: cihaz kodu durumda (renk kodsuz)" "$(alan codex code)" "AB12-CD345"
check "codex: bitmeden durum running" "$(alan codex state)" running
touch "$T/bitir"
for _ in $(seq 1 40); do [ "$(alan codex state)" = done ] && break; sleep 0.25; done
check "codex: süreç bitince done" "$(alan codex state)" done

# ---- Gemini (agy) ----
: > "$T/acilan.log"
check "gemini: giriş başladı" "$(post /api/hub/cli-login/start '{"tool":"gemini"}')" 200
bekle_adres
check "gemini: adres Profile 1'de açıldı" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f1)" "Profile 1"
check "gemini: google adresi açıldı" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f2 | cut -c1-33)" "https://accounts.google.com/o/oau"
check "gemini: tarayıcısız modda çağrıldı" "$(cat "$T/args-agy.txt")" "login --no-browser"
check "gemini: boş kod reddedilir" "$(post /api/hub/cli-login/code '{"tool":"gemini","code":"  "}')" 400
check "gemini: satır sonlu kod reddedilir" "$(post /api/hub/cli-login/code '{"tool":"gemini","code":"a\nb"}')" 400
check "gemini: kod yazıldı" "$(post /api/hub/cli-login/code '{"tool":"gemini","code":"4/0Abc-xyz"}')" 200
for _ in $(seq 1 40); do [ "$(alan gemini state)" = done ] && break; sleep 0.25; done
check "gemini: kod süreç girdisine ulaştı" "$(cat "$T/kod.txt" 2>/dev/null)" "4/0Abc-xyz"
check "gemini: bitince done" "$(alan gemini state)" done

# ---- iptal, bilinmeyen araç, yetki ----
rm -f "$T/bitir"
post /api/hub/cli-login/start '{"tool":"codex"}' >/dev/null; sleep 1
check "iptal" "$(post /api/hub/cli-login/cancel '{"tool":"codex"}')" 200
check "iptalden sonra çalışmıyor" "$([ "$(alan codex state)" = running ] && echo running || echo kapali)" kapali
check "bilinmeyen araç 404 (başlat)" "$(post /api/hub/cli-login/start '{"tool":"rm"}')" 404
check "bilinmeyen araç 404 (durum)" "$(post /api/hub/cli-login/status '{"tool":"rm"}')" 404
check "belirteçsiz başlat 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hub/cli-login/start" -H "Origin: $B" -H "Content-Type: application/json" -d '{"tool":"codex"}')" 403
check "belirteçsiz kod 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hub/cli-login/code" -H "Origin: $B" -H "Content-Type: application/json" -d '{"tool":"gemini","code":"x"}')" 403

# izinsiz sunucu: ortam süreç başında okunduğu için ikinci panel örneği
: > "$T/acilan.log"
SAHTE_CLI_ADRES="https://kotu.example.net/device" CLAUDE_PANEL_DATA="$T/data2" CLAUDE_PANEL_PORT=$PORT2 "$EXE" --no-window >/dev/null 2>&1 &
for _ in $(seq 1 50); do [ -f "$T/data2/panel-$PORT2.token" ] && curl -s -o /dev/null "$B2/api/state" && break; sleep 0.2; done
TOK2=$(cat "$T/data2/panel-$PORT2.token")
curl -s -o /dev/null -X POST "$B2/api/hub/cli-login/start" -H "X-Panel-Token: $TOK2" -H "Origin: $B2" -H "Content-Type: application/json" -d '{"tool":"codex"}'
sleep 3
check "izinsiz sunucu adresi açılmaz" "$(wc -c < "$T/acilan.log" | tr -d ' ')" 0
curl -s -o /dev/null -X POST "$B2/api/hub/cli-login/cancel" -H "X-Panel-Token: $TOK2" -H "Origin: $B2" -H "Content-Type: application/json" -d '{"tool":"codex"}'
pwsh -NoProfile -c "Get-Process ClaudePanel -ErrorAction SilentlyContinue | ? { \$_.Path -like '*bin\\Release*' } | Stop-Process -Force" >/dev/null 2>&1
[ "$fail" = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
