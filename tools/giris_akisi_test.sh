#!/usr/bin/env bash
# Panelde yürütülen Claude girişi (LoginFlow): terminal açılmadan `claude auth login` çıktısındaki adres hesabın Chrome profilinde açılır,
# kod kutusu süreç girdisine yazar, izinsiz sunucu açılmaz, belirteçsiz istek 403. Sahte giriş betiği (tools/sahte_giris.py), uydurma
# Chrome profilleri; gerçek ~/.claude'a, canlı panele ve tarayıcıya dokunulmaz. Kullanım: tools/giris_akisi_test.sh [exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"
P="$T/home/.claude"
mkdir -p "$P/sessions" "$T/data" "$T/data2" "$T/home/.claude-is"
unset CLAUDE_CONFIG_DIR
export CLAUDE_PANEL_DATA="$T/data" CLAUDE_PANEL_CLAUDE_DIR="$P"
fail=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
echo '{"claudeAiOauth":{"accessToken":"sahte","subscriptionType":"max"}}' > "$P/.credentials.json"
printf '{"_test":"gece-modu-koruma quota-guard project-guard"}' > "$P/settings.json"
echo '{"oauthAccount":{"emailAddress":"kisi@ornek.org"}}' > "$T/home/.claude.json"
echo '{"claudeAiOauth":{"accessToken":"sahte"}}' > "$T/home/.claude-is/.credentials.json"
echo '{"oauthAccount":{"emailAddress":"sirket@ornek.com","organizationName":"Sirket AS"}}' > "$T/home/.claude-is/.claude.json"
printf '{"profile":{"info_cache":{"Default":{"name":"Sirket","user_name":"sirket@ornek.com"},"Profile 1":{"name":"Kisisel","user_name":"kisi@ornek.org"}}}}' > "$T/chrome-state.json"
export CLAUDE_PANEL_CHROME_STATE="$(cygpath -w "$T/chrome-state.json")" CLAUDE_PANEL_HUB_OPEN_LOG="$(cygpath -w "$T/acilan.log")"
export SAHTE_GIRIS_KOD="$(cygpath -w "$T/kod.txt")"
printf '@echo off\r\npy -3.13 "%s"\r\n' "$(cygpath -w "$PWD/tools/sahte_giris.py")" > "$T/giris.cmd"
export CLAUDE_PANEL_LOGIN_EXE="$(cygpath -w "$T/giris.cmd")"
port() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()'; }
PORT=$(port); B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT "$EXE" --no-window >/dev/null 2>&1 &
PANEL=$!
PORT2=$(port); B2="http://127.0.0.1:$PORT2"
trap 'taskkill //F //FI "PID eq $PANEL" >/dev/null 2>&1; pwsh -NoProfile -c "Get-Process ClaudePanel -ErrorAction SilentlyContinue | ? { \$_.Path -like \"*bin\\Release*\" } | Stop-Process -Force" >/dev/null 2>&1; rm -rf "${T:?}"' EXIT
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && curl -s -o /dev/null "$B/api/state" && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { curl -s -o "$T/resp" -w '%{http_code}' -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d "$2"; }
durum() { post /api/hub/account/login-status "{\"id\":\"$1\"}" >/dev/null; sed 's/.*"state":"\([^"]*\)".*/\1/' "$T/resp"; }
bekle_adres() { for _ in $(seq 1 60); do [ -s "$T/acilan.log" ] && return; sleep 0.25; done; }
ID_K=$(curl -s "$B/api/hub" | py -3.13 -c "import json,sys;print([x['id'] for x in json.load(sys.stdin)['accounts'] if x['id']!='.claude-is'][0])")

check "kişisel hesap: giriş başladı" "$(post /api/hub/account/login "{\"id\":\"$ID_K\"}")" 200
bekle_adres
check "kişisel hesap: adres Profile 1'de açıldı" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f1)" "Profile 1"
check "açılan adres claude.ai" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f2 | cut -c1-33)" "https://claude.ai/oauth/authorize"
check "durum: çalışıyor" "$(durum "$ID_K")" running
check "boş kod reddedilir" "$(post /api/hub/account/login-code "{\"id\":\"$ID_K\",\"code\":\"  \"}")" 400
check "satır sonlu kod reddedilir" "$(post /api/hub/account/login-code "{\"id\":\"$ID_K\",\"code\":\"a\\nb\"}")" 400
check "kod yazıldı" "$(post /api/hub/account/login-code "{\"id\":\"$ID_K\",\"code\":\"abc123#xyz\"}")" 200
for _ in $(seq 1 40); do [ "$(durum "$ID_K")" = done ] && break; sleep 0.25; done
check "kod süreç girdisine ulaştı" "$(cat "$T/kod.txt" 2>/dev/null)" "abc123#xyz"
check "süreç bitince durum: done" "$(durum "$ID_K")" done
check "biten akışa kod yazılamaz" "$(post /api/hub/account/login-code "{\"id\":\"$ID_K\",\"code\":\"x\"}")" 400

: > "$T/acilan.log"
check "şirket hesabı: giriş başladı" "$(post /api/hub/account/login '{"id":".claude-is"}')" 200
bekle_adres
check "şirket hesabı: adres Default profilde açıldı" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f1)" "Default"
check "iptal" "$(post /api/hub/account/login-cancel '{"id":".claude-is"}')" 200
check "iptalden sonra çalışmıyor" "$([ "$(durum .claude-is)" = running ] && echo running || echo kapali)" kapali

# izinsiz sunucu: ortam değişkeni süreç başında okunduğu için ikinci bir panel örneğiyle denenir
: > "$T/acilan.log"
SAHTE_GIRIS_ADRES="https://kotu.example.net/oauth" CLAUDE_PANEL_DATA="$T/data2" CLAUDE_PANEL_PORT=$PORT2 "$EXE" --no-window >/dev/null 2>&1 &
for _ in $(seq 1 50); do [ -f "$T/data2/panel-$PORT2.token" ] && curl -s -o /dev/null "$B2/api/state" && break; sleep 0.2; done
TOK2=$(cat "$T/data2/panel-$PORT2.token")
curl -s -o /dev/null -X POST "$B2/api/hub/account/login" -H "X-Panel-Token: $TOK2" -H "Origin: $B2" -H "Content-Type: application/json" -d "{\"id\":\"$ID_K\"}"
sleep 3
check "izinsiz sunucu adresi tarayıcıda açılmaz" "$(wc -c < "$T/acilan.log" | tr -d ' ')" 0
curl -s -o /dev/null -X POST "$B2/api/hub/account/login-cancel" -H "X-Panel-Token: $TOK2" -H "Origin: $B2" -H "Content-Type: application/json" -d "{\"id\":\"$ID_K\"}"

check "belirteçsiz giriş isteği 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hub/account/login" -H "Origin: $B" -H "Content-Type: application/json" -d "{\"id\":\"$ID_K\"}")" 403
check "belirteçsiz kod isteği 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hub/account/login-code" -H "Origin: $B" -H "Content-Type: application/json" -d "{\"id\":\"$ID_K\",\"code\":\"x\"}")" 403
check "bilinmeyen hesap 404" "$(post /api/hub/account/login '{"id":"yok-hesap"}')" 404
pwsh -NoProfile -c "Get-Process ClaudePanel -ErrorAction SilentlyContinue | ? { \$_.Path -like '*bin\\Release*' } | Stop-Process -Force" >/dev/null 2>&1
[ "$fail" = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
