import type { DayType } from "./scheduling-types"
import type { EmployeeRef } from "./types"

// Response shapes of the leave module (src/Attendance.Application/Leave/LeaveDtos.cs). Days are decimals in
// half-day steps (0.5); dates are `yyyy-MM-dd`; `*Utc` instants end in `Z`.

/** A leave type and its policy (FR-6.1). */
export type LeaveType = {
  publicId: string
  code: string
  name: string
  annualEntitlementDays: number
  isPaid: boolean
  allowCarryForward: boolean
  maxCarryForwardDays: number
  requiresAttachment: boolean
  /** With requiresAttachment: only applications of more days need one; null means every application. */
  attachmentRequiredAfterDays: number | null
  minDaysPerApplication: number | null
  maxDaysPerApplication: number | null
  /** Calendar days' notice before the first day; 0 also allows applying afterwards. */
  noticeDays: number
  allowHalfDay: boolean
  requiresHrApproval: boolean
  isActive: boolean
}

export type LeaveTypeRef = { publicId: string; code: string; name: string; isPaid: boolean }

/** One employee's balance of one leave type for one year (FR-6.2). */
export type LeaveBalance = {
  publicId: string
  employee: EmployeeRef
  leaveType: LeaveTypeRef
  year: number
  openingDays: number
  accruedDays: number
  carriedForwardDays: number
  adjustmentDays: number
  takenDays: number
  pendingDays: number
  /** Opening + accrued + carried forward + adjustment − taken − pending. */
  availableDays: number
}

export const LeaveApplicationStatuses = ["Pending", "ManagerApproved", "Approved", "Rejected", "Cancelled"] as const
export type LeaveApplicationStatus = (typeof LeaveApplicationStatuses)[number] | "Draft"

export type LeaveApprovalLevel = "Manager" | "Hr"
export type LeaveDayPortion = "Full" | "FirstHalf" | "SecondHalf"

export type LeaveApplicationDay = { leaveDate: string; dayPortion: LeaveDayPortion }

export type LeaveApproval = {
  approvalLevel: LeaveApprovalLevel
  approver: EmployeeRef
  status: "Approved" | "Rejected"
  comment: string | null
  actionedAtUtc: string
}

/** Per year the days fall in: the balance without the application, what it takes, and what is left after. */
export type LeaveBalanceImpact = {
  year: number
  /** Null when there is no balance for the year (unpaid types). */
  availableDays: number | null
  days: number
  availableAfter: number | null
}

export type LeaveApplication = {
  publicId: string
  employee: EmployeeRef
  leaveType: LeaveTypeRef
  fromDate: string
  toDate: string
  totalDays: number
  isHalfDayStart: boolean
  isHalfDayEnd: boolean
  /** Null unless you are the applicant or hold leave.approve (it may be medical). */
  reason: string | null
  hasAttachment: boolean
  status: LeaveApplicationStatus
  requiresHrApproval: boolean
  awaitingLevel: LeaveApprovalLevel | null
  appliedAtUtc: string
  cancelledAtUtc: string | null
  cancelReason: string | null
  days: LeaveApplicationDay[]
  approvals: LeaveApproval[]
  /** For an application waiting for a decision (list and get only): the balance before and after approval. */
  balances?: LeaveBalanceImpact[] | null
}

export type LeaveExcludedDay = { date: string; reason: DayType; holidayName: string | null }

export type LeaveProblem = { code: string; message: string }

/** Screen 9's live panel (§4.4), computed by the API: nothing is recomputed in the browser. */
export type LeavePreview = {
  leaveType: LeaveTypeRef
  fromDate: string
  toDate: string
  workingDays: number
  totalDays: number
  days: LeaveApplicationDay[]
  excluded: LeaveExcludedDay[]
  balances: LeaveBalanceImpact[]
  attachmentRequired: boolean
  canSubmit: boolean
  problems: LeaveProblem[]
}

export type LeaveBalanceInitialization = { year: number; created: number; existing: number }
