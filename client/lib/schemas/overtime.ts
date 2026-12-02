import { z } from "zod"

import { OvertimeAuthorizationStatuses, OvertimeRecordOrders, OvertimeRecordStatuses } from "@/lib/api/overtime-types"
import { DayTypes } from "@/lib/api/scheduling-types"

import { required } from "./fields"
import { m } from "./message"

// Request schemas of the overtime module (screens 10, 14's Overtime tab, 17 and 23). Each mirrors the API's
// FluentValidation rules (Application/Overtime) and is idempotent, so the BFF parses what the browser parsed.

/** ListOvertimeRecordsQuery / ListOvertimeAuthorizationsQuery.MaxPageSize. */
export const OVERTIME_MAX_PAGE_SIZE = 200
/** OvertimeAuthorization.MaxMinutes and ReasonMaxLength; OvertimeRecord.CommentMaxLength, OverrideReasonMaxLength. */
export const OT_AUTHORIZATION_MAX_MINUTES = 24 * 60
export const OT_REASON_MAX = 500
export const OT_COMMENT_MAX = 500
/** RaiseOvertimeAuthorizationsCommand.MaxEmployees. */
export const OT_BULK_MAX_EMPLOYEES = 100
/** ScheduleLimits: the dates the API accepts. */
const EARLIEST = "2000-01-01"
const LATEST = "2099-12-31"

const flag = z
  .union([z.boolean(), z.enum(["true", "false"])])
  .transform((value) => value === true || value === "true")
  .optional()
const page = z.coerce.number().int().min(1).max(100_000).optional()
const pageSize = z.coerce.number().int().min(1).max(OVERTIME_MAX_PAGE_SIZE).optional()
const scheduleDate = z
  .string()
  .trim()
  .min(1, required)
  .pipe(z.iso.date(m("validation.date")))
  .refine((value) => value >= EARLIEST && value <= LATEST, m("validation.scheduleDate"))

const rangeOrder = (query: { fromDate?: string; toDate?: string }) => !query.fromDate || !query.toDate || query.toDate >= query.fromDate

export const overtimeRecordListQuerySchema = z
  .object({
    employeeId: z.guid().optional(),
    departmentId: z.guid().optional(),
    search: z.string().trim().max(100).optional(),
    status: z.enum(OvertimeRecordStatuses).optional(),
    fromDate: z.iso.date().optional(),
    toDate: z.iso.date().optional(),
    exceedsCap: flag,
    awaitingOverride: flag,
    payrollReady: flag,
    awaitingMe: flag,
    order: z.enum(OvertimeRecordOrders).optional(),
    page,
    pageSize,
  })
  .refine(rangeOrder, { path: ["toDate"], message: m("validation.rangeOrder") })

export type OvertimeRecordListQuery = z.output<typeof overtimeRecordListQuerySchema>

export const overtimeAuthorizationListQuerySchema = z
  .object({
    employeeId: z.guid().optional(),
    status: z.enum(OvertimeAuthorizationStatuses).optional(),
    fromDate: z.iso.date().optional(),
    toDate: z.iso.date().optional(),
    page,
    pageSize,
  })
  .refine(rangeOrder, { path: ["toDate"], message: m("validation.rangeOrder") })

export type OvertimeAuthorizationListQuery = z.output<typeof overtimeAuthorizationListQuerySchema>

export const effectiveOvertimeRuleQuerySchema = z.object({
  departmentId: z.guid().optional(),
  date: z.iso.date(),
})

export const overtimeRuleListQuerySchema = z.object({
  departmentId: z.guid().optional(),
  companyDefault: flag,
  dayType: z.enum(DayTypes).optional(),
  isActive: flag,
  effectiveOn: z.iso.date().optional(),
})

const minutesMessage = m("validation.minutesBetween", { min: 1, max: OT_AUTHORIZATION_MAX_MINUTES })
const minutes = z.coerce.number(minutesMessage).int(minutesMessage).min(1, minutesMessage).max(OT_AUTHORIZATION_MAX_MINUTES, minutesMessage)

const reason = z.string().trim().min(1, m("validation.otReason")).max(OT_REASON_MAX, m("validation.tooLong", { max: OT_REASON_MAX }))

/** POST /api/overtime-authorizations/bulk: screen 17, one date and reason for a set of team members. */
export const raiseOvertimeAuthorizationsSchema = z.object({
  employeeIds: z
    .array(z.guid())
    .min(1, m("validation.selectEmployees"))
    .max(OT_BULK_MAX_EMPLOYEES, m("validation.tooManyEmployees", { max: OT_BULK_MAX_EMPLOYEES })),
  authorizationDate: scheduleDate,
  authorizedMinutes: minutes,
  reason,
})

export type RaiseOvertimeAuthorizationsOutput = z.output<typeof raiseOvertimeAuthorizationsSchema>

/** PUT /api/overtime-authorizations/{id}: the minutes or the reason, until the day has passed. */
export const updateOvertimeAuthorizationSchema = z.object({ authorizedMinutes: minutes, reason })

/** Approve: an optional comment. */
export const approveOvertimeSchema = z.object({
  comment: z
    .string()
    .nullish()
    .transform((value) => value?.trim() || null)
    .pipe(z.string().max(OT_COMMENT_MAX, m("validation.tooLong", { max: OT_COMMENT_MAX })).nullable()),
})

/** Reject: the reason is required (§4.5). */
export const rejectOvertimeSchema = z.object({
  comment: z.string().trim().min(1, m("validation.rejectReason")).max(OT_COMMENT_MAX, m("validation.tooLong", { max: OT_COMMENT_MAX })),
})

/** Release a record above its cap for payroll (BR-07): the reason is required. */
export const overrideOvertimeCapSchema = z.object({
  reason: z.string().trim().min(1, m("validation.overrideReason")).max(OT_REASON_MAX, m("validation.tooLong", { max: OT_REASON_MAX })),
})
