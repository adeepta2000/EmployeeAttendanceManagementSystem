import { describe, expect, it, vi } from "vitest"

vi.mock("./config", () => ({ bffConfig: { trustedProxyHops: 0 } }))

import { clientInfo } from "./client-info"

function headers(forwardedFor?: string, userAgent?: string): Headers {
  const result = new Headers()
  if (forwardedFor !== undefined) result.set("x-forwarded-for", forwardedFor)
  if (userAgent !== undefined) result.set("user-agent", userAgent)
  return result
}

describe("clientInfo", () => {
  it("uses the right-most entry with no trusted proxy", () => {
    expect(clientInfo(headers("203.0.113.7"), 0).ip).toBe("203.0.113.7")
  })

  it("ignores entries a client prepended in front of a trusted proxy's", () => {
    // The client sent "198.51.100.1"; the one trusted proxy appended the address it saw.
    expect(clientInfo(headers("198.51.100.1, 203.0.113.7"), 1).ip).toBe("198.51.100.1")
    expect(clientInfo(headers("10.9.9.9, 198.51.100.1, 203.0.113.7"), 1).ip).toBe("198.51.100.1")
  })

  it("trusts nothing when the header has fewer entries than trusted proxies (the proxy was skipped)", () => {
    expect(clientInfo(headers("198.51.100.1"), 1).ip).toBe("unknown")
    expect(clientInfo(headers(), 0).ip).toBe("unknown")
  })

  it("accepts only a literal IP address", () => {
    expect(clientInfo(headers("2001:db8::1"), 0).ip).toBe("2001:db8::1")
    for (const forged of ["not-an-ip", "evil.example", "203.0.113.7:443", "x".repeat(60), "<script>"]) {
      expect(clientInfo(headers(forged), 0).ip).toBe("unknown")
    }
  })

  it("defaults to the configured hops", () => {
    expect(clientInfo(headers("198.51.100.1, 203.0.113.7")).ip).toBe("203.0.113.7")
  })

  it("caps the user agent at 400 characters", () => {
    expect(clientInfo(headers("203.0.113.7", "a".repeat(500)), 0).userAgent).toHaveLength(400)
    expect(clientInfo(headers("203.0.113.7"), 0).userAgent).toBeNull()
  })
})
