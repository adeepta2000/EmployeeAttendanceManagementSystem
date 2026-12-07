import { describe, expect, it } from "vitest"

import { readSession } from "./session"

const USER = "6f1c2a9e-4b7d-4c1a-9e3f-2d5b8a7c6e10"
const EMPLOYEE = "0b8e3f52-91d4-4a6c-b2e7-5c9d1f3a8e24"

function token(claims: Record<string, unknown>): string {
  const encode = (value: unknown) => Buffer.from(JSON.stringify(value)).toString("base64url")
  return `${encode({ alg: "none" })}.${encode(claims)}.signature`
}

describe("readSession", () => {
  it("reads the API's claims", () => {
    expect(readSession(token({ sub: USER, employee_id: EMPLOYEE, permission: ["leave.apply", "employee.read"], exp: 100 }))).toEqual({
      userId: USER,
      employeeId: EMPLOYEE,
      permissions: ["leave.apply", "employee.read"],
      expiresAt: 100,
    })
  })

  it("takes a single permission and an account without an employee record", () => {
    expect(readSession(token({ sub: USER, permission: "user.manage", exp: 100 }))).toMatchObject({
      employeeId: null,
      permissions: ["user.manage"],
    })
  })

  it.each([
    // SA-15: these claims end up in server-side API paths.
    ["a path in employee_id", { sub: USER, employee_id: "../../health/ready", exp: 100 }],
    ["an encoded path in employee_id", { sub: USER, employee_id: "..%2F..%2Fhealth", exp: 100 }],
    ["a number as employee_id", { sub: USER, employee_id: 7, exp: 100 }],
    ["a path in sub", { sub: "../x", exp: 100 }],
    ["no sub", { exp: 100 }],
    ["no exp", { sub: USER }],
  ])("refuses %s", (_, claims) => {
    expect(readSession(token(claims))).toBeNull()
  })

  it.each([[undefined], [""], ["not-a-jwt"], ["a.b.c"], [`x.${Buffer.from("[]").toString("base64url")}.y`]])("refuses the malformed token %j", (value) => {
    expect(readSession(value)).toBeNull()
  })
})
