import { differenceInCalendarDays, parseISO } from "date-fns"
import { z } from "zod"

import { LeaveApplicationStatuses } from "@/lib/api/leave-types"

import { code, name, required, requiredId } from "./fields"
import { m } from "./message"

// Request schemas of the leave module (screens 8, 9, 14, 24, 31). Each mirrors the API's FluentValidation
// rules (Application/Leave) and is idempotent, so the BFF parses what the browser already parsed.

/** LeaveType.MaxDays, MaxNoticeDays; LeaveYear.Earliest/Latest; LeaveDayCounter.MaxRangeDays. */
export const LEAVE_MAX_DAYS = 999.99
export const LEAVE_MAX_NOTICE_DAYS = 365
export const LEAVE_EARLIEST_YEAR = 2000
export const LEAVE_LATEST_YEAR = 2099
export const LEAVE_MAX_RANGE_DAYS = 366
/** LeaveApplication.ReasonMaxLength and CommentMaxLength. */
export const LEAVE_REASON_MAX = 1000
export const LEAVE_COMMENT_MAX = 500
/** LeaveAttachmentRules: a PDF, PNG or JPEG of at most 5 MB. */
export const LEAVE_ATTACHMENT_MAX_BYTES = 5 * 1024 * 1024
export const LEAVE_ATTACHMENT_TYPES: Record<string, readonly string[]> = {
  ".pdf": ["application/pdf"],
  ".png": ["image/png"],
  ".jpg": ["image/jpeg"],
  ".jpeg": ["image/jpeg"],
}
export const LEAVE_ATTACHMENT_ACCEPT = ".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg"
/** ListLeaveApplicationsQuery.MaxPageSize, ListLeaveBalancesQuery.MaxPageSize. */
export const LEAVE_MAX_PAGE_SIZE = 200

const flag = z
  .union([z.boolean(), z.enum(["true", "false"])])
  .transform((value) => value === true || value === "true")
const optionalFlag = flag.optional()
const page = z.coerce.number().int().min(1).max(100_000).optional()
const pageSize = z.coerce.number().int().min(1).max(LEAVE_MAX_PAGE_SIZE).optional()
const year = z.coerce.number().int().min(LEAVE_EARLIEST_YEAR).max(LEAVE_LATEST_YEAR)
const leaveDate = z
  .string()
  .trim()
  .min(1, required)
  .pipe(z.iso.date(m("validation.date")))
  .refine((value) => value >= `${LEAVE_EARLIEST_YEAR}-01-01` && value <= `${LEAVE_LATEST_YEAR}-12-31`, m("validation.scheduleDate"))

/** Days in a number field: the form holds text, the BFF gets numbers, and both parse. */
function dayNumber({ halfSteps = false, signed = false }: { halfSteps?: boolean; signed?: boolean }) {
  const message = halfSteps
    ? m("validation.halfDays", { max: LEAVE_MAX_DAYS })
    : signed
      ? m("validation.signedDays", { max: LEAVE_MAX_DAYS })
      : m("validation.days", { max: LEAVE_MAX_DAYS })
  return z
    .number(message)
    .min(signed ? -LEAVE_MAX_DAYS : 0, message)
    .max(LEAVE_MAX_DAYS, message)
    .refine((value) => (halfSteps ? value > 0 && (value * 2) % 1 === 0 : Math.abs(Math.round(value * 100) - value * 100) < 1e-6), message)
}

const numberText = z.union([z.number(), z.string().trim(), z.null(), z.undefined()])
const isBlank = (value: unknown) => value === "" || value === null || value === undefined

const days = (options: { halfSteps?: boolean; signed?: boolean } = {}) =>
  numberText.refine((value) => !isBlank(value), required).transform(Number).pipe(dayNumber(options))

/** Blank is `null`: no limit. */
const optionalDays = (options: { halfSteps?: boolean } = {}) =>
  numberText.transform((value) => (isBlank(value) ? null : Number(value))).pipe(dayNumber(options).nullable())

const wholeNumberValue = (min: number, max: number) => {
  const message = m("validation.wholeBetween", { min, max })
  return z.number(message).int(message).min(min, message).max(max, message)
}

const wholeNumber = (min: number, max: number) =>
  numberText.refine((value) => !isBlank(value), required).transform(Number).pipe(wholeNumberValue(min, max))

/** Blank is `null`. */
const optionalWholeNumber = (min: number, max: number) =>
  numberText.transform((value) => (isBlank(value) ? null : Number(value))).pipe(wholeNumberValue(min, max).nullable())

// --- Leave types (screen 31) --------------------------------------------------------------------------

/** POST/PUT /api/leave-types: the policy of FR-6.1, cross-checked as LeaveTypeRules does. */
export const leaveTypeSchema = z
  .object({
    code: code(30),
    name: name(100),
    annualEntitlementDays: days(),
    isPaid: z.boolean(),
    allowCarryForward: z.boolean(),
    maxCarryForwardDays: days(),
    requiresAttachment: z.boolean(),
    attachmentRequiredAfterDays: optionalWholeNumber(0, 999),
    minDaysPerApplication: optionalDays({ halfSteps: true }),
    maxDaysPerApplication: optionalDays({ halfSteps: true }),
    noticeDays: wholeNumber(0, LEAVE_MAX_NOTICE_DAYS),
    allowHalfDay: z.boolean(),
    requiresHrApproval: z.boolean(),
  })
  .superRefine((type, ctx) => {
    const issue = (path: keyof typeof type, message: string) => ctx.addIssue({ code: "custom", path: [path], message })
    if (!type.allowCarryForward && type.maxCarryForwardDays !== 0) issue("maxCarryForwardDays", m("validation.carryForwardOff"))
    if (!type.requiresAttachment && type.attachmentRequiredAfterDays !== null) {
      issue("attachmentRequiredAfterDays", m("validation.attachmentThresholdOff"))
    }
    if (type.minDaysPerApplication !== null && type.maxDaysPerApplication !== null && type.maxDaysPerApplication < type.minDaysPerApplication) {
      issue("maxDaysPerApplication", m("validation.maxBelowMin"))
    }
    if (!type.allowHalfDay && type.minDaysPerApplication !== null && type.minDaysPerApplication % 1 !== 0) {
      issue("minDaysPerApplication", m("validation.minWholeDays"))
    }
  })

export type LeaveTypeInput = z.input<typeof leaveTypeSchema>
export type LeaveTypeOutput = z.output<typeof leaveTypeSchema>

// --- Balances (screens 8, 24) -------------------------------------------------------------------------

/** Query string of GET /api/leave-balances. */
export const leaveBalanceListQuerySchema = z.object({
  year,
  employeeId: z.guid().optional(),
  leaveTypeId: z.guid().optional(),
  page,
  pageSize,
})

export type LeaveBalanceListQuery = z.output<typeof leaveBalanceListQuerySchema>

/** PUT /api/leave-balances: the granted days; taken and pending move only with applications (BR-13). */
export const setLeaveBalanceSchema = z.object({
  employeeId: requiredId,
  leaveTypeId: requiredId,
  year,
  openingDays: days(),
  accruedDays: days(),
  carriedForwardDays: days(),
  adjustmentDays: days({ signed: true }),
})

export type SetLeaveBalanceInput = z.input<typeof setLeaveBalanceSchema>
export type SetLeaveBalanceOutput = z.output<typeof setLeaveBalanceSchema>

/** POST /api/leave-balances/initialize. */
export const initializeLeaveBalancesSchema = z.object({
  year,
  leaveTypeId: z
    .string()
    .nullish()
    .transform((value) => value || null)
    .pipe(z.guid().nullable()),
})

// --- Applications (screens 8, 9, 14, 24) --------------------------------------------------------------

/** Query string of GET /api/leave-applications. */
export const leaveApplicationListQuerySchema = z
  .object({
    employeeId: z.guid().optional(),
    status: z.enum(LeaveApplicationStatuses).optional(),
    leaveTypeId: z.guid().optional(),
    fromDate: z.iso.date().optional(),
    toDate: z.iso.date().optional(),
    awaitingMe: optionalFlag,
    page,
    pageSize,
  })
  .refine((query) => !query.fromDate || !query.toDate || query.toDate >= query.fromDate, {
    path: ["toDate"],
    message: m("validation.rangeOrder"),
  })

export type LeaveApplicationListQuery = z.output<typeof leaveApplicationListQuerySchema>

const leaveRange = {
  leaveTypeId: requiredId,
  fromDate: leaveDate,
  toDate: leaveDate,
  isHalfDayStart: flag,
  isHalfDayEnd: flag,
}

function refineLeaveRange(value: { fromDate: string; toDate: string; isHalfDayStart: boolean; isHalfDayEnd: boolean }, ctx: z.RefinementCtx) {
  if (value.toDate < value.fromDate) {
    ctx.addIssue({ code: "custom", path: ["toDate"], message: m("validation.rangeOrder") })
    return
  }
  if (differenceInCalendarDays(parseISO(value.toDate), parseISO(value.fromDate)) + 1 > LEAVE_MAX_RANGE_DAYS) {
    ctx.addIssue({ code: "custom", path: ["toDate"], message: m("validation.rangeTooLong", { max: LEAVE_MAX_RANGE_DAYS }) })
  }
  if (value.fromDate === value.toDate && value.isHalfDayStart && value.isHalfDayEnd) {
    ctx.addIssue({ code: "custom", path: ["isHalfDayEnd"], message: m("validation.oneHalfOnly") })
  }
}

/** POST /api/leave-applications/preview: the same fields as the application, without reason and attachment. */
export const leavePreviewSchema = z.object(leaveRange).superRefine(refineLeaveRange)

export type LeavePreviewBody = z.output<typeof leavePreviewSchema>

/** The multipart fields of POST /api/leave-applications (the attachment is checked on its own). */
export const leaveSubmitFieldsSchema = z
  .object({
    ...leaveRange,
    reason: z
      .string()
      .trim()
      .min(1, required)
      .max(LEAVE_REASON_MAX, m("validation.tooLong", { max: LEAVE_REASON_MAX })),
  })
  .superRefine(refineLeaveRange)

/**
 * The Apply for Leave form. A one-day application has one half-day choice (morning or afternoon off); a
 * longer one a half day at either end. `halfDay` maps onto the API's two flags (`toLeaveFlags`).
 */
export const applyLeaveFormSchema = z
  .object({
    leaveTypeId: requiredId,
    fromDate: leaveDate,
    toDate: leaveDate,
    /** One-day applications: "full", "firstHalf" (back at mid-shift) or "secondHalf" (off from mid-shift). */
    singleDay: z.enum(["full", "firstHalf", "secondHalf"]),
    halfDayStart: z.boolean(),
    halfDayEnd: z.boolean(),
    reason: z
      .string()
      .trim()
      .min(1, required)
      .max(LEAVE_REASON_MAX, m("validation.tooLong", { max: LEAVE_REASON_MAX })),
  })
  .superRefine((value, ctx) => refineLeaveRange({ ...value, ...toLeaveFlags(value) }, ctx))

export type ApplyLeaveForm = z.input<typeof applyLeaveFormSchema>

/**
 * The form's half-day choices as the API's flags. A half day on the first day is the afternoon off
 * (SecondHalf, `isHalfDayStart`); on the last day, the morning off (FirstHalf, `isHalfDayEnd`).
 */
export function toLeaveFlags(form: Pick<ApplyLeaveForm, "fromDate" | "toDate" | "singleDay" | "halfDayStart" | "halfDayEnd">) {
  if (form.fromDate && form.fromDate === form.toDate) {
    return { isHalfDayStart: form.singleDay === "secondHalf", isHalfDayEnd: form.singleDay === "firstHalf" }
  }
  return { isHalfDayStart: form.halfDayStart, isHalfDayEnd: form.halfDayEnd }
}

/** The attachment's extension and type (the API checks its magic bytes too). Returns a message key, or null. */
export function attachmentProblem(file: { name: string; type: string; size: number }): string | null {
  const dot = file.name.lastIndexOf(".")
  const extension = dot === -1 ? "" : file.name.slice(dot).toLowerCase()
  const types = LEAVE_ATTACHMENT_TYPES[extension]
  if (!types || (file.type && !types.includes(file.type.toLowerCase()))) return m("validation.attachmentType")
  if (file.size < 1 || file.size > LEAVE_ATTACHMENT_MAX_BYTES) return m("validation.attachmentSize", { max: 5 })
  return null
}

const comment = z
  .string()
  .trim()
  .max(LEAVE_COMMENT_MAX, m("validation.tooLong", { max: LEAVE_COMMENT_MAX }))
  .nullish()
  .transform((value) => value || null)

/** POST …/approve: an optional comment. */
export const approveLeaveSchema = z.object({ comment })

/** POST …/reject: the reason is required (§4.5). */
export const rejectLeaveSchema = z.object({
  comment: z
    .string()
    .trim()
    .min(1, m("validation.rejectReason"))
    .max(LEAVE_COMMENT_MAX, m("validation.tooLong", { max: LEAVE_COMMENT_MAX })),
})

/** POST …/cancel: a reason, required (by the API) for approved leave only. */
export const cancelLeaveSchema = z.object({ reason: comment })
