#!/usr/bin/env bash
# macOS / Unix smoke test: starts a published ClaudePanel binary without a window, against an empty temp data folder and an
# empty fake ~/.claude, then checks that the server answers and that its basic protections hold. Used by CI on macOS runners;
# a Mac tester can run it too. It does not read the real ~/.claude and does not start claude.
# macOS duman testi: yayımlanmış ClaudePanel'i penceresiz, boş geçici klasörlerle açar; sunucu cevap veriyor mu, temel korumalar yerinde mi.
#
# Usage: tools/mac_smoke.sh <path to ClaudePanel binary>     Exit 0 = all checks passed.
set -u
BIN="${1:?usage: tools/mac_smoke.sh <path to ClaudePanel binary>}"
T="$(mktemp -d)"; mkdir -p "$T/data" "$T/claude" "$T/agents"
printf '{"Notify":false,"Introduced":true}' > "$T/data/tray.json"
PORT=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1]); s.close()')
B="http://127.0.0.1:$PORT"
fail=0
chk() { if [ "$2" = "$3" ]; then echo "PASS  $1 ($3)"; else echo "FAIL  $1: expected $2, got $3"; fail=1; fi; }
code() { curl -s -o /dev/null -w "%{http_code}" "$@"; }

CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$T/data" CLAUDE_PANEL_CLAUDE_DIR="$T/claude" \
  CLAUDE_PANEL_LAUNCHAGENTS_DIR="$T/agents" "$BIN" --no-window > "$T/panel.out" 2>&1 &
PID=$!
for _ in $(seq 1 100); do [ -f "$T/data/panel-$PORT.token" ] && break; kill -0 $PID 2>/dev/null || break; sleep 0.2; done

chk "token file written" 1 "$([ -f "$T/data/panel-$PORT.token" ] && echo 1 || echo 0)"
VER=$(curl -s "$B/api/version")
echo "version: $VER"
chk "/api/version answers" 200 "$(code "$B/api/version")"
chk "/api/state answers" 200 "$(code "$B/api/state")"
chk "main page answers" 200 "$(code "$B/")"
chk "foreign Host header refused (DNS rebinding)" 403 "$(code -H 'Host: evil.example' "$B/")"
chk "phone host refused while phone access is off" 403 "$(code -H 'Host: test.ts.net' "$B/")"
chk "state-changing request without token refused" 403 "$(code -X POST -H 'Content-Type: application/json' -d '{}' "$B/api/remote/enable")"

kill $PID 2>/dev/null; wait $PID 2>/dev/null
if [ $fail -ne 0 ]; then echo "--- panel output ---"; tail -50 "$T/panel.out"; fi
rm -rf "${T:?}"
[ $fail -eq 0 ] && echo "RESULT: all checks passed" || echo "RESULT: FAILED"
exit $fail
