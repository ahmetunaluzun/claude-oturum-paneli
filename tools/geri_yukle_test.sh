#!/usr/bin/env bash
# Panel yeniden açılınca oturumları geri getirme (HostedSessions.Restore): konuşma dosyası olan oturum --resume ile sürer,
# dosyası olmayan (hiç mesaj yazılmadan kapanmış) oturum yeni açılır. 13.12.2026: bilgisayar yeniden başlayınca dosyasız
# oturum --resume ile hemen kapanıyor, kart boş "ended" olarak askıda kalıyordu.
# Gerçek ~/.claude'a ve canlı panele dokunmaz: geçici veri klasörü, boş port, sahte claude.
# Kullanım: tools/geri_yukle_test.sh [exe]   (varsayılan: Release derlemesi)
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"
P="$T/home/.claude"
mkdir -p "$P/sessions" "$P/projects/proje-var" "$T/data" "$T/proje" "$T/proje2"
unset CLAUDE_CONFIG_DIR
export CLAUDE_PANEL_DATA="$T/data" CLAUDE_PANEL_CLAUDE_DIR="$P"
fail=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
echo '{"claudeAiOauth":{"accessToken":"sahte","subscriptionType":"max"}}' > "$P/.credentials.json"
VAR=11111111-1111-4111-8111-111111111111 YOK=22222222-2222-4222-8222-222222222222
echo '{"type":"user"}' > "$P/projects/proje-var/$VAR.jsonl"
winp() { cygpath -w "$1" | sed 's/\\/\\\\/g'; }
printf '[{"SessionId":"%s","Cwd":"%s","Effort":"high","Mode":"plan"},{"SessionId":"%s","Cwd":"%s"}]' "$VAR" "$(winp "$T/proje")" "$YOK" "$(winp "$T/proje2")" > "$T/data/hosted.json"
# .cmd sahtesi satır içi JSON'u (--settings) taşıyamaz → argümanları kaydeden sahte claude.exe (tools/sahte_claude_exe)
TW=$(cygpath -w "$T")
dotnet build tools/sahte_claude_exe -c Release -o "$TW\\fake" -nologo -v q >/dev/null 2>&1 || { echo "sahte claude.exe derlenemedi"; exit 1; }
PORT=$(pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()' | tr -d '\r')
LOGF="$T/claude.log"; ARGS="$T/args.txt"; B="http://127.0.0.1:$PORT"
SAHTE_CLAUDE_ARGS="$TW\\args.txt" SAHTE_CLAUDE_PY="$(cygpath -w "$PWD/tools/sahte_claude.py")" SAHTE_CLAUDE_LOG="$TW\\claude.log" \
  CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_CLAUDE_EXE="$TW\\fake\\claude.exe" "$EXE" --no-window >/dev/null 2>&1 &
PID=$!
trap 'pwsh -NoProfile -c "Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne \"pwsh.exe\" -and \$_.CommandLine -like \"*$TW*\" } | ForEach-Object { Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }" >/dev/null 2>&1; kill $PID 2>/dev/null; sleep 0.5; rm -rf "${T:?}"' EXIT
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && curl -s -o /dev/null "$B/api/state" && break; sleep 0.2; done
for _ in $(seq 1 80); do [ "$(grep -c '^ACILIS' "$LOGF" 2>/dev/null)" = 2 ] && break; sleep 0.25; done

check "iki oturum da açıldı" "$(grep -c '^ACILIS' "$LOGF" 2>/dev/null)" 2
check "dosyası olan oturum aynı konuşmayla sürdü (--resume)" "$(tr -d "\r" < "$ARGS" | grep -cx "$VAR")" 1
check "dosyası olmayan oturum --resume ile açılmadı" "$(tr -d "\r" < "$ARGS" | grep -cx "$YOK")" 0
check "kayıtlı çaba yeniden bildirildi" "$(grep -c "AYAR.*apply_flag_settings.*high" "$LOGF")" 1
check "kayıtlı izin modu yeniden bildirildi" "$(grep -c "AYAR.*set_permission_mode.*plan" "$LOGF")" 1
sleep 1
durumlar=$(curl -s "$B/api/state" | PYTHONUTF8=1 py -3.13 -c "import json,sys;print(','.join(sorted(x.get('status') or '' for x in json.load(sys.stdin)['hosted'])))")
check "hiçbir kart askıda (ended) kalmadı" "$(case "$durumlar" in *ended*) echo var;; *) echo yok;; esac)" yok

[ $fail = 0 ] && echo "TÜM TESTLER GEÇTİ" || echo "BAZI TESTLER KALDI"
exit $fail
