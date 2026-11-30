# Security policy

## Supported versions

Only the latest release gets security fixes. Check your version in Settings → About.

## Reporting a vulnerability

Please do **not** put vulnerability details in a public issue.

<!-- OWNER: enable GitHub private vulnerability reporting (Settings → Code security → Private vulnerability reporting)
     and then replace the paragraph below with: "Use Security → Report a vulnerability on this repository." -->
A private reporting channel is not set up yet. Until it is, open a GitHub issue titled **"Security contact request"**
with no technical details. The maintainer will reply there and agree on a private way to send the report.

Please include, in the private report: the panel version, the operating system, what an attacker needs (local
account, a paired phone, a device on the same tailnet, a web page the user visits …), and the steps to reproduce.

There is no bug bounty. You will get an answer as soon as the maintainer can; please allow time for a fix before
publishing details.

## Security model (summary)

The full description is in [README → Security](README.md#security). In short:

- The server listens on `127.0.0.1` only and rejects requests whose `Host` is not `127.0.0.1`/`localhost`
  (or, when phone access is on, this machine's Tailscale name). A request that came through a proxy
  (`X-Forwarded-*`, `Forwarded`, `Tailscale-Headers-Info`) is never treated as local.
- Requests that change something need the per-start random token and a same-origin `Origin`.
- Phone access is off by default. When on, every request from the Tailscale name needs a paired-device cookie; a
  paired phone can start and drive Claude sessions, push with git and download project files, so treat it like the
  computer itself.
- API keys and mail passwords are stored with the operating system's protection (DPAPI on Windows, Keychain on macOS).
- The night-mode guard is a best-effort deny list, not a security boundary; use Claude Code's own permission settings.

Things that are **in scope**: anything that lets a web page, another device or another local user act through the
panel without the token or the device cookie; reading files outside the documented download rules; secrets ending up
in logs or files with weak permissions.
