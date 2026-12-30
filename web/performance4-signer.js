// Client of the Performance4 Signer desktop app. No dependencies, one file. MIT licence.

const BASE = "http://127.0.0.1:31447/v1"
const PROTOCOL = 1

export class SignerError extends Error {
  /** @param {string} code NOT_AVAILABLE, CANCELLED, ORIGIN_DENIED, BUSY, SESSION_EXPIRED, DATA_REJECTED,
   * PIN_FAILED, CERT_UNAVAILABLE, ALGORITHM_UNSUPPORTED, SIGN_FAILED, BAD_REQUEST */
  constructor(code) {
    super(code)
    this.name = "SignerError"
    this.code = code
  }
}

async function call(method, path, body, keepalive = false) {
  let response
  try {
    response = await fetch(BASE + path, {
      method,
      keepalive,
      headers: body ? { "Content-Type": "application/json" } : undefined,
      body: body && JSON.stringify(body),
    })
  } catch {
    throw new SignerError("NOT_AVAILABLE")
  }
  if (response.status === 204) return null
  const data = await response.json().catch(() => ({}))
  if (!response.ok) throw new SignerError(data.code ?? "SIGN_FAILED")
  return data
}

/** Chrome lets the user (or IT) refuse a website access to apps on this computer. */
async function accessBlocked() {
  for (const name of ["loopback-network", "local-network-access"]) {
    try {
      const { state } = await navigator.permissions.query({ name })
      // Chrome asks only once something answers on the port, so "prompt" after a failed call
      // nearly always means no app. It stays also when the user closed the question; the next call asks again.
      return state === "denied"
    } catch {
      // Name unknown to this browser.
    }
  }
  return false
}

/** Phones have no such app and Safari refuses http://127.0.0.1 from https pages. */
const unsupported = () => /Android|iPhone|iPad|Mobile/.test(navigator.userAgent)
  || (/Safari\//.test(navigator.userAgent) && !/Chrome|Chromium|Firefox/.test(navigator.userAgent))

/**
 * Is the app running?
 * @returns {Promise<{state: "ready" | "outdated" | "denied" | "blocked" | "no-app" | "unsupported", version?: string}>}
 * `denied`: the user blocked this site in the app; `blocked`: the browser refuses access to the app.
 */
export async function detect() {
  if (unsupported()) return { state: "unsupported" }
  try {
    const { app, version, protocol } = await call("GET", "/status")
    if (app !== "performance4-signer") return { state: "no-app" }
    // A newer app keeps speaking the older protocols.
    return { state: protocol >= PROTOCOL ? "ready" : "outdated", version }
  } catch (e) {
    if (e.code === "ORIGIN_DENIED") return { state: "denied" }
    return { state: (await accessBlocked()) ? "blocked" : "no-app" }
  }
}

/** Offer it when `detect` returns `no-app` or `outdated`. */
export const DOWNLOAD_URL = "https://signer.performance4.cz"

/**
 * Starts the installed app and waits until it answers. Call it right in a click handler; the browser asks the user first.
 * A browser never tells whether the app is installed: without it the result is `no-app` after about 20 seconds.
 * @returns the same as `detect`
 */
export async function openApp() {
  const link = document.createElement("a")
  link.href = "performance4signer://open"
  link.click()
  const end = Date.now() + 20_000
  for (;;) {
    await new Promise((resolve) => setTimeout(resolve, 1000))
    const app = await detect()
    if (app.state !== "no-app" || Date.now() > end) return app
  }
}

/**
 * Shows the confirmation in the app and waits for the user. Call it before presign: one session
 * covers all the documents, lasts 10 minutes from the last signature and gives one signature per document.
 * @param {string[]} documents names shown to the user
 * @returns {Promise<{certificatePem: string, label: string, sign(hashToSign: string): Promise<string>, close(): Promise<void>}>}
 * `sign` takes `hashToSign` from presign unchanged and returns `signedHash` (hex).
 * Call `close` in `finally`: the app shows progress until all the documents are signed or the session is closed.
 */
export async function openSession(documents) {
  const { sessionId, certificatePem, label } = await call("POST", "/sessions", { documents })
  // Never fails: the result of signing must not be lost because the app has quit meanwhile.
  const close = async () => {
    removeEventListener("pagehide", close)
    await call("DELETE", `/sessions/${sessionId}`, undefined, true).catch(() => {})
  }
  addEventListener("pagehide", close)
  return {
    certificatePem,
    label,
    sign: async (hashToSign) => (await call("POST", `/sessions/${sessionId}/sign`, { data: hashToSign })).signature,
    close,
  }
}
