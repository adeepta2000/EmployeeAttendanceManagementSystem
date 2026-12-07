import { describe, expect, it } from "vitest"

import { safeNextPath } from "./safe-redirect"

describe("safeNextPath", () => {
  it.each([
    ["/attendance/me", "/attendance/me"],
    ["/approvals?tab=leave&selected=abc", "/approvals?tab=leave&selected=abc"],
    ["/leave/me#history", "/leave/me#history"],
  ])("keeps the same-site path %s", (next, expected) => {
    expect(safeNextPath(next)).toBe(expected)
  })

  it.each([
    [null],
    [undefined],
    [""],
    ["https://evil.example/"],
    ["evil.example"],
    ["//evil.example"],
    ["/\\evil.example"],
    // SA-05: URL parsing drops tabs and newlines, so these used to become //evil.example.
    ["/\t/evil.example/phish"],
    ["/\n/evil.example"],
    ["/\r/evil.example"],
    ["/ /evil.example"],
    ["/\u0000/evil.example"],
    [decodeURIComponent("/%09/evil.example")],
    ["/api/backend/report-exports"],
    ["/api"],
    ["/login"],
    ["/login?next=/x"],
  ])("refuses %j", (next) => {
    expect(safeNextPath(next)).toBe("/")
  })

  it("keeps an encoded slash as a path on this site", () => {
    expect(safeNextPath("/%2F%2Fevil.example")).toBe("/%2F%2Fevil.example")
  })
})
