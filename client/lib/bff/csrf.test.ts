import { NextRequest } from "next/server"
import { describe, expect, it } from "vitest"

import { CookieNames } from "./cookies"
import { CSRF_HEADER, isSameOriginRequest, newCsrfToken } from "./csrf"

const TOKEN = "k3y-0f-the-s3ssion"

function request(headers: Record<string, string>, cookie: string | null = TOKEN): NextRequest {
  const all = new Headers({ host: "app.example", ...headers })
  if (cookie !== null) all.set("cookie", `${CookieNames.csrf}=${cookie}`)
  return new NextRequest("https://app.example/api/backend/leave-applications", { method: "POST", headers: all })
}

describe("isSameOriginRequest", () => {
  it("accepts a same-origin fetch with the matching token", () => {
    expect(isSameOriginRequest(request({ origin: "https://app.example", "sec-fetch-site": "same-origin", [CSRF_HEADER]: TOKEN }))).toBe(true)
    expect(isSameOriginRequest(request({ "sec-fetch-site": "same-origin", [CSRF_HEADER]: TOKEN }))).toBe(true)
  })

  it("refuses another site", () => {
    expect(isSameOriginRequest(request({ origin: "https://evil.example", [CSRF_HEADER]: TOKEN }))).toBe(false)
    expect(isSameOriginRequest(request({ "sec-fetch-site": "cross-site", [CSRF_HEADER]: TOKEN }))).toBe(false)
    expect(isSameOriginRequest(request({ "sec-fetch-site": "same-site", [CSRF_HEADER]: TOKEN }))).toBe(false)
    expect(isSameOriginRequest(request({ origin: "null", [CSRF_HEADER]: TOKEN }))).toBe(false)
  })

  it("refuses a request that is no browser fetch", () => {
    expect(isSameOriginRequest(request({ [CSRF_HEADER]: TOKEN }))).toBe(false)
  })

  it("refuses a missing or wrong token (double submit)", () => {
    const sameOrigin = { origin: "https://app.example", "sec-fetch-site": "same-origin" }
    expect(isSameOriginRequest(request(sameOrigin))).toBe(false)
    expect(isSameOriginRequest(request({ ...sameOrigin, [CSRF_HEADER]: "other" }))).toBe(false)
    expect(isSameOriginRequest(request({ ...sameOrigin, [CSRF_HEADER]: TOKEN }, null))).toBe(false)
    expect(isSameOriginRequest(request({ ...sameOrigin, [CSRF_HEADER]: "" }, ""))).toBe(false)
  })

  it("issues long random tokens", () => {
    const first = newCsrfToken()
    expect(first).toMatch(/^[A-Za-z0-9_-]{43}$/)
    expect(newCsrfToken()).not.toBe(first)
  })
})
