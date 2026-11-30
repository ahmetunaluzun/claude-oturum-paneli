# Releasing

How a release is built today, how to check one, and what is not automated yet. Nothing here publishes anything on its
own; creating the GitHub release is a manual step by the maintainer.

## What a release contains

| File | Built with | Contents |
|---|---|---|
| `ClaudePanel-<version>-win-x64.zip` | `dotnet publish -f net10.0-windows` (framework-dependent, single file) | `ClaudePanel-win-x64/ClaudePanel.exe` + `runtimes/` (voice dictation libraries) |
| `ClaudePanel-<version>-osx-arm64.zip` | `dotnet publish -f net10.0 -r osx-arm64 --self-contained true` | `ClaudePanel-osx-arm64/ClaudePanel` (mode 0755), `ggml-metal.metal`, `runtimes/macos-arm64/`, `MAC_TEST.md` |
| `ClaudePanel-<version>-osx-x64.zip` | same with `-r osx-x64` | same layout for Intel Macs |
| `SHA256SUMS` | `sha256sum` | one line per zip: `<hash>  <file name>` (two spaces) |
| release text | `docs/surum-notlari/v<version>.md` | install steps + what's new |

Archives must not contain `.pdb` files, the panel's data folder, `settings.local.json`, tokens, logs or any personal
file. The 0.25.0 archives were checked on 2026-11-30: none of these were present.

## Build steps (Windows machine)

1. Set `<Version>` in `src/ClaudePanel/ClaudePanel.csproj` (the only place the version lives), add the `CHANGELOG.md`
   entry, write `docs/surum-notlari/v<version>.md`.
2. Tests: `dotnet build src/ClaudePanel -c Release -f net10.0-windows` then `bash tools/ci_api_tests.sh`.
3. Windows:
   ```
   dotnet publish src/ClaudePanel -c Release -f net10.0-windows -o dist
   ```
   Zip `dist/ClaudePanel.exe` and `dist/runtimes/` under a top folder `ClaudePanel-win-x64/` as
   `ClaudePanel-<version>-win-x64.zip`. Leave out `*.pdb`.
4. macOS (both architectures, built on Windows):
   ```
   dotnet publish src/ClaudePanel -c Release -f net10.0 -r osx-arm64 --self-contained true -o dist-mac/osx-arm64
   dotnet publish src/ClaudePanel -c Release -f net10.0 -r osx-x64 --self-contained true -o dist-mac/osx-x64
   python tools/mac_zip.py <version>
   ```
   `mac_zip.py` keeps only `runtimes/macos-<arch>`, drops `.pdb`, writes `/` paths and the 0755 mode, and adds
   `MAC_TEST.md`. Do not use `Compress-Archive` for the Mac zips (it writes `\` in paths).
5. Checksums, in the folder with the three zips: `sha256sum ClaudePanel-<version>-*.zip > SHA256SUMS`.
6. Before publishing: list each zip (`unzip -l` or Python `zipfile`) and confirm there is no `.pdb` and no file outside
   the layout above; scan the repository for secrets.

## Verifying a download

Put `SHA256SUMS` next to the zip(s), then:

- macOS: `shasum -a 256 -c SHA256SUMS` — the zip you downloaded must say `OK`; lines for zips you didn't download
  report that the file is missing, which is expected.
- Linux / Git Bash: `sha256sum -c SHA256SUMS --ignore-missing` (tested 2026-11-30 with the 0.25.0 files)
- Windows PowerShell:
  ```
  $want = (Select-String -Path SHA256SUMS -Pattern 'win-x64.zip').Line.Split(' ')[0]
  $got  = (Get-FileHash .\ClaudePanel-*-win-x64.zip -Algorithm SHA256).Hash
  if ($got -ieq $want) { 'OK' } else { 'MISMATCH' }
  ```

The checksums only show that the file wasn't changed after it was published; the builds are not code-signed
(Windows) or notarized (macOS).

## Platform status to state in every release text

- Windows x64: built and tested (automated tests + daily use).
- macOS arm64 / x64: built on Windows; CI publishes it on GitHub's macOS runners and runs a start-up smoke test
  (`tools/mac_smoke.sh`). **Not yet tried by a person on a real Mac** until someone completes
  [docs/MAC_MANUAL_TEST.md](MAC_MANUAL_TEST.md); say so in the release text.

## Not automated yet (known gaps)

- The Windows zip and `SHA256SUMS` are made by hand; a script like `tools/mac_zip.py` for Windows would make them
  reproducible.
- The Windows zip includes `runtimes/` for every platform the Whisper.net packages ship (`linux-x64`, `win-x86`,
  `win-arm64`, ~60 MB of `linux-x64` Vulkan libraries); only `runtimes/win-x64` and `runtimes/vulkan/win-x64` are used
  on Windows x64. Removing the rest needs a check that dictation still works.
- There is no release workflow; releases are created by the maintainer with `gh release create` (give the full commit
  SHA to `--target`; a short SHA is rejected).
- macOS builds are signed ad hoc by the user on first launch (`codesign --force --sign -`) and not notarized. A
  Developer ID certificate + notarization would remove the manual `xattr`/`codesign` steps; this needs an Apple
  Developer account (paid) and is the maintainer's decision.
