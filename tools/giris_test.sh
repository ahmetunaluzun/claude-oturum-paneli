#!/usr/bin/env bash
# Hesap başına Claude girişi testi (ClaudeAuth.cs, 0.30.0): Ayarlar → Hesaplar kartı her hesabın girişini
# `claude auth status --json` ile o hesabın klasöründen okur; "Giriş yap" o klasörle `claude auth login` açar.
# Gerçek claude ÇALIŞMAZ: CLAUDE_PANEL_CLAUDE_EXE ile çağrıları loga yazan sahte .cmd verilir (testte pencere açılmaz).
# Test kopyası --no-window, boş portta, geçici klasörde dört sahte hesapla; gerçek ~/.claude'a dokunmaz.
# Kullanım: tools/giris_test.sh [exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"; TW=$(cygpath -w "$T")
H="$T/home"; P="$H/.claude"
mkdir -p "$P" "$H/.claude-is" "$H/.claude-yakin" "$H/.claude-cikis" "$T/data" "$T/tmp"
unset CLAUDE_CONFIG_DIR
fail=0
export PYTHONUTF8=1
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
freeport() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()'; }
for d in "$P" "$H/.claude-is" "$H/.claude-yakin" "$H/.claude-cikis"; do echo '{"claudeAiOauth":{"accessToken":"sahte"}}' > "$d/.credentials.json"; done
echo '{"oauthAccount":{"organizationName":"Örnek Şirket","emailAddress":"is@ornek.com"}}' > "$H/.claude-is/.claude.json"
YAKIN=$(date -u -d "+1 day" +%Y-%m-%dT%H:%M:%S.000Z)

# Sahte claude: her çağrıyı "argümanlar;CLAUDE_CONFIG_DIR" olarak loga yazar; auth status'ta klasöre göre JSON verir.
cat > "$T/sahte-claude.cmd" <<EOF
@echo off
echo %*;%CLAUDE_CONFIG_DIR%>>"%~dp0cagri.log"
if not "%1"=="auth" exit /b 0
if not "%2"=="status" exit /b 0
if "%CLAUDE_CONFIG_DIR%"=="" goto ok
echo %CLAUDE_CONFIG_DIR%| findstr /c:"claude-is" >nul && goto bitti
echo %CLAUDE_CONFIG_DIR%| findstr /c:"claude-yakin" >nul && goto yakin
echo {"loggedIn":false,"authMethod":"none"}
exit /b 1
:ok
echo {"loggedIn":true,"loginExpiresAt":"2099-01-01T00:00:00.000Z","email":"kisi@ornek.com"}
exit /b 0
:bitti
echo {"loggedIn":true,"loginExpiresAt":"2020-01-01T00:00:00.000Z","email":"is@ornek.com"}
exit /b 0
:yakin
echo {"loggedIn":true,"loginExpiresAt":"$YAKIN"}
exit /b 0
EOF
sed -i 's/$/\r/' "$T/sahte-claude.cmd"

PORT=$(freeport); B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" CLAUDE_PANEL_CLAUDE_DIR="$(cygpath -w "$P")" CLAUDE_PANEL_CLAUDE_EXE="$TW\\sahte-claude.cmd" \
  TMP="$TW\\tmp" TEMP="$TW\\tmp" "$EXE" --no-window >/dev/null 2>&1 &
PID=$!
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && curl -s -o /dev/null "$B/api/state" && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { curl -s -o "$T/yanit.json" -w '%{http_code}' -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" --data-binary "$2"; }
states() { curl -s "$B/api/hub" | py -3.13 -c "import json,sys;d=json.load(sys.stdin);print(' '.join(f\"{a['id']}={(a.get('login') or {}).get('state')}\" for a in sorted(d['accounts'],key=lambda a:a['id'])))"; }

# ---- durum arka planda okunur: ilk istekte bilinmez, birkaç saniyede gelir ----
s=""; for _ in $(seq 1 40); do s=$(states); [[ "$s" != *None* ]] && break; sleep 0.5; done
check "dört hesabın giriş durumu" "$s" ".claude=ok .claude-cikis=out .claude-is=expired .claude-yakin=soon"
check "bitiş zamanı karta gelir" "$(curl -s "$B/api/hub" | py -3.13 -c "import json,sys;print([a['login']['expiresAt'] for a in json.load(sys.stdin)['accounts'] if a['id']=='.claude-is'][0][:10])")" 2020-01-01
check "yanıtta e-posta yok" "$(curl -s "$B/api/hub" | grep -c 'ornek.com')" 0
check "durum her hesabın kendi klasöründen okundu" "$(grep -c '^auth status --json;.*claude-\(is\|yakin\|cikis\)' "$T/cagri.log")" 3
check "varsayılan hesapta CLAUDE_CONFIG_DIR verilmez" "$(grep -c '^auth status --json;$' "$T/cagri.log")" 1
n=$(grep -c '^auth status' "$T/cagri.log"); sleep 2; states >/dev/null
check "taze durum yeniden okunmaz (önbellek)" "$(grep -c '^auth status' "$T/cagri.log")" "$n"

# ---- Giriş yap ----
check "jetonsuz istek reddedilir" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/hub/account/login" -H "Content-Type: application/json" --data-binary '{"id":".claude-is"}')" 403
check "bilinmeyen hesap 404" "$(post /api/hub/account/login '{"id":".claude-yok"}')" 404
check "süresi dolan hesapta giriş açılır" "$(post /api/hub/account/login '{"id":".claude-is"}')" 200
for _ in $(seq 1 20); do grep -q '^auth login' "$T/cagri.log" && break; sleep 0.3; done
check "giriş o hesabın klasörüyle, e-posta dolu" "$(grep '^auth login' "$T/cagri.log" | head -1 | sed 's/;.*\\/;/')" "auth login --email is@ornek.com;.claude-is"
check "varsayılan hesapta giriş açılır" "$(post /api/hub/account/login '{"id":".claude"}')" 200
for _ in $(seq 1 20); do [ "$(grep -c '^auth login' "$T/cagri.log")" = 2 ] && break; sleep 0.3; done
check "varsayılan hesapta e-postasız, klasör değişkeni yok" "$(grep '^auth login' "$T/cagri.log" | sed -n 2p)" "auth login;"
grep -q "Claude girişi panelde başlatıldı: .claude-is" "$T"/data/logs/*.log && check "giriş logda" 1 1 || check "giriş logda" 0 1
grep -q "is@ornek.com" "$T"/data/logs/*.log && check "e-posta loga yazılmıyor" 0 1 || check "e-posta loga yazılmıyor" 1 1

# ---- tarayıcı: kart rozeti, metin, düğme; geniş/telefon, koyu/açık (başsız Chrome; yoksa ya da RAM azsa atlanır) ----
CHROME="/c/Program Files/Google/Chrome/Application/chrome.exe"
FREE=$(pwsh -NoProfile -c '[math]::Floor((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB)' | tr -d '\r')
if [ -x "$CHROME" ] && command -v node >/dev/null && [ "$FREE" -ge 4 ]; then
  mkdir -p _onizleme; rm -f _onizleme/giris_*.png
  DBG=$(freeport | tr -d '\r')
  "$CHROME" --headless=new --disable-gpu --hide-scrollbars --no-first-run --user-data-dir="$TW\\chrome" --remote-debugging-port=$DBG about:blank >/dev/null 2>&1 &
  for _ in $(seq 1 40); do curl -s "http://127.0.0.1:$DBG/json/version" >/dev/null && break; sleep 0.3; done
  OWN=$(pwsh -NoProfile -c "\$o=(Get-NetTCPConnection -LocalPort $DBG -State Listen | Select-Object -First 1).OwningProcess; ((Get-CimInstance Win32_Process -Filter \"ProcessId=\$o\").CommandLine -like '*$TW\\chrome*')" | tr -d '\r')
  if [ "$OWN" = "True" ]; then node tools/giris_ui_test.mjs "$DBG" "$B/" "_onizleme/giris" || fail=1
  else check "hata ayıklama portu bizim Chrome'umuzun" "$OWN" True; fi
  pwsh -NoProfile -c "for(\$i=0;\$i -lt 20;\$i++){ \$p=@(Get-CimInstance Win32_Process -Filter \"Name='chrome.exe'\" | Where-Object { \$_.CommandLine -like '*$TW\\chrome*' }); if(\$p.Count -eq 0){break}; \$p | ForEach-Object { Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 500 }"
else
  echo "ATLANDI  tarayıcı bölümü (Chrome/node yok ya da boş RAM $FREE GB < 4)"
fi

kill $PID 2>/dev/null; wait $PID 2>/dev/null
sleep 1
check "sahte süreç kalmadı" "$(pwsh -NoProfile -c "@(Get-CimInstance Win32_Process | Where-Object { \$_.Name -ne 'pwsh.exe' -and \$_.CommandLine -like '*$TW*' }).Count" | tr -d '\r')" 0
rm -rf "${T:?}"
[ $fail = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
