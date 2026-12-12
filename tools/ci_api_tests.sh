#!/usr/bin/env bash
# Runs the panel's server-side (API) test scripts one after another and prints a summary.
# Sunucu (API) test betiklerini sırayla koşturur, özet yazar. CI (.github/workflows/ci.yml) ve yerel geliştirme aynı betiği kullanır.
#
# Every script starts its own throw-away test copy of the panel (temp data folder, free port, fake claude / gh / Google /
# IMAP servers under tools/) and never touches the real ~/.claude, the live panel or the network.
# Requirements: Windows, Git Bash, PowerShell 7 (pwsh), Python 3.13 reachable as `py -3.13` and `python`, curl, git.
# tools/restart_test.sh needs two published exes as arguments and is run separately (see its header).
# Build first: dotnet build src/ClaudePanel -c Release -f net10.0-windows
#
# Usage: tools/ci_api_tests.sh [log folder]     (default: test-logs)   Exit 0 = every script passed.
# Browser (UI) tests (*_ui_test.sh, confirm/kopyala/taslak/...) and tools/proje_engeli_gercek_claude.sh (real claude,
# uses quota) are not part of this list.
set -u
cd "$(dirname "$0")/.."
LOGS="${1:-test-logs}"; mkdir -p "$LOGS"
EXE="src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe"
[ -f "$EXE" ] || { echo "Build output missing: $EXE (run: dotnet build src/ClaudePanel -c Release -f net10.0-windows)"; exit 2; }

TESTS=(
  "remote_guvenlik_ci.sh"
  "indir_test.sh"
  "ayni_is_test.sh"
  "anahtar_test.sh"
  "arkaplan_test.sh"
  "cift_baslatma_test.sh"
  "cikis_log_test.sh"
  "claude_guncelle_test.sh"
  "github_test.sh"
  "gizli_izin_test.sh"
  "havuz_tikanma_test.sh"
  "hesap_test.sh"
  "izin_test.sh"
  "kota_devam_test.sh"
  "kota_test.sh"
  "mail_imap_test.sh"
  "mail_ozet_test.sh"
  "mail_test.sh"
  "maliyet_test.sh"
  "plan_test.sh"
  "proje_engeli_test.sh"
  "takip3_test.sh"
  "takip4_test.sh"
  "takip_is_test.sh"
  "takip_test.sh"
  "yonlendirme_test.sh"
)
PY_TESTS=("launcher_ayrac_test.py" "codex_scan_test.py")

failed=()
for t in "${TESTS[@]}"; do
  s=$(date +%s)
  timeout 900 bash "tools/$t" > "$LOGS/${t%.sh}.log" 2>&1; rc=$?
  echo "$t: exit $rc, $(( $(date +%s) - s ))s, passed $(grep -c 'GEÇTİ' "$LOGS/${t%.sh}.log"), failed $(grep -c 'KALDI' "$LOGS/${t%.sh}.log")"
  [ $rc -ne 0 ] && failed+=("$t")
done
for t in "${PY_TESTS[@]}"; do
  s=$(date +%s)
  timeout 600 python -I "tools/$t" > "$LOGS/${t%.py}.log" 2>&1; rc=$?
  echo "$t: exit $rc, $(( $(date +%s) - s ))s"
  [ $rc -ne 0 ] && failed+=("$t")
done

if [ ${#failed[@]} -eq 0 ]; then echo "RESULT: all ${#TESTS[@]} + ${#PY_TESTS[@]} test scripts passed"; exit 0; fi
echo "RESULT: ${#failed[@]} failed: ${failed[*]} (logs in $LOGS/; look for KALDI lines)"
exit 1
