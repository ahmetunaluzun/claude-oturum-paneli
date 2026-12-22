#!/usr/bin/env bash
# Gemini (agy) hesap değiştirme uçtan uca: /api/workers/gemini/account switch / add / forget.
# Gerçek "gemini:antigravity" kimliğine dokunmaz: CLAUDE_PANEL_AGY_CRED ile claudepanel-test:<rastgele> hedefi kullanılır.
# Kullanım: bash tools/gemini_hesap_test.sh [ClaudePanel.exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"; TW=$(cygpath -w "$T")
freeport() { pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()' | tr -d '\r'; }
K() { py -3.13 -I tools/sahte_agy_kimlik.py "$@" | tr -d '\r'; }
FAIL=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen \"$3\", gelen \"$2\")"; FAIL=1; fi; }

H="claudepanel-test:agy-$RANDOM$RANDOM"
K sil "$H"
K yaz "$H" "sirket@ornek.com"
printf '@echo off\r\nif "%%1"=="usage" (type "%%~dp0usage.json" & exit /b)\r\necho 0.1.7\r\n' > "$T/agy.cmd"
echo '{}' > "$T/usage.json"
mkdir -p "$T/data" "$T/claude" "$T/tmp"

PORT=$(freeport); B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_AGY_CRED="$H" CLAUDE_PANEL_GEMINI_EXE="$TW\\agy.cmd" CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" \
  CLAUDE_PANEL_CLAUDE_DIR="$TW\\claude" TMP="$TW\\tmp" TEMP="$TW\\tmp" "$EXE" --no-window >/dev/null 2>&1 &
for _ in $(seq 1 60); do curl -s -o /dev/null "$B/api/ping" && [ -f "$T/data/panel-$PORT.token" ] && break; sleep 0.25; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { curl -s -X POST "$B/api/workers/gemini/account" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d "$1"; }
code() { curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/workers/gemini/account" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d "$1"; }
field() { py -3.13 -I -c "import json,sys; d=json.load(sys.stdin)['gemini']; print(json.dumps([d['account'], d['accounts'], d['accountSwitch']]))"; }

check "açılış: etkin hesap şirket, hesap değiştirme açık" "$(curl -s "$B/api/workers" | field)" '["sirket@ornek.com", ["sirket@ornek.com"], true]'
check "Başka hesap ekle: etkin kimlik silinir, şirket yuvaya kaydedilir" "$(post '{"action":"add"}' | field)" '[null, ["sirket@ornek.com"], true]'
check "gerçek kasada etkin hedef boş" "$(K oku "$H")" "yok"
K yaz "$H" "kisisel@ornek.com"   # kullanıcı terminalde agy ile kişisel hesaba giriş yaptı
check "yeni giriş görünür, iki hesap" "$(curl -s "$B/api/workers" | field)" '["kisisel@ornek.com", ["kisisel@ornek.com", "sirket@ornek.com"], true]'
check "şirket hesabına geç" "$(post '{"action":"switch","email":"sirket@ornek.com"}' | field)" '["sirket@ornek.com", ["kisisel@ornek.com", "sirket@ornek.com"], true]'
check "kasada etkin hedef şirket" "$(K oku "$H")" "sirket@ornek.com"
check "kişisele geri dön (geçişten önce kaydedilmişti)" "$(post '{"action":"switch","email":"kisisel@ornek.com"}' | field)" '["kisisel@ornek.com", ["kisisel@ornek.com", "sirket@ornek.com"], true]'
# Kota bitince panel öbür hesaba KAYMAZ (0.51.0): hesabı iş veren betik projeye göre seçer.
echo '{"command":{"data":{"groups":[{"name":"G","buckets":[{"name":"Haftalık","window":"weekly","remaining_fraction":0,"reset_time":"2099-01-01T00:00:00Z"}]}]}}}' > "$T/usage.json"
# Anahtar açık olmalı: kapalıyken eski otomatik geçiş de çalışmazdı, test hatayı yakalamazdı.
check "Gemini işçisi açıldı" "$(curl -s -X POST "$B/api/workers" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d '{"id":"gemini","enabled":true}' | py -3.13 -I -c "import json,sys; print(json.load(sys.stdin)['gemini']['enabled'])" | tr -d '\r')" "True"
R="$(post '{"action":"switch","email":"kisisel@ornek.com"}')"
check "kota bitti olarak okundu" "$(echo "$R" | py -3.13 -I -c "import json,sys; print(json.load(sys.stdin)['gemini']['quota'][0]['remaining'])" | tr -d '\r')" "0"
check "kotası biten hesap etkin kalır" "$(echo "$R" | field)" '["kisisel@ornek.com", ["kisisel@ornek.com", "sirket@ornek.com"], true]'
check "kasada da etkin hedef değişmedi" "$(K oku "$H")" "kisisel@ornek.com"
echo '{}' > "$T/usage.json"
check "etkin hesap unutulamaz" "$(code '{"action":"forget","email":"kisisel@ornek.com"}')" "400"
check "kayıtlı olmayan hesaba geçilemez" "$(code '{"action":"switch","email":"yok@ornek.com"}')" "400"
check "'|' içeren e-posta reddedilir" "$(code '{"action":"switch","email":"a|b"}')" "400"
check "etkin olmayan hesap unutulur" "$(post '{"action":"forget","email":"sirket@ornek.com"}' | field)" '["kisisel@ornek.com", ["kisisel@ornek.com"], true]'
check "token'sız istek 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/workers/gemini/account" -H "Content-Type: application/json" -d '{"action":"add"}')" "403"
check "API yanıtında token yok" "$(curl -s "$B/api/workers" | grep -c sahte)" "0"

curl -s -o /dev/null -X POST "$B/api/quit?force=1" -H "X-Panel-Token: $TOK" -H "Origin: $B"
for _ in $(seq 1 40); do curl -s -o /dev/null "$B/api/ping" || break; sleep 0.25; done
K sil "$H"
check "test kimlikleri temizlendi" "$(K say "$H")" "0"
rm -rf "${T:?}"
[ $FAIL = 0 ] && echo "TÜMÜ GEÇTİ" || { echo "HATA VAR"; exit 1; }
