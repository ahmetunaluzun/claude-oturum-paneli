#!/usr/bin/env bash
# Takip 4. aşama (Zamanlanmış işler) tarayıcı testi: ortamı kurar, tools/takip4_ui_test.mjs'i başsız Chrome'da koşturur (ayrıntı o dosyada).
# Gerçek ~/.claude'a ve canlı panele dokunmaz: geçici klasör, boş portlar, test kopyası --no-window, sahte claude
# (tools/sahte_claude.py), sahte zamanlayıcı ve uydurma kaynaklar (tools/takip4_ortam.py). Görüntüler: _onizleme/takip4_*.png.
# Kullanım: tools/takip4_ui_test.sh [exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
CHROME="/c/Program Files/Google/Chrome/Application/chrome.exe"
T="$(mktemp -d)"; TW=$(cygpath -w "$T")
fail=0
export PYTHONUTF8=1
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
freeport() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()' | tr -d '\r'; }
FREE=$(pwsh -NoProfile -c '[math]::Floor((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB)' | tr -d '\r')
[ "$FREE" -lt 4 ] && { echo "Boş RAM $FREE GB (< 4 GB): tarayıcı testi başlatılmadı"; rm -rf "$T"; exit 3; }
tools/takip_ortam.sh "$T" && py -3.13 tools/takip4_ortam.py "$TW" || { echo "ortam kurulamadı"; rm -rf "$T"; exit 1; }
G=(git -c user.name=Demo -c user.email=demo@example.invalid -c core.autocrlf=false -c commit.gpgsign=false)
printf '@echo off\r\npy -3.13 "%s"\r\n' "$(cygpath -w "$PWD/tools/sahte_claude.py")" > "$T/sahte-claude.cmd"
printf '{"_test":"gece-modu-koruma quota-guard project-guard"}' > "$T/claude/settings.json"
mkdir -p "$T/chrome" _onizleme; rm -f _onizleme/takip4_*.png

PORT=$(freeport); DPORT=$(freeport)
CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" CLAUDE_PANEL_CLAUDE_DIR="$TW\\claude" CLAUDE_PANEL_CLAUDE_EXE="$TW\\sahte-claude.cmd" \
  CLAUDE_PANEL_TASKS_FILE="$TW\\gorevler.json" SAHTE_CLAUDE_LOG="$TW\\sahte.log" SAHTE_CLAUDE_KAYIT="$TW\\claude\\projects\\sahte-oturum" TMP="$TW\\tmp" TEMP="$TW\\tmp" "$EXE" --no-window >/dev/null 2>&1 &
PID=$!
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && break; sleep 0.2; done
check "test kopyası açıldı" "$(curl -s -o /dev/null -w '%{http_code}' "http://127.0.0.1:$PORT/api/state")" 200
check "canlı oturum listesi boş (gerçek ~/.claude okunmuyor)" "$(curl -s "http://127.0.0.1:$PORT/api/state" | grep -c '"sessions":\[\]')" 1
"$CHROME" --headless=new --disable-gpu --hide-scrollbars --no-first-run --user-data-dir="$TW\\chrome" --remote-debugging-port="$DPORT" about:blank >/dev/null 2>&1 &
for _ in $(seq 1 50); do curl -s "http://127.0.0.1:$DPORT/json/version" >/dev/null 2>&1 && break; sleep 0.2; done
# Hata ayıklama portu gerçekten bizim açtığımız Chrome'un mu (başka oturumun tarayıcısına komut gitmesin).
check "hata ayıklama portu bizim Chrome'da" "$(pwsh -NoProfile -c "\$p=(Get-NetTCPConnection -LocalPort $DPORT -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1).OwningProcess; if (\$p -and (Get-CimInstance Win32_Process -Filter \"ProcessId=\$p\").CommandLine -like '*$TW*') { 1 } else { 0 }" | tr -d '\r')" 1

if [ $fail = 0 ]; then
  node tools/takip4_ui_test.mjs "$DPORT" "http://127.0.0.1:$PORT/" "_onizleme/takip4" "$TW" 'C:\Projeler' || fail=1
  check "Durdur: oturuma tek durdurma mesajı gitti" "$(grep '^MESAJ' "$T/sahte.log" | grep -c 'CronDelete')" 1
  check "sahte zamanlayıcıda yalnız onaylanan görev kapandı" "$(py -3.13 -c "import json,sys;print([t['name'] for t in json.load(open(sys.argv[1],encoding='utf-8')) if not t['enabled']])" "$TW\\gorevler.json")" "['Demo Yedek', 'Kapalı Görev']"
fi

# ---- temizlik ----
TOK=$(cat "$T/data/panel-$PORT.token" 2>/dev/null)
for k in $(curl -s "http://127.0.0.1:$PORT/api/state" | grep -o '"key":"[0-9a-f]*"' | cut -d'"' -f4); do
  curl -s -o /dev/null -X POST "http://127.0.0.1:$PORT/api/hosted/$k/stop" -H "X-Panel-Token: $TOK" -H "Origin: http://127.0.0.1:$PORT"; done
kill $PID 2>/dev/null; wait $PID 2>/dev/null
pwsh -NoProfile -c "Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne 'pwsh.exe' -and \$_.CommandLine -like '*$TW*' } | ForEach-Object { Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }"
# 07.12.2026: Chrome'un alt süreçleri 1 sn'de kapanmayabiliyor (6 süreç sayıldı, birkaç sn sonra yoktu); 10 sn'ye kadar beklenir.
left=""
for _ in $(seq 1 20); do
  sleep 0.5
  left=$(pwsh -NoProfile -c "@(Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne 'pwsh.exe' -and (\$_.CommandLine -like '*$TW*' -or \$_.CommandLine -like '*sahte_claude.py*') }).Count" | tr -d '\r')
  [ "$left" = 0 ] && break
done
check "test süreci kalmadı" "$left" 0
rm -rf "$T"
[ $fail = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
