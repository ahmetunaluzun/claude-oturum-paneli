#!/usr/bin/env bash
# Kota dolunca duran panel oturumunun kota açılınca kendiliğinden sürmesi (QuotaResume.cs, NightMode.ResumeQuotaStopped).
# Gece modu KAPALI iken de çalışmalı. Sahte claude "KOTA-DOLDU" mesajına claude CLI'nin sınır hatasıyla yanıt verir.
# Gerçek ~/.claude'a dokunmaz: geçici sahte hesap, taze kota önbelleği (API'ye gidilmez).
# Kullanım: tools/kota_devam_test.sh [exe]   (varsayılan: Release derlemesi)
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"
P="$T/home/.claude"
mkdir -p "$P/sessions" "$T/data" "$T/proje"
unset CLAUDE_CONFIG_DIR
export CLAUDE_PANEL_DATA="$T/data" CLAUDE_PANEL_CLAUDE_DIR="$P" CLAUDE_PANEL_QUOTA_RESUME_IDLE_SEC=1
fail=0
check() { if [ "$2" = "$3" ]; then echo "GEÇTİ  $1"; else echo "KALDI  $1 (beklenen $3, gelen $2)"; fail=1; fi; }
cache() { # $1 5 saatlik kullanım, $2 haftalık kullanım
  local now reset; now=$(date +%s); reset=$(date -u -d "@$((now + 3600))" +%Y-%m-%dT%H:%M:%S+00:00)
  printf '{"_cached_at":%s,"five_hour":{"utilization":%s,"resets_at":"%s"},"seven_day":{"utilization":%s,"resets_at":"%s"}}' \
    "$now" "$1" "$reset" "$2" "$reset" > "$P/usage-cache.json"
}
echo '{"claudeAiOauth":{"accessToken":"sahte","subscriptionType":"max"}}' > "$P/.credentials.json"
printf '{"_test":"gece-modu-koruma quota-guard project-guard"}' > "$P/settings.json"
printf '@echo off\r\npy -3.13 "%s"\r\n' "$(cygpath -w "$PWD/tools/sahte_claude.py")" > "$T/sahte-claude.cmd"
cache 20 50
PORT=$(pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()')
LOGF="$T/claude.log"; B="http://127.0.0.1:$PORT"
CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_CLAUDE_EXE="$(cygpath -w "$T/sahte-claude.cmd")" SAHTE_CLAUDE_LOG="$(cygpath -w "$LOGF")" \
  "$EXE" --no-window >/dev/null 2>&1 &
PID=$!
for _ in $(seq 1 50); do [ -f "$T/data/panel-$PORT.token" ] && curl -s -o /dev/null "$B/api/state" && break; sleep 0.2; done
TOK=$(cat "$T/data/panel-$PORT.token")
post() { curl -s -o "$T/resp" -w '%{http_code}' -X POST "$B$1" -H "X-Panel-Token: $TOK" -H "Origin: $B" -H "Content-Type: application/json" -d "$2"; }
durum() { # $1 anahtar → "durum gece"
  curl -s "$B/api/state" | PYTHONUTF8=1 py -3.13 -c "import json,sys;h=[x for x in json.load(sys.stdin)['hosted'] if x['key']==sys.argv[1]];print((h[0]['status']+' '+str(h[0].get('night'))) if h else 'yok')" "$1"
}
bekle_bos() { for _ in $(seq 1 60); do case "$(durum "$1")" in idle*) return;; esac; sleep 0.25; done; }
# Gece modu kapalı; ayar kaydı turu hemen çalıştırır (60 sn'lik zamanlayıcıyı beklemeden)
tur() { sleep 1.2; post /api/night "{\"settings\":{\"enabled\":false,\"start\":\"23:00\",\"end\":\"07:00\",\"resumeAfterQuota\":$1}}" >/dev/null; sleep 1.5; }
devam_sayisi() { grep "^MESAJ" "$LOGF" | grep -c "Kota yenilendi"; }
PROJ=$(cygpath -w "$T/proje" | sed 's/\\/\\\\/g')

check "panel oturumu açıldı" "$(post /api/hosted "{\"cwd\":\"$PROJ\",\"prompt\":\"merhaba\"}")" 200
K=$(sed 's/.*"key":"\([^"]*\)".*/\1/' "$T/resp"); bekle_bos "$K"
check "normal yanıt: rozet yok" "$(durum "$K")" "idle None"

# ---- sınır hatası → rozet; kota doluyken sürdürülmez ----
post "/api/hosted/$K/send" '{"text":"KOTA-DOLDU"}' >/dev/null; bekle_bos "$K"
check "sınır hatası: kota bekleniyor rozeti" "$(durum "$K")" "idle quota"
cache 99 50  # 5 saatlik kotanın %1'i kaldı
tur true
check "kota doluyken (%1) sürdürülmedi" "$(devam_sayisi)" 0
check "rozet duruyor" "$(durum "$K")" "idle quota"

# ---- ayar kapalıyken kota açılsa da sürdürülmez ----
cache 20 50
tur false
check "ayar kapalıyken sürdürülmedi" "$(devam_sayisi)" 0
case "$(curl -s "$B/api/night")" in *'"resumeAfterQuota":false'*) check "ayar kaydedildi (kapalı)" 1 1;; *) check "ayar kaydedildi (kapalı)" 0 1;; esac

# ---- ayar açık + kota açık → bir kez sürdürülür, rozet kalkar ----
tur true
bekle_bos "$K"
check "kota açılınca sürdürüldü (1 mesaj)" "$(devam_sayisi)" 1
check "sürdürülen oturumda rozet kalktı" "$(durum "$K")" "idle None"
case "$(curl -s "$B/api/night")" in *'"kind":"resume"'*) check "olay kaydı: resume" 1 1;; *) check "olay kaydı: resume" 0 1;; esac
tur true
check "iş bitince tekrar sürdürülmez" "$(devam_sayisi)" 1

# ---- iş bittiğinde kota eşikteyse (claude hata vermeden durdu) de işaretlenir ----
cache 96 50
post "/api/hosted/$K/send" '{"text":"bir iş"}' >/dev/null; bekle_bos "$K"
check "iş sonunda 5 saatte %4: rozet" "$(durum "$K")" "idle quota"
# ---- kullanıcı yazınca rozet kalkar ----
cache 20 50
post "/api/hosted/$K/send" '{"text":"ben devam ettiriyorum"}' >/dev/null; bekle_bos "$K"
check "kullanıcı yazınca rozet kalktı" "$(durum "$K")" "idle None"

# ---- yanlış alarm yok: uzun normal yanıtta "rate limit reached" ve kullanıcı durdurması ----
post "/api/hosted/$K/send" '{"text":"UZUN-RATE"}' >/dev/null; bekle_bos "$K"
check "uzun yanıtta rate limit geçmesi rozet koymaz" "$(durum "$K")" "idle None"
post "/api/hosted/$K/send" '{"text":"BEKLE KOTA-DOLDU"}' >/dev/null; sleep 0.5
post "/api/hosted/$K/interrupt" '{}' >/dev/null; bekle_bos "$K"
check "kullanıcı durdurması rozet koymaz" "$(durum "$K")" "idle None"
tur true
check "durdurulan oturum sürdürülmedi" "$(devam_sayisi)" 1

# ---- güvenlik: anahtarsız ayar değişikliği reddedilir ----
check "anahtarsız gece ayarı 403" "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$B/api/night" -H 'Content-Type: application/json' -d '{"settings":{"enabled":false,"start":"23:00","end":"07:00","resumeAfterQuota":false}}')" 403

curl -s -o /dev/null -X POST "$B/api/quit?force=1" -H "X-Panel-Token: $TOK" -H "Origin: $B"
kill $PID 2>/dev/null; wait $PID 2>/dev/null
sleep 0.5
rm -rf "${T:?}"
[ $fail = 0 ] && echo "TÜMÜ GEÇTİ" || echo "HATA VAR"
exit $fail
