import { differenceInCalendarDays, endOfMonth, format, parseISO, startOfMonth, subMonths } from "date-fns"
import { z } from "zod"

import { AttendanceStatusNames } from "@/lib/api/attendance-types"
import { LateEarlyKinds, ReportFormats } from "@/lib/api/report-types"
import { todayInBusinessZone } from "@/lib/dates"

import { m } from "./message"

// Request schemas of the reports (FR-9), their exports (FR-9.7) and the period lock (FR-10). They mirror
// the API's validators (ReportLimits, the unlock reason) and are idempotent, so the BFF re-checks what the
// browser already checked.

/** ReportLimits in the API. */
export const ReportLimits = {
  maxPageSize: 500,
  registerMaxDays: 31,
  lateEarlyMaxDays: 92,
  absenteeismMaxDays: 366,
} as const

/** UnlockAttendancePeriodCommand's reason limit. */
export const UNLOCK_REASON_MAX = 500

const year = z.coerce.number().int().min(2000).max(2099)
const monthNumber = z.coerce.number().int().min(1).max(12)
const page = z.coerce.number().int().min(1).max(10_000).optional()
const pageSize = z.coerce.number().int().min(1).max(ReportLimits.maxPageSize).optional()
const department = z.guid().optional()

function maxRange(max: number) {
  return (value: { fromDate: string; toDate: string }, ctx: z.RefinementCtx) => {
    const days = differenceInCalendarDays(parseISO(value.toDate), parseISO(value.fromDate)) + 1
    if (Number.isNaN(days)) return
    if (days < 1) ctx.addIssue({ code: "custom", path: ["toDate"], message: m("validation.rangeOrder") })
    else if (days > max) ctx.addIssue({ code: "custom", path: ["toDate"], message: m("validation.rangeTooLong", { max }) })
  }
}

const range = { fromDate: z.iso.date(), toDate: z.iso.date() }

// --- The six reports' query strings (GET api/reports/…) -------------------------------------------------

export const dailyRegisterReportQuerySchema = z
  .object({ ...range, departmentId: department, status: z.enum(AttendanceStatusNames).optional(), page, pageSize })
  .superRefine(maxRange(ReportLimits.registerMaxDays))

export const monthReportQuerySchema = z.object({ year, month: monthNumber, departmentId: department, page, pageSize })

export const lateEarlyReportQuerySchema = z
  .object({ ...range, departmentId: department, kind: z.enum(LateEarlyKinds).optional(), page, pageSize })
  .superRefine(maxRange(ReportLimits.lateEarlyMaxDays))

export const leaveLedgerReportQuerySchema = z.object({ year, employeeId: z.guid().optional(), departmentId: department, page, pageSize })

export const absenteeismReportQuerySchema = z
  .object({ ...range, departmentId: department })
  .superRefine(maxRange(ReportLimits.absenteeismMaxDays))

// --- Their exports (POST api/reports/…/export): the same filters, no paging, plus the format -----------

const formatField = { format: z.enum(ReportFormats) }

export const dailyRegisterExportSchema = z
  .object({ ...range, departmentId: department, status: z.enum(AttendanceStatusNames).optional(), ...formatField })
  .superRefine(maxRange(ReportLimits.registerMaxDays))

export const monthExportSchema = z.object({ year, month: monthNumber, departmentId: department, ...formatField })

export const lateEarlyExportSchema = z
  .object({ ...range, departmentId: department, kind: z.enum(LateEarlyKinds).optional(), ...formatField })
  .superRefine(maxRange(ReportLimits.lateEarlyMaxDays))

export const leaveLedgerExportSchema = z.object({ year, employeeId: z.guid().optional(), departmentId: department, ...formatField })

export const absenteeismExportSchema = z
  .object({ ...range, departmentId: department, ...formatField })
  .superRefine(maxRange(ReportLimits.absenteeismMaxDays))

export const reportExportListQuerySchema = z.object({ page, pageSize: z.coerce.number().int().min(1).max(100).optional() })

export const notificationListQuerySchema = z.object({
  unreadOnly: z.enum(["true", "false"]).optional(),
  page,
  pageSize: z.coerce.number().int().min(1).max(100).optional(),
})

// --- Period lock ------------------------------------------------------------------------------------------

export const periodListQuerySchema = z.object({ year })

export const unlockPeriodSchema = z.object({
  reason: z
    .string()
    .trim()
    .min(1, m("validation.unlockReason"))
    .max(UNLOCK_REASON_MAX, m("validation.tooLong", { max: UNLOCK_REASON_MAX })),
})

// --- Screen URL state (§4.5) ------------------------------------------------------------------------------

/** `yyyy-MM`, defaulting to the month that last ended: the one HR is closing. */
const monthParam = z
  .string()
  .regex(/^20\d{2}-(0[1-9]|1[0-2])$/)
  .catch(() => lastMonth())
  .default(() => lastMonth())

export function lastMonth(): string {
  return format(subMonths(startOfMonth(parseISO(todayInBusinessZone())), 1), "yyyy-MM")
}

export function thisMonth(): string {
  return todayInBusinessZone().slice(0, 7)
}

/** Screen 20: the month, a department, a name/code filter and the page of 500 employees. */
export const musterParamsSchema = z.object({
  month: z
    .string()
    .regex(/^20\d{2}-(0[1-9]|1[0-2])$/)
    .catch(() => thisMonth())
    .default(() => thisMonth()),
  department: z.guid().optional().catch(undefined),
  q: z.string().max(100).default("").catch(""),
  page: z.coerce.number().int().min(1).default(1).catch(1),
})

export type MusterParams = z.output<typeof musterParamsSchema>

export const ReportIds = ["daily-register", "muster-roll", "overtime-summary", "late-early", "leave-ledger", "absenteeism"] as const
export type ReportId = (typeof ReportIds)[number]

function defaultFrom() {
  return format(startOfMonth(parseISO(todayInBusinessZone())), "yyyy-MM-dd")
}

/** Screen 37: which report, and every parameter any of them takes; each report reads the ones it needs. */
export const reportsParamsSchema = z.object({
  report: z.enum(ReportIds).default("daily-register").catch("daily-register"),
  month: monthParam,
  year: z.coerce
    .number()
    .int()
    .min(2000)
    .max(2099)
    .catch(() => Number(todayInBusinessZone().slice(0, 4)))
    .default(() => Number(todayInBusinessZone().slice(0, 4))),
  from: z.iso.date().catch(() => defaultFrom()).default(() => defaultFrom()),
  to: z.iso.date().catch(() => todayInBusinessZone()).default(() => todayInBusinessZone()),
  department: z.guid().optional().catch(undefined),
  employee: z.guid().optional().catch(undefined),
  status: z.enum(AttendanceStatusNames).optional().catch(undefined),
  kind: z.enum(LateEarlyKinds).default("Both").catch("Both"),
  page: z.coerce.number().int().min(1).default(1).catch(1),
})

export type ReportsParams = z.output<typeof reportsParamsSchema>

/** Screen 25: the year on the board. */
export const periodParamsSchema = z.object({
  year: z.coerce
    .number()
    .int()
    .min(2000)
    .max(2099)
    .catch(() => Number(todayInBusinessZone().slice(0, 4)))
    .default(() => Number(todayInBusinessZone().slice(0, 4))),
})

/** The first and last date of a `yyyy-MM` month. */
export function monthRange(month: string): { from: string; to: string } {
  const first = parseISO(`${month}-01`)
  return { from: format(first, "yyyy-MM-dd"), to: format(endOfMonth(first), "yyyy-MM-dd") }
}
