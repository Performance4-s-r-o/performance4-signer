# Performance4 Signer

Desktop app for Windows (x64) and macOS (Apple silicon) that signs documents from a website with a certificate from the
Windows certificate store or the macOS keychain. The key never leaves the store. The app does not
touch PDF: it signs the attributes prepared by `presign` of
[dotnet-signing-server](https://github.com/Performance4-s-r-o/dotnet-signing-server).

Download: <https://signer.performance4.cz>

- `src/` – the app (.NET 10, Avalonia): tray icon, confirmation, settings, HTTP on `127.0.0.1:31447`
- `web/` – client for websites, npm package `@performance4/signer`
- `tools/DevHost/` – test page doing a real presign and sign with the code of dotnet-signing-server
- `tests/`
- `site/` – the website, `packaging/` – icons and the macOS `Info.plist` for the installers

## Try it

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
P4SIGNER_TEST_CERTIFICATE=1 dotnet run --project src     # adds an in-memory test certificate, Debug only
dotnet run --project tools/DevHost                       # http://localhost:5055, needs dotnet-signing-server cloned next to this repository
dotnet test tests
(cd web && npm test)
```

`P4SIGNER_SCREENSHOTS=<folder>` makes the tests save pictures of the windows.

## Use from a website

```bash
npm install @performance4/signer    # not published yet; until then copy web/performance4-signer.js
```

Usage, data format and error codes: [web/README.md](web/README.md).

The installed app starts after sign-in (the settings can turn it off) and a website can start it with `performance4signer://`.
The link only starts it, the app reads nothing from it.

## Rules the app enforces

- `Host` must be 127.0.0.1 or localhost, `Origin` an https site (or localhost over http).
- A site learns no certificate and gets no signature before the user confirms in the app's window.
- One confirmation = one site, one certificate, one signature per document, 10 minutes from the last signature.
- The Sign button works one second after the window appears, so a click meant for the website cannot confirm.
- After a refusal every site has to wait two seconds, and the refused one can be blocked when it asks again.
- Any failed signature ends the session.
- Only CMS signed attributes bound to the chosen certificate are signed, nothing else.

## Release

`git tag v1.2.3 && git push origin v1.2.3` builds both installers into a draft release. Publish the draft and
the website offers it and installed apps update to it by themselves, within six hours and never during signing.

- Before the first release create the environment `release` with a required reviewer and put there the secrets
  `APPLE_CERTIFICATE_P12_BASE64`, `APPLE_CERTIFICATE_PASSWORD`, `APPLE_ID`, `APPLE_APP_PASSWORD` and the variables `APPLE_IDENTITY` (`Developer ID Application: Name`), `APPLE_TEAM_ID`.
- Website: Settings → Pages → source GitHub Actions, custom domain `signer.performance4.cz`, a DNS record
  `CNAME signer → performance4-s-r-o.github.io`, then run the workflow Website by hand after every change.
- "Latest" must always be a release of the app. Untick **Set as the latest release** for the npm package (`web-v*`).
- Updates are checked against the hash in the release over HTTPS, so whoever can publish a release can change
  the installed app.

## Not done yet

Signing of the Windows installer, Intel Macs, Safari, websites allowed in advance by IT, sending the certificate
chain, remote desktop and Citrix (the browser and the app must run on the same computer), USB tokens (untested),
and several users signed in to one Windows server at once: they share 127.0.0.1, so only the first
one gets the port.

## Security

See [SECURITY.md](SECURITY.md).

## Licence

The app is [AGPL-3.0](LICENSE), the client in `web/` is [MIT](web/LICENSE). © 2026 Performance4 s.r.o.
