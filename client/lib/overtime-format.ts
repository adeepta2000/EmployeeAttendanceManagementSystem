import type { OvertimeRecord } from "@/lib/api/overtime-types"

export { formatMinutes } from "@/lib/attendance-format"

/** `1.5×`, `2×`, `2.25×`: a multiplier without trailing zeros, as a rate on its own. */
export function formatMultiplier(multiplier: number): string {
  return `${formatFactor(multiplier)}×`
}

/** `1.5`, `2`: the bare factor, for a sum that already writes the × sign (`2h × 1.5 = 3h`). */
export function formatFactor(multiplier: number): string {
  return String(Number(multiplier.toFixed(2)))
}

/** True when a record is above a cap that HR hasn't released (and isn't rejected): it waits for HR (BR-07). */
export function isAwaitingOverride(record: Pick<OvertimeRecord, "exceedsDailyCap" | "exceedsMonthlyCap" | "capOverriddenAtUtc" | "status">) {
  return (record.exceedsDailyCap || record.exceedsMonthlyCap) && !record.capOverriddenAtUtc && record.status !== "Rejected"
}

/**
 * Where a record stands, as one word for a badge: what it waits for first (HR's cap release, then the
 * manager), else the outcome.
 */
export type OvertimeStanding = "capHeld" | "pending" | "approved" | "rejected" | "ready"

export function overtimeStanding(record: OvertimeRecord): OvertimeStanding {
  if (record.status === "Rejected") return "rejected"
  if (isAwaitingOverride(record)) return "capHeld"
  if (record.status === "Pending") return "pending"
  return record.isPayrollReady ? "ready" : "approved"
}

/** Totals of a set of records, per day type and overall: the figures add up on screen, nothing is recomputed. */
export function sumOvertime(records: readonly OvertimeRecord[]) {
  const total = { days: 0, raw: 0, equivalent: 0, approved: 0 }
  for (const record of records) {
    if (record.status === "Rejected") continue
    total.days += 1
    total.raw += record.rawOtMinutes
    total.equivalent += record.equivalentMinutes
    if (record.isPayrollReady) total.approved += record.equivalentMinutes
  }
  return total
}
