import assert from "node:assert/strict"
import { test } from "node:test"
import { detect, openApp, openSession } from "./performance4-signer.js"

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

test("opens the app from a link and waits until it answers", async (t) => {
  t.mock.timers.enable({ apis: ["setTimeout", "Date"] })
  const clicked = []
  globalThis.document = { createElement: () => ({ click() { clicked.push(this.href) } }) }
  let calls = 0
  const run = async (answer) => {
    browser(answer)
    let result
    openApp().then((app) => { result = app.state })
    let seconds = 0
    for (; !result && seconds < 60; seconds++) {
      t.mock.timers.tick(1000)
      await new Promise((resolve) => setImmediate(resolve))
    }
    return [result, seconds]
  }
  const started = reply({ app: "performance4-signer", version: "1", protocol: 1 })
  assert.deepEqual(await run(() => (++calls < 3 ? refused() : started())), ["ready", 3])
  const [state, seconds] = await run(refused)
  assert.equal(state, "no-app")
  assert.ok(seconds >= 20 && seconds <= 22)
  assert.deepEqual(clicked, ["performance4signer://open", "performance4signer://open"])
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
