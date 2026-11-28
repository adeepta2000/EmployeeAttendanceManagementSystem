import { addDays, format, parseISO } from "date-fns"
import { z } from "zod"

import { AttendanceStatusNames, RegularizationStatuses } from "@/lib/api/attendance-types"
import { todayInBusinessZone } from "@/lib/dates"

import { required } from "./fields"
import { m } from "./message"
import { MAX_RANGE_DAYS, MAX_SELECTED_EMPLOYEES, refineRange } from "./scheduling"

// Request schemas of punch capture, processed attendance and regularizations. Each mirrors the API's
// FluentValidation rules and is idempotent, so the BFF can parse what the browser already parsed.

/** AttendanceRegularization.ReasonMaxLength and CommentMaxLength. */
export const REGULARIZATION_TEXT_MAX = 500

/** ListAttendanceDailyQuery.MaxPageSize. */
export const DAILY_MAX_PAGE_SIZE = 500
export const REGISTER_PAGE_SIZES = [25, 50, 100] as const

/** A query-string flag: "true"/"false" in, a boolean out (z.coerce.boolean would read "false" as true). */
const flag = z
  .union([z.boolean(), z.enum(["true", "false"])])
  .transform((value) => value === true || value === "true")
  .optional()

const page = z.coerce.number().int().min(1).max(100_000).optional()

/** A local Asia/Dhaka date-time without an offset, `yyyy-MM-ddTHH:mm:ss`, as the API's regularization times. */
const localDateTime = z.string().regex(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:00$/, m("validation.time"))

// --- Punch (screen 6) ---------------------------------------------------------------------------------

export const punchSchema = z.object({
  punchType: z.enum(["In", "Out"]),
  source: z.enum(["Web", "Mobile"]),
  latitude: z.number().min(-90).max(90).nullish(),
  longitude: z.number().min(-180).max(180).nullish(),
})

export type PunchBody = z.infer<typeof punchSchema>

// --- Processed attendance (screens 5, 7, 19) ---------------------------------------------------------

const dailyFilter = {
  fromDate: z.iso.date(),
  toDate: z.iso.date(),
  employeeId: z.guid().optional(),
  departmentId: z.guid().optional(),
  search: z.string().trim().max(100).optional(),
}

/** Query string of GET /api/attendance/daily. */
export const dailyListQuerySchema = z
  .object({
    ...dailyFilter,
    status: z.enum(AttendanceStatusNames).optional(),
    late: flag,
    anomaly: flag,
    page,
    pageSize: z.coerce.number().int().min(1).max(DAILY_MAX_PAGE_SIZE).optional(),
  })
  .superRefine(refineRange)

/** Query string of GET /api/attendance/daily/summary. */
export const dailySummaryQuerySchema = z.object(dailyFilter).superRefine(refineRange)

/** Query string of GET /api/attendance/day. */
export const attendanceDayQuerySchema = z.object({ employeeId: z.guid(), date: z.iso.date() })

export type DailyListQuery = z.infer<typeof dailyListQuerySchema>
export type DailySummaryQuery = z.infer<typeof dailySummaryQuerySchema>

/**
 * Screen 19's filters as they sit in the URL (§4.5): short names, defaults left out. "late" is a pseudo-status
 * (days with late-in minutes), since the register's status filter is how people look for latecomers.
 */
export const registerParamsSchema = z.object({
  from: z.iso.date().catch(() => todayInBusinessZone()).default(() => todayInBusinessZone()),
  to: z.iso.date().catch(() => todayInBusinessZone()).default(() => todayInBusinessZone()),
  department: z.guid().optional().catch(undefined),
  employee: z.guid().optional().catch(undefined),
  status: z.enum([...AttendanceStatusNames, "Late"]).optional().catch(undefined),
  anomaly: z.enum(["1"]).optional().catch(undefined),
  q: z.string().max(100).default("").catch(""),
  page: z.coerce.number().int().min(1).default(1).catch(1),
  pageSize: z.coerce
    .number()
    .refine((size) => (REGISTER_PAGE_SIZES as readonly number[]).includes(size))
    .default(50)
    .catch(50),
})

export type RegisterParams = z.output<typeof registerParamsSchema>

export function toDailyListQuery(params: RegisterParams): DailyListQuery {
  return {
    fromDate: params.from,
    toDate: params.to,
    departmentId: params.department,
    employeeId: params.employee,
    search: params.q || undefined,
    status: params.status === "Late" ? undefined : params.status,
    late: params.status === "Late" ? true : undefined,
    anomaly: params.anomaly === "1" ? true : undefined,
    page: params.page,
    pageSize: params.pageSize,
  }
}

// --- Processing (screen 21) ---------------------------------------------------------------------------

/** Body of POST /api/attendance/processing and …/preview. */
export const processingSchema = z
  .object({
    fromDate: z.iso.date(m("validation.date")),
    toDate: z.iso.date(m("validation.date")),
    departmentId: z.guid().nullish(),
    employeeIds: z.array(z.guid()).min(1).max(MAX_SELECTED_EMPLOYEES).nullish(),
  })
  .superRefine(refineRange)
  .superRefine((value, ctx) => {
    if (value.departmentId && value.employeeIds) {
      ctx.addIssue({ code: "custom", path: ["employeeIds"], message: m("validation.choose") })
    }
  })

export type ProcessingBody = z.infer<typeof processingSchema>

/** The processing form: a range and who it covers. */
export const processingFormSchema = z
  .object({
    fromDate: z.iso.date(m("validation.date")),
    toDate: z.iso.date(m("validation.date")),
    scope: z.enum(["everyone", "department", "employee"]),
    departmentId: z.string(),
    employeeId: z.string(),
  })
  .superRefine(refineRange)
  .superRefine((value, ctx) => {
    if (value.toDate > todayInBusinessZone()) {
      ctx.addIssue({ code: "custom", path: ["toDate"], message: m("validation.notFuture") })
    }
    if (value.scope === "department" && !value.departmentId) {
      ctx.addIssue({ code: "custom", path: ["departmentId"], message: m("validation.choose") })
    }
    if (value.scope === "employee" && !value.employeeId) {
      ctx.addIssue({ code: "custom", path: ["employeeId"], message: m("validation.choose") })
    }
  })

export type ProcessingForm = z.infer<typeof processingFormSchema>

export function toProcessingBody(form: ProcessingForm): ProcessingBody {
  return {
    fromDate: form.fromDate,
    toDate: form.toDate,
    departmentId: form.scope === "department" ? form.departmentId : null,
    employeeIds: form.scope === "employee" ? [form.employeeId] : null,
  }
}

export const runListQuerySchema = z.object({
  page,
  pageSize: z.coerce.number().int().min(1).max(50).optional(),
})

// --- Regularizations (screens 11, 22) -----------------------------------------------------------------

const reason = z
  .string()
  .trim()
  .min(1, required)
  .max(REGULARIZATION_TEXT_MAX, m("validation.tooLong", { max: REGULARIZATION_TEXT_MAX }))

/** Body of POST /api/regularizations. */
export const raiseRegularizationSchema = z.object({
  attendanceDate: z.iso.date(),
  requestedInLocal: localDateTime.nullable(),
  requestedOutLocal: localDateTime.nullable(),
  reason,
})

/** Body of PUT /api/regularizations/{id}. */
export const updateRegularizationSchema = raiseRegularizationSchema.omit({ attendanceDate: true })

/** Body of POST …/approve: an optional comment. */
export const approveRegularizationSchema = z.object({
  comment: z
    .string()
    .trim()
    .max(REGULARIZATION_TEXT_MAX, m("validation.tooLong", { max: REGULARIZATION_TEXT_MAX }))
    .nullish()
    .transform((value) => value || null),
})

/** Body of POST …/reject: the reason is required (§4.5: destructive actions take a typed reason). */
export const rejectRegularizationSchema = z.object({ comment: reason })

export const regularizationListQuerySchema = z
  .object({
    employeeId: z.guid().optional(),
    status: z.enum(RegularizationStatuses).optional(),
    fromDate: z.iso.date().optional(),
    toDate: z.iso.date().optional(),
    page,
    pageSize: z.coerce.number().int().min(1).max(200).optional(),
  })

export type RegularizationListQuery = z.infer<typeof regularizationListQuerySchema>

/**
 * The raise/edit form: times of day, with the out time optionally on the next day (night shifts). Mirrors
 * RegularizationTimes.FindProblem: at least one time, out after in and at most 24 hours later, not in the future.
 */
export const regularizationFormSchema = z
  .object({
    attendanceDate: z.iso.date(m("validation.date")),
    inTime: z.string(),
    outTime: z.string(),
    outNextDay: z.boolean(),
    reason,
  })
  .superRefine((value, ctx) => {
    const time = /^([01]\d|2[0-3]):[0-5]\d$/
    if (value.inTime && !time.test(value.inTime)) ctx.addIssue({ code: "custom", path: ["inTime"], message: m("validation.time") })
    if (value.outTime && !time.test(value.outTime)) ctx.addIssue({ code: "custom", path: ["outTime"], message: m("validation.time") })
    if (!value.inTime && !value.outTime) {
      ctx.addIssue({ code: "custom", path: ["inTime"], message: m("validation.regularizationTimes") })
    }
    if (value.attendanceDate > todayInBusinessZone()) {
      ctx.addIssue({ code: "custom", path: ["attendanceDate"], message: m("validation.notFuture") })
    }
    const body = toRegularizationTimes(value)
    if (body.requestedInLocal && body.requestedOutLocal && body.requestedOutLocal <= body.requestedInLocal) {
      ctx.addIssue({ code: "custom", path: ["outTime"], message: m("validation.outAfterIn") })
    }
  })

export type RegularizationForm = z.infer<typeof regularizationFormSchema>

export function toRegularizationTimes(form: Pick<RegularizationForm, "attendanceDate" | "inTime" | "outTime" | "outNextDay">) {
  const outDate = form.outNextDay ? addOneDay(form.attendanceDate) : form.attendanceDate
  return {
    requestedInLocal: form.inTime ? `${form.attendanceDate}T${form.inTime}:00` : null,
    requestedOutLocal: form.outTime ? `${outDate}T${form.outTime}:00` : null,
  }
}

/** `yyyy-MM-dd` plus a day: a calendar date, so parsed and formatted in the same (local) zone. */
function addOneDay(date: string): string {
  return format(addDays(parseISO(date), 1), "yyyy-MM-dd")
}

export { MAX_RANGE_DAYS }
