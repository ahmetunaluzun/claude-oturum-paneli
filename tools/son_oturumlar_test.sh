#!/usr/bin/env bash
# Son oturumlar toplama testi (07.12.2026, Transcripts.Recent + Collapse, app.js renderRecent).
# Aynı klasör + başlıktaki oturumlar tek satırda toplanır (eskiler "older"), en fazla 40 satır, sınır dolunca gelen eski
# kopya yine toplanır. Sunucu tarafı curl ile, arayüz (×N düğmesi, açılır liste, seçim, ?open=, kaçış, taşma)
# tools/son_oturumlar_ui_test.mjs ile başsız Chrome'da. Gerçek ~/.claude'a ve canlı panele dokunmaz: geçici klasör,
# boş portlar, test kopyası --no-window, uydurma kayıtlar (tools/son_oturumlar_ortam.py). Görüntüler: _onizleme/sonoturum_*.png.
# Kullanım: tools/son_oturumlar_test.sh [exe]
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
[ "$FREE" -lt 4 ] && { echo "Boş RAM $FREE GB (< 4 GB): tarayıcı testi başlatılmadı"; rm -rf "${T:?}"; exit 3; }
mkdir -p "$T/claude" "$T/data" "$T/tmp" "$T/chrome" _onizleme; rm -f _onizleme/sonoturum_*.png
py -3.13 tools/son_oturumlar_ortam.py "$TW\\claude" >/dev/null || { echo "ortam kurulamadı"; rm -rf "${T:?}"; exit 1; }
printf '@echo off\r\n"%%SystemRoot%%\\System32\\sort.exe" >nul\r\n' > "$T/sahte-claude.cmd"
printf '{"_test":"gece-modu-koruma quota-guard project-guard"}' > "$T/claude/settings.json"

PORT=$(freeport); DPORT=$(freeport); B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" CLAUDE_PANEL_CLAUDE_DIR="$TW\\claude" CLAUDE_PANEL_CLAUDE_EXE="$TW\\sahte-claude.cmd" \
  TMP="$TW\\tmp" TEMP="$TW\\tmp" "$EXE" --no-window >/dev/null 2>&1 &
PID=$!
TOK=""
for _ in $(seq 1 150); do
  [ -s "$T/data/panel-$PORT.token" ] && TOK=$(tr -d '\r\n' < "$T/data/panel-$PORT.token")
  [ -n "$TOK" ] && [ "$(curl -s -o /dev/null -w '%{http_code}' -m 2 "$B/api/version")" = 200 ] && break
  sleep 0.2
done
check "test kopyası açıldı" "$(curl -s -o /dev/null -w '%{http_code}' "$B/api/state")" 200

# ---- sunucu: /api/recent ----
curl -s -o "$T/recent.json" "$B/api/recent" -H "X-Panel-Token: $TOK" -H "Origin: $B"
j() { py -3.13 -c "import json,sys; d=json.load(open(sys.argv[1],encoding='utf-8')); g=lambda n: '00000000-0000-4000-8000-%012d' % n; print($1)" "$T/recent.json"; }
check "en fazla 40 satır" "$(j 'len(d)')" 40
check "ilk 5 satır: en yeni oturumlar, başlık ilk satır / ai-title" "$(j "[x['title'] for x in d[:5]]")" "['Talimat dosyasını oku ve uygula', 'Talimat dosyasını oku ve uygula', 'Başka iş', 'Panel işi', 'Başlıkta <b>kalın</b> etiket']"
check "aynı klasör + başlık: 5 eski oturum en yeni üstte (küçük harf ve sonda \\ olan klasör dahil)" "$(j "[x['sessionId'] for x in d[0]['older']] == [g(n) for n in range(4, 9)]")" True
check "eski kopyada süre ve boyut alanı var" "$(j "sorted(d[0]['older'][0].keys())")" "['sessionId', 'sizeKb', 'updatedAt']"
check "aynı başlık başka klasörde ayrı satır, eski kopyası yok" "$(j "(d[1]['cwd'], d[1]['older'])")" "('C:\\\\Demo\\\\Yayin', None)"
check "ai-title aynı, ilk mesaj farklı: toplandı" "$(j "[x['sessionId'] for x in d[3]['older']] == [g(10)]")" True
check "sınır dolduktan sonra gelen eski kopya mevcut satıra eklendi" "$(j "[x['sessionId'] for x in d[2]['older']] == [g(201)]")" True
check "41. ayrı iş ve kullanıcı mesajı olmayan oturum listede yok" "$(j "[x['title'] for x in d if x['title'] in ('Ayrı iş fazla',) or x['sessionId'] == g(12)]")" "[]"
check "bir oturum yalnız bir kez geçer" "$(j "len({x['sessionId'] for x in d} | {o['sessionId'] for x in d for o in (x['older'] or [])}) == len(d) + sum(len(x['older'] or []) for x in d)")" True

# ---- arayüz ----
"$CHROME" --headless=new --disable-gpu --hide-scrollbars --no-first-run --user-data-dir="$TW\\chrome" --remote-debugging-port="$DPORT" about:blank >/dev/null 2>&1 &
for _ in $(seq 1 50); do curl -s "http://127.0.0.1:$DPORT/json/version" >/dev/null 2>&1 && break; sleep 0.2; done
# Hata ayıklama portu gerçekten bizim açtığımız Chrome'un mu (başka oturumun tarayıcısına komut gitmesin).
check "hata ayıklama portu bizim Chrome'da" "$(pwsh -NoProfile -c "\$p=(Get-NetTCPConnection -LocalPort $DPORT -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1).OwningProcess; if (\$p -and (Get-CimInstance Win32_Process -Filter \"ProcessId=\$p\").CommandLine -like '*$TW*') { 1 } else { 0 }" | tr -d '\r')" 1
[ $fail = 0 ] && { node tools/son_oturumlar_ui_test.mjs "$DPORT" "$B/" "_onizleme/sonoturum" || fail=1; }

# ---- temizlik ----
kill $PID 2>/dev/null; wait $PID 2>/dev/null
pwsh -NoProfile -c "Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne 'pwsh.exe' -and \$_.CommandLine -like '*$TW*' } | ForEach-Object { Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }"
left=""
for _ in $(seq 1 20); do
  sleep 0.5
  left=$(pwsh -NoProfile -c "@(Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne 'pwsh.exe' -and \$_.CommandLine -like '*$TW*' }).Count" | tr -d '\r')
  [ "$left" = 0 ] && break
done
check "test süreci kalmadı" "$left" 0
rm -rf "${T:?}"
[ $fail = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
