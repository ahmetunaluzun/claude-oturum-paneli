#!/usr/bin/env bash
# Panelde yürütülen GitHub girişi: sahte `gh auth login --web` (tools/sahte_gh_giris.py); tek seferlik kod durum ucunda görünür,
# adres kişisel Chrome profilinde açılır, izinsiz sunucu açılmaz, belirteçsiz istek 403. Gerçek gh/tarayıcıya dokunulmaz.
# Kullanım: tools/gh_giris_test.sh [exe]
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
export SAHTE_GH_ARGS="$(cygpath -w "$T/args.txt")" SAHTE_GH_BEKLE="$(cygpath -w "$T/bitir")"
printf '@echo off\r\npy -3.13 "%s" %%*\r\n' "$(cygpath -w "$PWD/tools/sahte_gh_giris.py")" > "$T/gh.cmd"
export CLAUDE_PANEL_GH_EXE="$(cygpath -w "$T/gh.cmd")"
port() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()'; }
PORT=$(port); B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT "$EXE" --no-window >/dev/null 2>&1 &
PANEL=$!
PORT2=$(port); B2="http://127.0.0.1:$PORT2"
trap 'taskkill //F //FI "PID eq $PANEL" >/dev/null 2>&1; pwsh -NoProfile -c "Get-Process ClaudePanel -ErrorAction SilentlyContinue | ? { \$_.Path -like \"*bin\\Release*\" } | Stop-Process -Force" >/dev/null 2>&1; rm -rf "${T:?}"' EXIT
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && curl -s -o /dev/null "$B/api/state" && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { curl -s -o "$T/resp" -w '%{http_code}' -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d '{}'; }
alan() { post /api/hub/github/login-status >/dev/null; py -3.13 -c "import json,sys;print(json.load(open(sys.argv[1])).get(sys.argv[2]))" "$(cygpath -w "$T/resp")" "$1"; }
bekle_adres() { for _ in $(seq 1 60); do [ -s "$T/acilan.log" ] && return; sleep 0.25; done; }

post_json() { curl -s -o /dev/null -w "%{http_code}" -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d "$2"; }
check "kişisel Chrome profili seçildi" "$(post_json /api/hub/chrome-profile '{"dir":"Profile 1"}')" 200
check "giriş başladı" "$(post /api/hub/github/login)" 200
bekle_adres
check "adres kişisel profilde (Profile 1) açıldı" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f1)" "Profile 1"
check "açılan adres github.com cihaz sayfası" "$(head -1 "$T/acilan.log" | tr -d '\r' | cut -f2)" "https://github.com/login/device"
check "gh web akışıyla çağrıldı" "$(cat "$T/args.txt")" "auth login --web --hostname github.com --git-protocol https"
check "durum: çalışıyor" "$(alan state)" running
check "tek seferlik kod durumda görünür" "$(alan code)" "WXYZ-1234"
touch "$T/bitir"
for _ in $(seq 1 40); do [ "$(alan state)" = done ] && break; sleep 0.25; done
check "süreç bitince durum: done" "$(alan state)" done

rm -f "$T/bitir"; : > "$T/acilan.log"
post /api/hub/github/login >/dev/null; sleep 1
check "iptal" "$(post /api/hub/github/login-cancel)" 200
check "iptalden sonra çalışmıyor" "$([ "$(alan state)" = running ] && echo running || echo kapali)" kapali

# izinsiz sunucu: ortam süreç başında okunduğu için ikinci panel örneği
: > "$T/acilan.log"
SAHTE_GH_ADRES="https://kotu.example.net/device" CLAUDE_PANEL_DATA="$T/data2" CLAUDE_PANEL_PORT=$PORT2 "$EXE" --no-window >/dev/null 2>&1 &
for _ in $(seq 1 50); do [ -f "$T/data2/panel-$PORT2.token" ] && curl -s -o /dev/null "$B2/api/state" && break; sleep 0.2; done
TOK2=$(cat "$T/data2/panel-$PORT2.token")
curl -s -o /dev/null -X POST "$B2/api/hub/github/login" -H "X-Panel-Token: $TOK2" -H "Origin: $B2" -H "Content-Type: application/json" -d '{}'
sleep 3
check "izinsiz sunucu adresi açılmaz" "$(wc -c < "$T/acilan.log" | tr -d ' ')" 0
curl -s -o /dev/null -X POST "$B2/api/hub/github/login-cancel" -H "X-Panel-Token: $TOK2" -H "Origin: $B2" -H "Content-Type: application/json" -d '{}'

check "belirteçsiz giriş 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hub/github/login" -H "Origin: $B" -H "Content-Type: application/json" -d '{}')" 403
check "belirteçsiz durum 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hub/github/login-status" -H "Origin: $B" -H "Content-Type: application/json" -d '{}')" 403
pwsh -NoProfile -c "Get-Process ClaudePanel -ErrorAction SilentlyContinue | ? { \$_.Path -like '*bin\\Release*' } | Stop-Process -Force" >/dev/null 2>&1
[ "$fail" = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
