import assert from "node:assert/strict"
import { test } from "node:test"
import { detect, openSession } from "./performance4-signer.js"

const browser = (answer, permission = "prompt") => {
  Object.defineProperty(globalThis, "navigator", { configurable: true, value: {
    userAgent: "Mozilla/5.0 Chrome/159 Safari/537.36",
    permissions: { query: async () => ({ state: permission }) },
  } })
  globalThis.addEventListener = globalThis.removeEventListener = () => {}
  globalThis.fetch = answer
}
const reply = (body, status = 200) => async () => new Response(JSON.stringify(body), { status })
const refused = async () => { throw new TypeError("Failed to fetch") }

test("tells the states of the app apart", async () => {
  const app = "performance4-signer"
  for (const [answer, permission, state] of [
    [reply({ app, version: "1", protocol: 1 }), "granted", "ready"],
    [reply({ app, version: "1", protocol: 0 }), "granted", "outdated"],
    [reply({ app: "other" }), "granted", "no-app"],
    [reply({ code: "ORIGIN_DENIED" }, 403), "granted", "denied"],
    [refused, "prompt", "no-app"],
    [refused, "denied", "blocked"],
  ]) {
    browser(answer, permission)
    assert.equal((await detect()).state, state)
  }
})

test("closing never hides the result of signing", async () => {
  browser(reply({ sessionId: "1", certificatePem: "pem", label: "Jan" }))
  const session = await openSession(["a.pdf"])
  globalThis.fetch = reply({ signature: "ab" })
  assert.equal(await session.sign("00"), "ab")
  globalThis.fetch = refused
  await session.close()
  await assert.rejects(session.sign("00"), { code: "NOT_AVAILABLE" })
})
