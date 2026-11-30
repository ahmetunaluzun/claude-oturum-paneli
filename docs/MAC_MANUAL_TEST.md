# macOS manual test checklist

**Status: pending.** As of 2026-11-30 the macOS builds have been compiled (on Windows and on GitHub's macOS runners,
which also run a start-up smoke test), but no person has tried them on a real Mac. Fill in the result table at the end
and attach it to an issue (bug template) or send it to the maintainer.

Needed: a Mac with Apple Silicon (arm64) and, if available, an Intel Mac (x64); Claude Code installed and signed in;
Chrome, Edge, Brave or Chromium. A longer feature-by-feature list in Turkish is in `MAC_TEST.md` inside the zip.

**Privacy:** use only the throw-away test folder below for sessions. Before sending screenshots or Terminal output,
remove anything private (other projects' names, prompts, mail addresses, machine names).

## 0. Prepare test data

```
mkdir -p ~/panel-test && cd ~/panel-test && echo "test" > hello.txt
```

## 1. Download and check the right package

1. `uname -m` → `arm64`: take `ClaudePanel-<version>-osx-arm64.zip`; `x86_64`: take `osx-x64`.
2. Download the zip and `SHA256SUMS` from the release page into `~/Downloads`, then
   `cd ~/Downloads && shasum -a 256 -c SHA256SUMS` → your zip must say `OK`.
3. Double-click the zip. Expected: a folder `ClaudePanel-osx-arm64` (or `-osx-x64`) with `ClaudePanel`, `runtimes/`,
   `MAC_TEST.md`.

## 2. First launch and Gatekeeper

The build is **not signed with a Developer ID and not notarized**. macOS therefore quarantines it, and on Apple Silicon
the binary needs at least an ad-hoc signature. The documented steps act **only on the extracted folder**:

```
cd ~/Downloads/ClaudePanel-osx-arm64
xattr -dr com.apple.quarantine .            # removes the download flag from this folder only
chmod +x ClaudePanel
codesign --force --sign - ClaudePanel       # ad-hoc signature (no identity), required on Apple Silicon
codesign --force --sign - runtimes/*/*.dylib
./ClaudePanel
```

What this means: you are telling macOS to trust this one folder without Apple having checked it. Only do it for a zip
whose checksum matched in step 1. Do **not** turn off Gatekeeper system-wide (`spctl --master-disable`) or change
security settings for anything else; that is not needed.

Record: did macOS show any dialog before or after these steps? (exact text or screenshot)

## 3. Checks

| # | Do | Expected |
|---|---|---|
| 1 | Run `./ClaudePanel` | A window opens on `http://127.0.0.1:8790`; quota rings in the header. If macOS asks for Keychain access to "Claude Code-credentials", note it and choose Always Allow |
| 2 | In a second Terminal: `curl -s http://127.0.0.1:8790/api/version` | Shows the version you downloaded |
| 3 | `cd ~/panel-test && claude`, ask "what is in hello.txt?" | A card for `panel-test` appears; "Working" while it runs, then "Waiting for you" |
| 4 | Click the card | Conversation shows your question and the answer |
| 5 | Card → **Go to tab** | The Terminal/iTerm2 tab comes to front; first time macOS asks for Automation permission (note it) |
| 6 | Ask Claude "write the full path of hello.txt", click the path in the answer | Finder opens with `hello.txt` selected (the file is not opened) |
| 7 | **+ New session** → Browse → pick `~/panel-test` → send "say hi" | The folder picker opens; the session runs in the panel |
| 8 | Settings → **Quit panel**; then `./ClaudePanel` again | Panel stops; on restart the panel session from 7 is back |
| 9 | Stop the panel with Ctrl+C in Terminal, then `ps aux \| grep -i claudepanel` | No ClaudePanel process left |
| 10 | Phone access (optional, needs Tailscale on Mac and phone): Settings → Phone access → turn on, open the address on the phone | Phone shows a pairing page; panel works only after entering the code shown on the Mac. A second phone without the code gets the pairing page, nothing else |
| 11 | Turn phone access off | Phone address no longer opens the panel |
| 12 | Narrow and widen the window | Header text doesn't overlap |

Logs: the panel prints to the Terminal where `./ClaudePanel` runs; copy the last lines if something fails.
Data folder: Settings → About → data folder (shown with an "Open" button).

## 4. Clean up

1. Settings → Quit panel. If you turned on "start at login" (Night mode), turn it off first; check that
   `~/Library/LaunchAgents/com.claudepanel.panel.plist` is gone.
2. Delete the extracted folder and the zip, `~/panel-test`, and the panel's data folder noted above.
3. Optional: System Settings → Privacy & Security → Automation → remove ClaudePanel/Terminal entries you allowed.

## Result table

| Item | arm64 | x64 |
|---|---|---|
| macOS version | | |
| 1 checksum | | |
| 2 first launch / dialogs | | |
| 3.1 – 3.12 | | |
| 4 clean-up | | |
| Notes | | |
