import { z } from "zod"

import { DayTypes } from "@/lib/api/scheduling-types"

import { name, optionalText, required } from "./fields"
import { m } from "./message"

// Request schemas of Phase 7's screens: Users & Roles (33), Punch Import (34), Audit Log (35), System Settings
// (36) and the dashboards' click-through (12, 18). Each mirrors the API's FluentValidation rules and is
// idempotent, so the BFF parses what the browser parsed.

const flag = z
  .union([z.boolean(), z.enum(["true", "false"])])
  .transform((value) => value === true || value === "true")
  .optional()
const page = z.coerce.number().int().min(1).max(10_000).optional()

// --- Users & Roles (screen 33) ----------------------------------------------------------------------------

/** User.EmailMaxLength, Role.NameMaxLength / DescriptionMaxLength, the reasons' ReasonMaxLength. */
export const USER_EMAIL_MAX = 256
export const ROLE_NAME_MAX = 50
export const ROLE_DESCRIPTION_MAX = 250
export const ADMIN_REASON_MAX = 500
/** ListUsersQuery.MaxPageSize. */
export const USERS_MAX_PAGE_SIZE = 200

export const userListQuerySchema = z.object({
  search: z.string().trim().max(100).optional(),
  roleId: z.guid().optional(),
  isActive: flag,
  page,
  pageSize: z.coerce.number().int().min(1).max(USERS_MAX_PAGE_SIZE).optional(),
})

export const unlinkedEmployeesQuerySchema = z.object({ search: z.string().trim().max(100).optional() })

const roleIds = z
  .array(z.guid())
  .min(1, m("validation.chooseRole"))
  .max(20)

export const createUserSchema = z.object({
  email: z
    .string()
    .trim()
    .min(1, required)
    .pipe(z.email(m("validation.email")).max(USER_EMAIL_MAX, m("validation.tooLong", { max: USER_EMAIL_MAX }))),
  /** Blank: an account with no employee record (an IT admin). */
  employeeId: z
    .string()
    .nullish()
    .transform((value) => value || null)
    .pipe(z.guid().nullable()),
  roleIds,
})

export type CreateUserInput = z.input<typeof createUserSchema>

export const setUserRolesSchema = z.object({ roleIds })

const reason = z
  .string()
  .trim()
  .min(1, m("validation.reasonRequired"))
  .max(ADMIN_REASON_MAX, m("validation.tooLong", { max: ADMIN_REASON_MAX }))

export const deactivateUserSchema = z.object({ reason })

const permissionCodes = z.array(z.string().trim().min(1).max(100)).max(100)

export const roleSchema = z.object({
  name: name(ROLE_NAME_MAX),
  description: optionalText(ROLE_DESCRIPTION_MAX),
})

export type RoleInput = z.input<typeof roleSchema>

export const createRoleSchema = roleSchema.extend({ permissions: permissionCodes })

export const setRolePermissionsSchema = z.object({
  permissions: permissionCodes,
  /** Required by the API when any permission is taken away. */
  reason: optionalText(ADMIN_REASON_MAX),
})

// --- System settings (screen 36) --------------------------------------------------------------------------

export const updateSettingsSchema = z.object({
  values: z
    .record(z.string().trim().min(1).max(100), z.string().trim().max(500))
    .refine((values) => Object.keys(values).length > 0 && Object.keys(values).length <= 50),
})

/** The OT rule form (OvertimeRuleRequest). Mirrors OvertimeRuleRules. */
export const OT_RULE_NAME_MAX = 100
export const overtimeRuleSchema = z
  .object({
    name: name(OT_RULE_NAME_MAX),
    departmentId: z
      .string()
      .nullish()
      .transform((value) => value || null)
      .pipe(z.guid().nullable()),
    dayType: z.enum(DayTypes),
    multiplier: z.coerce
      .number(m("validation.number"))
      .gt(0, m("validation.multiplier"))
      .max(99.99, m("validation.multiplier"))
      .refine((value) => Math.round(value * 100) === value * 100, m("validation.multiplier")),
    minimumMinutes: z.coerce.number(m("validation.number")).int().min(0).max(720, m("validation.minutesBetween", { min: 0, max: 720 })),
    roundingMinutes: z.coerce.number(m("validation.number")).int().min(0).max(240, m("validation.minutesBetween", { min: 0, max: 240 })),
    roundingMode: z.enum(["Down", "Nearest"]),
    dailyCapMinutes: optionalMinutes(24 * 60),
    monthlyCapMinutes: optionalMinutes(31 * 24 * 60),
    requiresPreApproval: z.boolean(),
    effectiveFrom: z.iso.date(m("validation.date")),
    effectiveTo: z
      .string()
      .nullish()
      .transform((value) => value || null)
      .pipe(z.iso.date(m("validation.date")).nullable()),
  })
  .refine((rule) => !rule.effectiveTo || rule.effectiveTo >= rule.effectiveFrom, {
    path: ["effectiveTo"],
    message: m("validation.rangeOrder"),
  })

export type OvertimeRuleInput = z.input<typeof overtimeRuleSchema>

function optionalMinutes(max: number) {
  return z
    .union([z.number(), z.string()])
    .nullish()
    .transform((value) => (value === "" || value === null || value === undefined ? null : Number(value)))
    .pipe(
      z
        .number(m("validation.number"))
        .int(m("validation.number"))
        .min(1, m("validation.minutesBetween", { min: 1, max }))
        .max(max, m("validation.minutesBetween", { min: 1, max }))
        .nullable(),
    )
}

// --- Audit log (screen 35) --------------------------------------------------------------------------------

export const AUDIT_MAX_PAGE_SIZE = 200

export const auditLogListQuerySchema = z
  .object({
    entityName: z.string().trim().max(100).optional(),
    entityId: z.string().trim().max(100).optional(),
    userId: z.string().trim().max(100).optional(),
    action: z.string().trim().max(50).optional(),
    fromUtc: z.iso.datetime().optional(),
    toUtc: z.iso.datetime().optional(),
    page,
    pageSize: z.coerce.number().int().min(1).max(AUDIT_MAX_PAGE_SIZE).optional(),
  })
  .refine((q) => !q.fromUtc || !q.toUtc || q.toUtc >= q.fromUtc, { path: ["toUtc"], message: m("validation.rangeOrder") })

/** Screen 35's URL: the filters, with dates as Asia/Dhaka calendar days. */
export const auditParamsSchema = z.object({
  entity: z.string().max(100).default("").catch(""),
  id: z.string().max(100).default("").catch(""),
  user: z.string().max(100).default("").catch(""),
  action: z.string().max(50).default("").catch(""),
  from: z.iso.date().optional().catch(undefined),
  to: z.iso.date().optional().catch(undefined),
  page: z.coerce.number().int().min(1).default(1).catch(1),
})

export type AuditParams = z.output<typeof auditParamsSchema>

// --- Dashboards (screens 12, 18) --------------------------------------------------------------------------

export const LiveTodayFilters = ["Present", "Late", "Absent", "OnLeave", "NotYetIn"] as const
export type LiveTodayFilter = (typeof LiveTodayFilters)[number]

export const teamDashboardQuerySchema = z.object({ directOnly: flag })

export const liveTodayQuerySchema = z.object({
  kind: z.enum(["Company", "Team"]),
  filter: z.enum(LiveTodayFilters),
  directOnly: flag,
})

/** Screen 12's URL: direct reports (the default) or the whole reporting tree. */
export const teamDashboardParamsSchema = z.object({
  scope: z.enum(["direct", "tree"]).default("direct").catch("direct"),
})

// --- Users & Roles URL (screen 33) ------------------------------------------------------------------------

export const usersParamsSchema = z.object({
  tab: z.enum(["users", "roles"]).default("users").catch("users"),
  q: z.string().max(100).default("").catch(""),
  status: z.enum(["all", "active", "inactive"]).default("all").catch("all"),
  role: z.guid().optional().catch(undefined),
  page: z.coerce.number().int().min(1).default(1).catch(1),
  selected: z.guid().optional().catch(undefined),
})

export type UsersParams = z.output<typeof usersParamsSchema>

// --- Punch import (screen 34) -----------------------------------------------------------------------------

/** PunchImportLimits.MaxFileBytes and the extensions/MIME types the API accepts. */
export const PUNCH_IMPORT_MAX_BYTES = 5 * 1024 * 1024
export const PUNCH_IMPORT_TYPES: Record<string, readonly string[]> = {
  ".csv": ["text/csv", "application/csv", "text/plain", "application/vnd.ms-excel"],
  ".json": ["application/json", "text/json", "text/plain"],
}

export const punchImportQuerySchema = z.object({ dryRun: flag })
export const punchImportFieldsSchema = z.object({})
