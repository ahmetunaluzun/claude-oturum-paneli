#!/usr/bin/env bash
# Runs tools/remote_guvenlik_testi.sh (phone access security test) against a throw-away test copy, so it can run
# unattended (locally or in CI). Telefondan erişim güvenlik testini geçici bir test kopyasına karşı tek komutla koşturur.
# Uses an empty temp data folder, an empty fake ~/.claude, a free port and the fake phone host test.ts.net.
# Does not touch the real ~/.claude, the live panel or real Tailscale settings. Exit 0 = all passed.
# Usage: tools/remote_guvenlik_ci.sh [exe]
set -u
cd "$(dirname "$0")/.."
EXE="${1:-src/ClaudePanel/bin/Release/net10.0-windows/win-x64/ClaudePanel.exe}"
T="$(mktemp -d)"; TW=$(cygpath -w "$T")
mkdir -p "$T/data" "$T/claude"
printf '{"Notify":false,"Introduced":true}' > "$T/data/tray.json"
PORT=$(pwsh -NoProfile -c '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$l.Start();$l.LocalEndpoint.Port;$l.Stop()' | tr -d '\r')

CLAUDE_PANEL_PORT=$PORT CLAUDE_PANEL_DATA="$TW\\data" CLAUDE_PANEL_CLAUDE_DIR="$TW\\claude" CLAUDE_PANEL_REMOTE_HOST=test.ts.net \
  "$EXE" --no-window >/dev/null 2>&1 &
PID=$!
for _ in $(seq 1 75); do [ -f "$T/data/panel-$PORT.token" ] && break; sleep 0.2; done
if [ ! -f "$T/data/panel-$PORT.token" ]; then echo "KALDI  test kopyası açılmadı (port $PORT)"; rc=1
else PORT=$PORT bash tools/remote_guvenlik_testi.sh; rc=$?
fi

# bash `kill` only stops the MSYS wrapper of a native exe; stop the Windows process itself.
WINPID=$(cat "/proc/$PID/winpid" 2>/dev/null)
[ -n "$WINPID" ] && taskkill //PID "$WINPID" //F >/dev/null 2>&1
kill $PID 2>/dev/null; wait $PID 2>/dev/null
rm -rf "${T:?}"
exit $rc
