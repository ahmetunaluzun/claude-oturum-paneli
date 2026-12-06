# Contributing

Thanks for helping. Bug reports from real use are the most useful contribution: if something doesn't work on your
machine, open an issue with the bug template. Code changes are welcome too; this page explains how to build, test and
send them.

Türkçe: hata bildirimi ve öneri için issue açabilirsiniz; Türkçe yazmanız sorun değil.

## Prerequisites

- Windows 10/11 (the full test suite runs on Windows only; see [Tests](#tests)).
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Git for Windows (Git Bash), PowerShell 7 (`pwsh`), Python 3 on PATH as `python`, curl.
- For the browser (UI) tests: Node.js and Chrome or Edge.
- Claude Code is **not** needed to build or test: the tests use fake `claude`, `gh`, Google and IMAP stand-ins under `tools/`.

On macOS you can build and run the macOS target (`net10.0`), but the test scripts use Windows tools (`cygpath`, `pwsh`).

## Build

```
dotnet build src/ClaudePanel -c Release -f net10.0-windows   # Windows target (WPF tray + web UI)
dotnet build src/ClaudePanel -c Release -f net10.0           # macOS target (also compiles on Windows)
```

Release packages are made with `dotnet publish`; the exact commands are in [README → Building](README.md#building)
and [docs/RELEASING.md](docs/RELEASING.md).

## Tests

There is no `dotnet test` project. Each script in `tools/` starts its own throw-away copy of the panel (`--no-window`,
temp data folder, free port, fake `~/.claude`) and checks it over HTTP. Scripts print `GEÇTİ` (passed) / `KALDI` (failed)
lines and exit non-zero on failure. They never read your real `~/.claude`, never touch a running panel and never go
to the network.

```
dotnet build src/ClaudePanel -c Release -f net10.0-windows
bash tools/ci_api_tests.sh            # all server/API tests, ~25 minutes; logs in test-logs/
bash tools/hizli_test.sh              # only the tests whose header names a changed file (HIZLI=1 skips long waits), ~1 minute
bash tools/indir_test.sh              # one script
bash tools/confirm_test.sh            # a browser (UI) test: headless Chrome through CDP, needs Node
```

CI runs `tools/ci_api_tests.sh` on Windows and a publish + smoke test (`tools/mac_smoke.sh`) on macOS arm64 and x64
(`.github/workflows/ci.yml`). Run the same script locally before opening a pull request.

Rules for new tests:

- Synthetic data only. Never copy real session files, transcripts, keys or mail into the repository.
- Use a temp folder and a free port (see `tools/indir_test.sh` for the pattern), and stop the test copy at the end.
- Point the panel at fakes through its `CLAUDE_PANEL_*` environment variables instead of real services.
- Name the files a test covers in its first lines (e.g. `(Accounts.cs, ProjectAccounts.cs)`): `tools/hizli_test.sh` picks tests by these names.
- Put long waits (over ~30 s) behind `if [ "${HIZLI:-}" = 1 ]` so the quick run skips them; the full run still covers them.

## Pull requests

1. Branch from `main`; keep one change per pull request.
2. Keep the existing structure and style: one file per feature area in `src/ClaudePanel`, platform code in
   `Platform/Windows` and `Platform/Mac` with the same class names. Code comments are in Turkish; English is fine in
   new comments.
3. User-visible text goes through the `i18n*.js` files in `src/ClaudePanel/wwwroot` (Turkish and English).
4. Add or update a test script when you change behaviour.
5. Add a line to `CHANGELOG.md` under a new version heading; the version number lives only in
   `src/ClaudePanel/ClaudePanel.csproj` (`<Version>`). The maintainer may adjust the version when merging.
6. Fill in the pull request checklist. CI must be green.

Security-related changes (remote access, file download, process start, stored keys): describe the threat you considered
in the pull request. To report a vulnerability, see [SECURITY.md](SECURITY.md) instead of opening a public issue.

## License

By contributing you agree that your contribution is licensed under the [MIT License](LICENSE).
