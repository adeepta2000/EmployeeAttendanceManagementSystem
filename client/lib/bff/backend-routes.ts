import { z } from "zod"

import {
  auditLogListQuerySchema,
  createRoleSchema,
  createUserSchema,
  deactivateUserSchema,
  liveTodayQuerySchema,
  overtimeRuleSchema,
  PUNCH_IMPORT_MAX_BYTES,
  PUNCH_IMPORT_TYPES,
  punchImportFieldsSchema,
  punchImportQuerySchema,
  roleSchema,
  setRolePermissionsSchema,
  setUserRolesSchema,
  teamDashboardQuerySchema,
  unlinkedEmployeesQuerySchema,
  updateSettingsSchema,
  userListQuerySchema,
} from "@/lib/schemas/admin"
import {
  approveRegularizationSchema,
  attendanceDayQuerySchema,
  dailyListQuerySchema,
  dailySummaryQuerySchema,
  processingSchema,
  punchSchema,
  raiseRegularizationSchema,
  regularizationListQuerySchema,
  rejectRegularizationSchema,
  runListQuerySchema,
  updateRegularizationSchema,
} from "@/lib/schemas/attendance"

import {
  approveLeaveSchema,
  cancelLeaveSchema,
  initializeLeaveBalancesSchema,
  LEAVE_ATTACHMENT_MAX_BYTES,
  LEAVE_ATTACHMENT_TYPES,
  leaveApplicationListQuerySchema,
  leaveBalanceListQuerySchema,
  leavePreviewSchema,
  leaveSubmitFieldsSchema,
  leaveTypeSchema,
  rejectLeaveSchema,
  setLeaveBalanceSchema,
} from "@/lib/schemas/leave"
import {
  approveOvertimeSchema,
  effectiveOvertimeRuleQuerySchema,
  overrideOvertimeCapSchema,
  overtimeAuthorizationListQuerySchema,
  overtimeRecordListQuerySchema,
  overtimeRuleListQuerySchema,
  raiseOvertimeAuthorizationsSchema,
  rejectOvertimeSchema,
  updateOvertimeAuthorizationSchema,
} from "@/lib/schemas/overtime"
import {
  absenteeismExportSchema,
  absenteeismReportQuerySchema,
  dailyRegisterExportSchema,
  dailyRegisterReportQuerySchema,
  lateEarlyExportSchema,
  lateEarlyReportQuerySchema,
  leaveLedgerExportSchema,
  leaveLedgerReportQuerySchema,
  monthExportSchema,
  monthReportQuerySchema,
  notificationListQuerySchema,
  periodListQuerySchema,
  reportExportListQuerySchema,
  unlockPeriodSchema,
} from "@/lib/schemas/reports"
import {
  activeFilterQuerySchema,
  deactivateEmployeeSchema,
  departmentSchema,
  designationSchema,
  employeeListQuerySchema,
  employeeSchema,
} from "@/lib/schemas/organization"
import {
  assignRosterSchema,
  bulkRosterSchema,
  clearRosterSchema,
  employeeCalendarQuerySchema,
  employeeScheduleSchema,
  holidayListQuerySchema,
  holidaySchema,
  renameWeeklyOffPatternSchema,
  shiftSchema,
  teamCalendarQuerySchema,
  weeklyOffPatternSchema,
} from "@/lib/schemas/scheduling"

/**
 * Every API route the browser may reach through /api/backend (app/api/backend/[...path]/route.ts), with
 * the schemas its input must pass first. Anything not listed is a 404 from the BFF, so a new API endpoint
 * is unreachable from the browser until it is added here with its validation.
 *
 * Bodies and query strings are re-serialized from the parsed values, so fields a schema doesn't know
 * never reach the API (mass assignment, §2.6). `:id` segments must be PublicIds (GUIDs).
 */
export type BackendRoute = {
  method: "GET" | "POST" | "PUT" | "DELETE"
  pattern: string
  query?: z.ZodType<Record<string, unknown>>
  body?: z.ZodType
  /**
   * A multipart/form-data body instead of JSON: its text fields must pass `fields`, and the one file
   * allowed must pass `file` (extension, MIME type, size). It is rebuilt from the parsed values before
   * it goes on, like a JSON body.
   */
  multipart?: { fields: z.ZodType<Record<string, unknown>>; file: MultipartFile }
}

export type MultipartFile = {
  /** The form field that carries the file. */
  name: string
  maxBytes: number
  /** Allowed extensions (lower case, with the dot) and the MIME types each may be sent as. */
  types: Record<string, readonly string[]>
  /** The refusal for a file of another type or too large; the leave attachment's wording by default. */
  typeMessage?: string
  sizeMessage?: string
  /** The name the file goes on with (plus its extension); `attachment` by default. */
  storedName?: string
}

const routes: BackendRoute[] = [
  { method: "GET", pattern: "employees", query: employeeListQuerySchema },
  { method: "POST", pattern: "employees", body: employeeSchema },
  { method: "GET", pattern: "employees/:id" },
  { method: "PUT", pattern: "employees/:id", body: employeeSchema },
  { method: "POST", pattern: "employees/:id/deactivate", body: deactivateEmployeeSchema },
  { method: "POST", pattern: "employees/:id/reactivate" },
  // Screen 27's Shift tab: the default shift and weekly-off pattern, and how each date resolves.
  { method: "GET", pattern: "employees/:id/schedule" },
  { method: "PUT", pattern: "employees/:id/schedule", body: employeeScheduleSchema },
  { method: "GET", pattern: "employees/:id/calendar", query: employeeCalendarQuerySchema },

  { method: "GET", pattern: "departments", query: activeFilterQuerySchema },
  { method: "POST", pattern: "departments", body: departmentSchema },
  { method: "GET", pattern: "departments/:id" },
  { method: "PUT", pattern: "departments/:id", body: departmentSchema },
  { method: "POST", pattern: "departments/:id/deactivate" },
  { method: "POST", pattern: "departments/:id/activate" },

  { method: "GET", pattern: "designations", query: activeFilterQuerySchema },
  { method: "POST", pattern: "designations", body: designationSchema },
  { method: "GET", pattern: "designations/:id" },
  { method: "PUT", pattern: "designations/:id", body: designationSchema },
  { method: "POST", pattern: "designations/:id/deactivate" },
  { method: "POST", pattern: "designations/:id/activate" },

  // Work locations are read here only to fill the employee form and holiday locations; screen 28 doesn't edit them.
  { method: "GET", pattern: "work-locations", query: activeFilterQuerySchema },

  // Scheduling (Phase 2): screens 16, 29, 30 and 32.
  { method: "GET", pattern: "shifts", query: activeFilterQuerySchema },
  { method: "POST", pattern: "shifts", body: shiftSchema },
  { method: "GET", pattern: "shifts/:id" },
  { method: "PUT", pattern: "shifts/:id", body: shiftSchema },
  { method: "POST", pattern: "shifts/:id/deactivate" },
  { method: "POST", pattern: "shifts/:id/activate" },

  { method: "GET", pattern: "weekly-off-patterns", query: activeFilterQuerySchema },
  { method: "POST", pattern: "weekly-off-patterns", body: weeklyOffPatternSchema },
  { method: "GET", pattern: "weekly-off-patterns/:id" },
  // The days are fixed at creation, so an update is a rename.
  { method: "PUT", pattern: "weekly-off-patterns/:id", body: renameWeeklyOffPatternSchema },
  { method: "POST", pattern: "weekly-off-patterns/:id/deactivate" },
  { method: "POST", pattern: "weekly-off-patterns/:id/activate" },

  { method: "GET", pattern: "holidays", query: holidayListQuerySchema },
  { method: "POST", pattern: "holidays", body: holidaySchema },
  { method: "GET", pattern: "holidays/:id" },
  { method: "PUT", pattern: "holidays/:id", body: holidaySchema },
  { method: "DELETE", pattern: "holidays/:id" },

  { method: "GET", pattern: "rosters/calendar", query: teamCalendarQuerySchema },
  { method: "POST", pattern: "rosters/assign", body: assignRosterSchema },
  { method: "POST", pattern: "rosters/clear", body: clearRosterSchema },
  { method: "POST", pattern: "rosters/bulk", body: bulkRosterSchema },

  // Attendance (Phase 3): screens 5, 6, 7, 11, 19, 21 and 22.
  { method: "GET", pattern: "punches/me" },
  { method: "POST", pattern: "punches", body: punchSchema },
  { method: "GET", pattern: "attendance/daily", query: dailyListQuerySchema },
  { method: "GET", pattern: "attendance/daily/summary", query: dailySummaryQuerySchema },
  { method: "GET", pattern: "attendance/day", query: attendanceDayQuerySchema },
  { method: "POST", pattern: "attendance/processing/preview", body: processingSchema },
  { method: "POST", pattern: "attendance/processing", body: processingSchema },
  { method: "GET", pattern: "attendance/processing/runs", query: runListQuerySchema },
  { method: "GET", pattern: "attendance/processing/runs/:id" },
  { method: "GET", pattern: "regularizations", query: regularizationListQuerySchema },
  { method: "POST", pattern: "regularizations", body: raiseRegularizationSchema },
  { method: "GET", pattern: "regularizations/:id" },
  { method: "PUT", pattern: "regularizations/:id", body: updateRegularizationSchema },
  { method: "POST", pattern: "regularizations/:id/cancel" },
  { method: "POST", pattern: "regularizations/:id/approve", body: approveRegularizationSchema },
  { method: "POST", pattern: "regularizations/:id/reject", body: rejectRegularizationSchema },

  // Leave (Phase 4): screens 8, 9, 14, 24 and 31.
  { method: "GET", pattern: "leave-types", query: activeFilterQuerySchema },
  { method: "POST", pattern: "leave-types", body: leaveTypeSchema },
  { method: "GET", pattern: "leave-types/:id" },
  { method: "PUT", pattern: "leave-types/:id", body: leaveTypeSchema },
  { method: "POST", pattern: "leave-types/:id/deactivate" },
  { method: "POST", pattern: "leave-types/:id/activate" },
  { method: "GET", pattern: "leave-balances", query: leaveBalanceListQuerySchema },
  { method: "PUT", pattern: "leave-balances", body: setLeaveBalanceSchema },
  { method: "POST", pattern: "leave-balances/initialize", body: initializeLeaveBalancesSchema },
  { method: "GET", pattern: "leave-applications", query: leaveApplicationListQuerySchema },
  { method: "POST", pattern: "leave-applications/preview", body: leavePreviewSchema },
  {
    method: "POST",
    pattern: "leave-applications",
    multipart: {
      fields: leaveSubmitFieldsSchema,
      file: { name: "attachment", maxBytes: LEAVE_ATTACHMENT_MAX_BYTES, types: LEAVE_ATTACHMENT_TYPES },
    },
  },
  { method: "GET", pattern: "leave-applications/:id" },
  // The supporting document streams through as-is (content-type and content-disposition pass back).
  { method: "GET", pattern: "leave-applications/:id/attachment" },
  { method: "POST", pattern: "leave-applications/:id/approve", body: approveLeaveSchema },
  { method: "POST", pattern: "leave-applications/:id/reject", body: rejectLeaveSchema },
  { method: "POST", pattern: "leave-applications/:id/cancel", body: cancelLeaveSchema },

  // Overtime (Phase 5): screens 10, 14's Overtime tab, 17 and 23; the rules are edited on System Settings (36).
  { method: "GET", pattern: "overtime-rules", query: overtimeRuleListQuerySchema },
  { method: "GET", pattern: "overtime-rules/effective", query: effectiveOvertimeRuleQuerySchema },
  { method: "POST", pattern: "overtime-rules", body: overtimeRuleSchema },
  { method: "PUT", pattern: "overtime-rules/:id", body: overtimeRuleSchema },
  { method: "POST", pattern: "overtime-rules/:id/deactivate" },
  { method: "POST", pattern: "overtime-rules/:id/activate" },
  { method: "GET", pattern: "overtime-authorizations", query: overtimeAuthorizationListQuerySchema },
  { method: "POST", pattern: "overtime-authorizations/bulk", body: raiseOvertimeAuthorizationsSchema },
  { method: "PUT", pattern: "overtime-authorizations/:id", body: updateOvertimeAuthorizationSchema },
  { method: "POST", pattern: "overtime-authorizations/:id/cancel" },
  { method: "GET", pattern: "overtime-records", query: overtimeRecordListQuerySchema },
  { method: "GET", pattern: "overtime-records/:id" },
  { method: "POST", pattern: "overtime-records/:id/approve", body: approveOvertimeSchema },
  { method: "POST", pattern: "overtime-records/:id/reject", body: rejectOvertimeSchema },
  { method: "POST", pattern: "overtime-records/:id/override-cap", body: overrideOvertimeCapSchema },

  // Reports (FR-9, screens 20 and 37). GETs are the on-screen report, POST …/export the Excel/PDF file
  // (200 with the file) or a background export (202).
  { method: "GET", pattern: "reports/daily-register", query: dailyRegisterReportQuerySchema },
  { method: "GET", pattern: "reports/muster-roll", query: monthReportQuerySchema },
  { method: "GET", pattern: "reports/overtime-summary", query: monthReportQuerySchema },
  { method: "GET", pattern: "reports/late-early", query: lateEarlyReportQuerySchema },
  { method: "GET", pattern: "reports/leave-ledger", query: leaveLedgerReportQuerySchema },
  { method: "GET", pattern: "reports/absenteeism", query: absenteeismReportQuerySchema },
  { method: "POST", pattern: "reports/daily-register/export", body: dailyRegisterExportSchema },
  { method: "POST", pattern: "reports/muster-roll/export", body: monthExportSchema },
  { method: "POST", pattern: "reports/overtime-summary/export", body: monthExportSchema },
  { method: "POST", pattern: "reports/late-early/export", body: lateEarlyExportSchema },
  { method: "POST", pattern: "reports/leave-ledger/export", body: leaveLedgerExportSchema },
  { method: "POST", pattern: "reports/absenteeism/export", body: absenteeismExportSchema },
  // Background exports, the requester's own; the export-ready notification links to the download.
  { method: "GET", pattern: "report-exports", query: reportExportListQuerySchema },
  { method: "GET", pattern: "report-exports/:id" },
  { method: "GET", pattern: "report-exports/:id/download" },
  { method: "GET", pattern: "notifications", query: notificationListQuerySchema },
  { method: "POST", pattern: "notifications/:id/read" },
  // The bell (Phase 7): polled for a bare count; the list loads when it opens.
  { method: "GET", pattern: "notifications/unread-count" },
  { method: "POST", pattern: "notifications/read-all" },

  // Period lock (FR-10, screen 25).
  { method: "GET", pattern: "attendance-periods", query: periodListQuerySchema },
  { method: "POST", pattern: "attendance-periods/:year/:month/lock" },
  { method: "POST", pattern: "attendance-periods/:year/:month/unlock", body: unlockPeriodSchema },

  // Dashboards (spec §4.4, screens 12 and 18), and the people behind today's figures.
  { method: "GET", pattern: "dashboards/company" },
  { method: "GET", pattern: "dashboards/team", query: teamDashboardQuerySchema },
  { method: "GET", pattern: "dashboards/today", query: liveTodayQuerySchema },

  // Punch import (FR-3.3, screen 34): the same file twice, `dryRun=true` to preview, then to commit.
  {
    method: "POST",
    pattern: "punches/import",
    query: punchImportQuerySchema,
    multipart: {
      fields: punchImportFieldsSchema,
      file: {
        name: "file",
        maxBytes: PUNCH_IMPORT_MAX_BYTES,
        types: PUNCH_IMPORT_TYPES,
        typeMessage: "Choose a .csv or .json export from the device.",
        sizeMessage: "Choose a file of at most 5 MB.",
        storedName: "punches",
      },
    },
  },

  // Users & Roles (FR-8.1, FR-8.2, screen 33).
  { method: "GET", pattern: "users", query: userListQuerySchema },
  { method: "GET", pattern: "users/unlinked-employees", query: unlinkedEmployeesQuerySchema },
  { method: "POST", pattern: "users", body: createUserSchema },
  { method: "GET", pattern: "users/:id" },
  { method: "PUT", pattern: "users/:id/roles", body: setUserRolesSchema },
  { method: "POST", pattern: "users/:id/deactivate", body: deactivateUserSchema },
  { method: "POST", pattern: "users/:id/activate" },
  { method: "POST", pattern: "users/:id/unlock" },
  { method: "POST", pattern: "users/:id/password-reset" },
  { method: "GET", pattern: "roles" },
  { method: "GET", pattern: "roles/permissions" },
  { method: "POST", pattern: "roles", body: createRoleSchema },
  { method: "PUT", pattern: "roles/:id", body: roleSchema },
  { method: "PUT", pattern: "roles/:id/permissions", body: setRolePermissionsSchema },

  // Audit log (FR-12.2, screen 35) and System Settings (screen 36).
  { method: "GET", pattern: "audit-logs", query: auditLogListQuerySchema },
  { method: "GET", pattern: "settings" },
  { method: "PUT", pattern: "settings", body: updateSettingsSchema },
]

/** What each `:name` segment of a pattern must be: PublicIds are GUIDs; a period is a year and a month. */
const segmentRules: Record<string, z.ZodType> = {
  ":id": z.guid(),
  ":year": z.string().regex(/^20\d{2}$/),
  ":month": z.string().regex(/^([1-9]|1[0-2])$/),
}

export function matchBackendRoute(method: string, segments: string[]): BackendRoute | null {
  return (
    routes.find((route) => {
      if (route.method !== method) return false
      const parts = route.pattern.split("/")
      return (
        parts.length === segments.length &&
        parts.every((part, i) => {
          const rule = segmentRules[part]
          return rule ? rule.safeParse(segments[i]).success : part === segments[i]
        })
      )
    }) ?? null
  )
}

export function toQueryString(values: Record<string, unknown>): string {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(values)) {
    if (value !== undefined && value !== null && value !== "") params.set(key, String(value))
  }
  const query = params.toString()
  return query ? `?${query}` : ""
}

/** Zod issues keyed by field, in the shape of the API's validation errors. */
export function issuesByField(error: z.ZodError): Record<string, string[]> {
  const errors: Record<string, string[]> = {}
  for (const issue of error.issues) {
    const field = issue.path.join(".") || "$"
    ;(errors[field] ??= []).push(issue.message)
  }
  return errors
}
