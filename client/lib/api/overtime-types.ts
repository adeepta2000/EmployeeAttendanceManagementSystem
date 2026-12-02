import type { DayType } from "./scheduling-types"
import type { EmployeeRef, OrgUnitRef } from "./types"

// Response shapes of the overtime module (src/Attendance.Application/Overtime/OvertimeDtos.cs). Minutes are
// whole numbers; multipliers decimals such as 1.5; dates `yyyy-MM-dd`; `*Utc` instants end in `Z`.

export const OvertimeRecordStatuses = ["Pending", "Approved", "Rejected"] as const
export type OvertimeRecordStatus = (typeof OvertimeRecordStatuses)[number]

export const OvertimeAuthorizationStatuses = ["Authorized", "Cancelled"] as const
export type OvertimeAuthorizationStatus = (typeof OvertimeAuthorizationStatuses)[number]

export const OvertimeRecordOrders = ["Newest", "Attention"] as const
export type OvertimeRecordOrder = (typeof OvertimeRecordOrders)[number]

/** An OT rule (FR-5.1 to FR-5.5): one day type, for a department or (department null) the whole company. */
export type OvertimeRule = {
  publicId: string
  name: string
  department: OrgUnitRef | null
  dayType: DayType
  multiplier: number
  minimumMinutes: number
  roundingMinutes: number
  roundingMode: "Down" | "Nearest"
  dailyCapMinutes: number | null
  monthlyCapMinutes: number | null
  /** Pre-approved mode (FR-5.5): only OT authorized before the day counts. */
  requiresPreApproval: boolean
  effectiveFrom: string
  effectiveTo: string | null
  isActive: boolean
}

/** The rule processing would use for a department's day type on a date; null when there is none (no OT). */
export type EffectiveOvertimeRule = { dayType: DayType; rule: OvertimeRule | null; isCompanyDefault: boolean }

/** A manager's authorization of OT before the day (FR-5.5). */
export type OvertimeAuthorization = {
  publicId: string
  employee: EmployeeRef
  authorizationDate: string
  authorizedMinutes: number
  reason: string
  requestedBy: EmployeeRef
  requestedAtUtc: string
  status: OvertimeAuthorizationStatus
  cancelledBy: EmployeeRef | null
  cancelledAtUtc: string | null
}

/** One employee-date of OT and where it stands (FR-5.6, BR-07). */
export type OvertimeRecord = {
  publicId: string
  employee: EmployeeRef
  attendanceDate: string
  dayType: DayType
  /** What the punches show after the threshold and rounding. */
  punchedOtMinutes: number
  /** The pre-approved limit applied (0 without an authorization); null in auto-calculated mode. */
  authorizedMinutes: number | null
  /** The OT that counts, in full even above a cap. */
  rawOtMinutes: number
  approvedOtMinutes: number | null
  appliedMultiplier: number
  /** rawOtMinutes × appliedMultiplier, rounded half up. */
  equivalentMinutes: number
  overtimeRule: { publicId: string; name: string }
  status: OvertimeRecordStatus
  approver: EmployeeRef | null
  approvedAtUtc: string | null
  approverComment: string | null
  exceedsDailyCap: boolean
  exceedsMonthlyCap: boolean
  capOverriddenBy: EmployeeRef | null
  capOverriddenAtUtc: string | null
  overrideReason: string | null
  /** Approved, and within its caps or released by HR: it may enter the payroll export. */
  isPayrollReady: boolean
}
