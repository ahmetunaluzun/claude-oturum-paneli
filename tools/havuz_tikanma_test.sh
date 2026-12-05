#!/usr/bin/env bash
# İş parçacığı havuzu tıkanma testi (0.32.0): panel oturumunun stdout/stderr borusu havuz iş parçacığını tutmamalı.
# Eskiden her oturum iki ReadLineAsync döngüsü açıyordu; anonim boru eşzamansız okunamadığı için her döngü bir havuz
# iş parçacığını kalıcı tutuyordu (dotnet-dump: AsyncOverSyncWithIoCancellation → ReadFile). Birkaç oturumda havuz
# tükeniyor, /api/version bile 8 sn bekliyordu (telefon ve panel "donuyor").
# Gerçek claude ÇALIŞMAZ: sahte betik stdin'i okuyup açık kalır. Test kopyası --no-window, boş portta.
# Kullanım: tools/havuz_tikanma_test.sh [exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"; TW=$(cygpath -w "$T")
mkdir -p "$T/claude" "$T/data" "$T/tmp"
fail=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
freeport() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()'; }
printf '@echo off\r\n"%%SystemRoot%%\\System32\\sort.exe" >nul\r\n' > "$T/sahte-claude.cmd"
printf '{"_test":"gece-modu-koruma quota-guard project-guard"}' > "$T/claude/settings.json"
N=12
for i in $(seq 1 $N); do mkdir -p "$T/p/proje$i"; done

PORT=$(freeport); B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" CLAUDE_PANEL_CLAUDE_DIR="$TW\\claude" CLAUDE_PANEL_CLAUDE_EXE="$TW\\sahte-claude.cmd" \
  TMP="$TW\\tmp" TEMP="$TW\\tmp" "$EXE" --no-window >/dev/null 2>&1 &
PID=$!; WP=$(cat /proc/$PID/winpid 2>/dev/null)
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { local f="$T/govde.$BASHPID.json"; printf '%s' "$2" > "$f"; curl -s -m 20 -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" --data-binary @"$f"; }
hosted() { curl -s "$B/api/state" | py -3.13 -c "import json,sys;print(len(json.load(sys.stdin)['hosted']))"; }

# ---- N oturum aç (her biri ayrı proje: çakışma sorusu çıkmaz) ----
for i in $(seq 1 $N); do
  CWD=$(cygpath -w "$T/p/proje$i" | sed 's/\\/\\\\/g')
  post /api/hosted "{\"cwd\":\"$CWD\",\"prompt\":\"g$i\"}" >/dev/null
done
check "$N oturum açık" "$(hosted)" $N

# ---- 6 sn boyunca /api/version 1 sn'de yanıt vermeli (havuz tıkanırsa tüm istekler birlikte bekler) ----
slow=0; tot=0
for _ in $(seq 1 20); do
  tot=$((tot+1)); curl -s -o /dev/null -m 1 "$B/api/version" || slow=$((slow+1)); sleep 0.3
done
check "oturumlar açıkken /api/version gecikmesiz ($tot istekte zaman aşımı)" "$slow" 0

# ---- temizlik ----
for k in $(curl -s "$B/api/state" | grep -o '"key":"[0-9a-f]*"' | cut -d'"' -f4); do post "/api/hosted/$k/stop" "" >/dev/null; done
check "oturumlar kapatıldı" "$(hosted)" 0
kill $PID 2>/dev/null; [ -n "$WP" ] && taskkill //PID $WP //T //F >/dev/null 2>&1; wait $PID 2>/dev/null
sleep 1
check "sahte süreç kalmadı" "$(pwsh -NoProfile -c "@(Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne 'pwsh.exe' -and \$_.CommandLine -like '*$TW*' }).Count" | tr -d '\r')" 0
rm -rf "${T:?}"
[ $fail = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
