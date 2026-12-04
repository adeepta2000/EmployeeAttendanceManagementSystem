// The API's report, export, period-lock and notification DTOs (Phase 6), as the JSON arrives: camelCase,
// enums as names, DateOnly as `yyyy-MM-dd`, local times as `yyyy-MM-ddTHH:mm:ss`, instants as UTC ISO.

import type { AttendanceStatusName } from "./attendance-types"
import type { DayType } from "./scheduling-types"

export type ReportEmployee = {
  employeeId: string
  employeeCode: string
  name: string
  department: string
  designation: string
}

export type ReportPageInfo = { totalRows: number; page: number; pageSize: number }

// FR-9.1 Daily register

export type DailyRegisterRow = {
  date: string
  employee: ReportEmployee
  shiftCode: string | null
  dayType: DayType
  status: AttendanceStatusName
  firstInLocal: string | null
  lastOutLocal: string | null
  workedMinutes: number
  lateInMinutes: number
  earlyOutMinutes: number
  otMinutes: number
  isRegularized: boolean
  hasAnomaly: boolean
  anomalyNote: string | null
}

export type DailyRegisterTotals = {
  days: number
  present: number
  absent: number
  halfDay: number
  onLeave: number
  weeklyOff: number
  holiday: number
  pending: number
  lateDays: number
  anomalies: number
  workedMinutes: number
  otMinutes: number
}

export type DailyRegisterReport = {
  fromDate: string
  toDate: string
  department: string | null
  paging: ReportPageInfo
  rows: DailyRegisterRow[]
  totals: DailyRegisterTotals
}

// FR-9.2 Muster roll

/** The muster roll's letter codes (§4.2): L is present but late; null = not processed or not employed. */
export type MusterCode = "P" | "L" | "HD" | "A" | "LV" | "WO" | "H" | "PN"

export type MusterRollTotals = {
  /** Every present day, late ones included. */
  present: number
  /** The present days that were late. */
  late: number
  halfDay: number
  absent: number
  leave: number
  weeklyOff: number
  holiday: number
  pending: number
  notProcessed: number
  /** Present, paid leave, weekly offs and holidays count 1; half days ½; with half-day leave, the leave half counts only if the leave is paid (BR-11). */
  paid: number
  workedMinutes: number
  otMinutes: number
}

export type MusterRollRow = { employee: ReportEmployee; days: (MusterCode | null)[]; totals: MusterRollTotals }

export type MusterRollReport = {
  year: number
  month: number
  department: string | null
  dates: string[]
  paging: ReportPageInfo
  rows: MusterRollRow[]
}

// FR-9.3 OT summary

export type OvertimeSummaryLine = {
  dayType: DayType
  multiplier: number
  days: number
  rawMinutes: number
  equivalentMinutes: number
}

export type OvertimeSummaryRow = {
  employee: ReportEmployee
  lines: OvertimeSummaryLine[]
  days: number
  rawMinutes: number
  equivalentMinutes: number
  approvedEquivalentMinutes: number
  payrollReadyEquivalentMinutes: number
  pendingDays: number
  capHeldDays: number
}

export type OvertimeSummaryReport = {
  year: number
  month: number
  department: string | null
  paging: ReportPageInfo
  rows: OvertimeSummaryRow[]
  totals: OvertimeSummaryLine[]
}

// FR-9.4 Late arrival / early departure

export const LateEarlyKinds = ["Both", "Late", "Early"] as const
export type LateEarlyKind = (typeof LateEarlyKinds)[number]

export type LateEarlyRow = {
  date: string
  employee: ReportEmployee
  shiftCode: string | null
  shiftStart: string | null
  shiftEnd: string | null
  firstInLocal: string | null
  lastOutLocal: string | null
  lateInMinutes: number
  earlyOutMinutes: number
}

export type LateEarlyReport = {
  fromDate: string
  toDate: string
  kind: LateEarlyKind
  department: string | null
  paging: ReportPageInfo
  rows: LateEarlyRow[]
  totals: { employees: number; lateDays: number; lateMinutes: number; earlyDays: number; earlyMinutes: number }
}

// FR-9.5 Leave ledger

export type LeaveLedgerEntry = {
  applicationId: string
  appliedAtUtc: string
  fromDate: string
  toDate: string
  daysInYear: number
  status: string
  effect: "Taken" | "Reserved" | "None"
  change: number
  running: number
}

export type LeaveLedgerType = {
  leaveTypeId: string
  code: string
  name: string
  isPaid: boolean
  opening: number
  carriedForward: number
  accrued: number
  adjustment: number
  granted: number
  taken: number
  pending: number
  available: number
  entries: LeaveLedgerEntry[]
}

export type LeaveLedgerReport = {
  year: number
  department: string | null
  paging: ReportPageInfo
  employees: { employee: ReportEmployee; types: LeaveLedgerType[] }[]
}

// FR-9.6 Absenteeism

export type AbsenteeismPoint = {
  year: number
  month: number
  scheduledDays: number
  absentDays: number
  halfDays: number
  leaveDays: number
  /** 0 to 1. */
  rate: number
}

export type AbsenteeismReport = {
  fromDate: string
  toDate: string
  department: string | null
  departments: { departmentId: string; code: string; name: string; months: AbsenteeismPoint[]; total: AbsenteeismPoint }[]
  company: AbsenteeismPoint[]
}

// FR-9.7 Exports

export const ReportFormats = ["Excel", "Pdf"] as const
export type ReportFormat = (typeof ReportFormats)[number]

export type ReportKindName = "DailyRegister" | "MusterRoll" | "OvertimeSummary" | "LateEarly" | "LeaveLedger" | "Absenteeism"

export type ReportExportStatus = "Queued" | "Running" | "Succeeded" | "Failed"

export type ReportExport = {
  id: string
  report: ReportKindName
  format: ReportFormat
  status: ReportExportStatus
  rowCount: number
  requestedAtUtc: string
  finishedAtUtc: string | null
  fileName: string | null
  fileSizeBytes: number | null
  failure: string | null
  downloadPath: string
}

/** What an export request turned into: the file itself, or a background export to wait for. */
export type ExportOutcome = { kind: "file"; fileName: string } | { kind: "queued"; export: ReportExport }

// FR-10 Period lock

export type AttendancePeriodStatus = "Open" | "Processing" | "Locked"

export type AttendancePeriod = {
  year: number
  month: number
  status: AttendancePeriodStatus
  lockedAtUtc: string | null
  lockedBy: string | null
  unlockedAtUtc: string | null
  unlockedBy: string | null
  unlockReason: string | null
  /** The month has ended, so it may be locked while open. */
  canLock: boolean
}
