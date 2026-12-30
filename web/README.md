# @performance4/signer

Lets a website sign documents with a certificate from the user's computer, through the
[Performance4 Signer](https://github.com/Performance4-s-r-o/performance4-signer) desktop app. No dependencies, MIT.

```js
import { detect, openSession } from "@performance4/signer"

if ((await detect()).state !== "ready") return showInstallHelp()

const session = await openSession(["Contract.pdf"])            // the user confirms in the app
try {
  // Your server prepares the PDF and returns the CMS signed attributes.
  const { id, hashToSign } = await presign(session.certificatePem)
  const signedHash = await session.sign(hashToSign)
  await finish(id, signedHash)                                 // your server puts the signature into the PDF
} finally {
  await session.close()                                        // the app shows progress until then
}
```

## `detect()`

| state | meaning |
|---|---|
| `ready` | the app is running |
| `no-app` | not installed or not running, or the user closed the question of the browser without an answer |
| `outdated` | the app is too old for this version of the package |
| `denied` | the user blocked this website in the app |
| `blocked` | the browser refuses this website access to apps on the computer |
| `unsupported` | phone, tablet or Safari |

On a public website Chrome first asks the user to allow access to apps on this computer; until they
answer, `detect()` and `openSession()` wait. A Content-Security-Policy needs `connect-src http://127.0.0.1:31447`.

## `openApp()`

Starts the installed app through `performance4signer://` and resolves like `detect()` once it answers. Call it right in
a click handler. A browser cannot tell a closed app from a missing one, so for `no-app` offer both buttons:

```js
openButton.onclick = async () => show((await openApp()).state)   // `no-app` after about 20 seconds
downloadLink.href = DOWNLOAD_URL
```

## Data format

- `hashToSign`: DER of the CMS signed attributes (`SET OF`) in hex. Exactly three: content type `data`, a SHA-256
  message digest and `signingCertificateV2` of the certificate from `certificatePem`. Anything else is `DATA_REJECTED`.
- `signedHash`: signature of its SHA-256 in hex, PKCS#1 v1.5 for RSA, DER for ECDSA.

Verify the signature on your server before you use it.

## Errors

`SignerError.code`: `NOT_AVAILABLE`, `CANCELLED`, `ORIGIN_DENIED`, `BUSY` (another request is open, or the user has
just refused one), `SESSION_EXPIRED`, `DATA_REJECTED`, `PIN_FAILED`, `CERT_UNAVAILABLE`, `ALGORITHM_UNSUPPORTED`,
`SIGN_FAILED`, `BAD_REQUEST`. After any error in `sign` except `BAD_REQUEST` the session is over; open a new one.
