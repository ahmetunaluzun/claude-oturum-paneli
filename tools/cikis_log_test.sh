#!/usr/bin/env bash
# Açılış/kapanış log testi (ExitLog.cs, Program.cs /api/quit, Platform/Windows/Tray.cs).
# 05.12.2026'da panel iz bırakmadan kapandı; artık açılış ve kapanış nedeniyle logs\remote-*.log'a yazılır.
# Denetimler: açılış satırı sürümle, anahtarsız /api/quit reddedilir ve kapanış yazmaz, anahtarlı /api/quit
# "Panel kapanıyor: /api/quit (bilgisayar)" yazar (bir kez), zorla öldürülen süreç kapanış satırı bırakmaz.
# Gerçek claude ve gerçek panel kullanılmaz. Test kopyası --no-window, boş portta, geçici veri klasöründe.
# Kullanım: tools/cikis_log_test.sh [exe]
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
VER=$(grep -o '<Version>[^<]*' src/ClaudePanel/ClaudePanel.csproj | cut -d'>' -f2)

start_panel() {
  PORT=$(freeport); B="http://127.0.0.1:$PORT"
  CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" CLAUDE_PANEL_CLAUDE_DIR="$TW\\claude" CLAUDE_PANEL_CLAUDE_EXE="$TW\\sahte-claude.cmd" \
    TMP="$TW\\tmp" TEMP="$TW\\tmp" "$EXE" --no-window >/dev/null 2>&1 &
  PID=$!; WP=""
  for _ in $(seq 1 25); do WP=$(cat /proc/$PID/winpid 2>/dev/null); [ -n "$WP" ] && break; sleep 0.2; done
  # 07.12.2026: derlemeden sonraki ilk koşu bir kez kaldı. Yeni exe'nin ilk açılışı (Defender taraması) 10 sn'yi aşabiliyor,
  # WriteAllText dosyayı önce boş açıyor. Token dolu ve /api/version yanıt verene kadar 30 sn beklenir; hazırlık ayrı denetimdir.
  TOK=""; local ready=hayır
  for _ in $(seq 1 150); do
    [ -s "$T/data/panel-$PORT.token" ] && TOK=$(tr -d '\r\n' < "$T/data/panel-$PORT.token")
    [ -n "$TOK" ] && [ "$(curl -s -o /dev/null -w '%{http_code}' -m 2 "$B/api/version")" = 200 ] && { ready=evet; break; }
    sleep 0.2
  done
  check "panel hazır (token + /api/version)" "$ready" evet
}
logs() { cat "$T"/data/logs/remote-*.log 2>/dev/null; }
count() { logs | grep -F "[pid $WP]" | grep -cF "$1"; }
alive() { [ -n "$WP" ] && tasklist //FI "PID eq $WP" 2>/dev/null | grep -q ClaudePanel && echo evet || echo hayır; }

# ---- 1. açılış satırı + anahtarlı kapanış ----
start_panel
check "açılış satırı sürümle yazıldı" "$(count "Panel açıldı: sürüm $VER")" 1
code=$(curl -s -o /dev/null -w '%{http_code}' -m 10 -X POST "$B/api/quit" -H "Origin: $B")
check "anahtarsız /api/quit reddedildi" "$code" 403
check "reddedilen istek kapanış yazmadı" "$(count "Panel kapanıyor")" 0
check "reddedilen istekten sonra panel açık" "$(alive)" evet
code=$(curl -s -o /dev/null -w '%{http_code}' -m 10 -X POST "$B/api/quit" -H "X-Panel-Token: $TOK" -H "Origin: $B")
check "anahtarlı /api/quit kabul edildi" "$code" 200
for _ in $(seq 1 50); do [ "$(alive)" = hayır ] && break; sleep 0.2; done
check "panel kapandı" "$(alive)" hayır
check "kapanış nedeniyle yazıldı" "$(count "Panel kapanıyor: /api/quit (bilgisayar)")" 1
check "kapanış satırı bir kez" "$(count "Panel kapanıyor")" 1
wait $PID 2>/dev/null

# ---- 2. zorla öldürme: kapanış satırı olmaz (log'da açılış var, kapanış yok = dışarıdan öldürüldü) ----
start_panel
check "ikinci açılış satırı" "$(count "Panel açıldı")" 1
taskkill //PID "$WP" //T //F >/dev/null 2>&1; wait $PID 2>/dev/null; sleep 0.5
check "zorla öldürülen süreç kapanış yazmadı" "$(count "Panel kapanıyor")" 0

# ---- temizlik ----
sleep 1
check "sahte süreç kalmadı" "$(pwsh -NoProfile -c "@(Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne 'pwsh.exe' -and \$_.CommandLine -like '*$TW*' }).Count" | tr -d '\r')" 0
if [ $fail = 0 ]; then rm -rf "${T:?}"; else echo "--- panel log'u (klasör saklandı: $TW) ---"; logs; fi
[ $fail = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
