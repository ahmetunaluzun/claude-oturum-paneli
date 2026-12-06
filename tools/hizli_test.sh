#!/usr/bin/env bash
# Hızlı test: yalnız değişen dosyalara dokunan testleri koşar (kullanıcı 06.12: "tüm işler çok ağır ilerliyor").
# Seçim: her tools/*_test.sh'nin ilk 6 satırındaki (başlık) dosya adları. Değişen dosyanın adı (ör. ProjectAccounts.cs,
# app.js) başlıkta geçen test seçilir. Hiçbiri eşleşmezse CI'ın koştuğu tools/ci_api_tests.sh koşar.
# HIZLI=1 verilir: uzun beklemeli bölümler (ör. hesap_test.sh gece modu, ~4 dk) atlanır. Tam set yayından önce koşar.
# Kullanım: tools/hizli_test.sh [git ref]   (varsayılan: HEAD; işlenmemiş + izlenmeyen değişiklikler)
#           tools/hizli_test.sh --liste     (yalnız seçilen testleri yazar, koşmaz)
#           tools/hizli_test.sh -- dosya1 dosya2   (değişen dosyaları elle ver)
set -u
cd "$(dirname "$0")/.." || exit 1

LISTE=0; REF=HEAD; ELLE=()
while [ $# -gt 0 ]; do
  case "$1" in
    --liste) LISTE=1 ;;
    --) shift; ELLE=("$@"); break ;;
    *) REF="$1" ;;
  esac
  shift
done

if [ ${#ELLE[@]} -gt 0 ]; then
  DEGISEN=$(printf '%s\n' "${ELLE[@]}")
else
  DEGISEN=$( { git diff --name-only "$REF" -- src tools; git ls-files --others --exclude-standard -- src tools; } | sort -u)
fi
# Yalnız kod dosyaları; test betiğinin kendisi değiştiyse o test seçilir
DEGISEN=$(printf '%s\n' "$DEGISEN" | grep -E '\.(cs|js|mjs|html|css|py|sh)$' | grep -v 'desktop.ini' || true)

SECILEN=()
for t in tools/*_test.sh; do
  [ "$t" = tools/hizli_test.sh ] && continue   # kendini seçmesin (başlığında örnek dosya adları var)
  bas=$(head -n 6 "$t")
  for f in $DEGISEN; do
    ad=$(basename "$f")
    if [ "$f" = "$t" ] || [ "tools/${ad%.mjs}.sh" = "$t" ] || grep -qwF "$ad" <<<"$bas"; then
      SECILEN+=("$t"); break
    fi
  done
done
[ ${#SECILEN[@]} -eq 0 ] && SECILEN=(tools/ci_api_tests.sh)

echo "Değişen: $(printf '%s ' $DEGISEN)"
echo "Seçilen test: ${SECILEN[*]}"
[ $LISTE = 1 ] && exit 0

# Testler derlenmiş Release'i kullanır; kod değiştiyse önce derle
if printf '%s\n' "$DEGISEN" | grep -q '^src/'; then
  dotnet build src/ClaudePanel -c Release -v q -nologo 2>&1 | grep -E " error |Build succeeded" | tail -3
fi

hata=0
for t in "${SECILEN[@]}"; do   # sırayla: aynı anda tek test koşusu (kaynak dengesi)
  bas=$(date +%s)
  if HIZLI=1 bash "$t" >"/tmp/hizli_$(basename "$t").log" 2>&1 && ! tail -3 "/tmp/hizli_$(basename "$t").log" | grep -q "HATA VAR"; then
    echo "GEÇTİ  $t ($(( $(date +%s) - bas )) sn)"
  else
    echo "HATA   $t ($(( $(date +%s) - bas )) sn), log: /tmp/hizli_$(basename "$t").log"
    grep -E "KALDI|HATA|FAIL" "/tmp/hizli_$(basename "$t").log" | head -5
    hata=1
  fi
done
[ $hata = 0 ] && echo "HIZLI TEST: TÜMÜ GEÇTİ" || echo "HIZLI TEST: HATA VAR"
exit $hata
