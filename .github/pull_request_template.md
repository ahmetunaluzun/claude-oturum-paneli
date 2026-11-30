## What and why

<!-- One or two sentences. Link the issue if there is one. -->

## How it was tested

- [ ] `dotnet build src/ClaudePanel -c Release -f net10.0-windows` and `-f net10.0` build without new warnings
- [ ] `bash tools/ci_api_tests.sh` passes (or: which scripts were run, and why not all)
- [ ] New or changed behaviour has a test script, or the PR says why it can't be tested automatically
- [ ] UI change: checked on a narrow (phone) and a wide window; Turkish and English text added to `i18n*.js`
- [ ] macOS-specific code: tried on a real Mac (say which: Apple Silicon / Intel), or marked "not tried on a Mac"

## Checklist

- [ ] No real session data, transcripts, keys, mail addresses or machine names in code, tests or screenshots
- [ ] `CHANGELOG.md` updated for user-visible changes
- [ ] Security-relevant change (remote access, file download, process start, stored keys): threat described above
