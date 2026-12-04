// Response shapes of Phase 7's admin screens: Users & Roles (33), Punch Import (34), Audit Log (35) and System
// Settings (36). Mirrors src/Attendance.Application/{Identity/Admin,Capture,Auditing,Settings}.

/** A login account. Never carries the password hash, tokens or internal IDs. */
export type UserAccount = {
  id: string
  email: string
  employee: { id: string; employeeCode: string; fullName: string; departmentName: string | null; isActive: boolean } | null
  roles: { id: string; name: string }[]
  isActive: boolean
  /** Locked after too many failed sign-ins, until `lockoutEndUtc`. */
  isLockedOut: boolean
  lockoutEndUtc: string | null
  mustChangePassword: boolean
  lastLoginUtc: string | null
  createdAt: string
}

/** A role and the permission codes it grants (one column of the matrix). */
export type Role = {
  id: string
  name: string
  description: string | null
  /** One of the built-in roles: its name is fixed, its grants may change. */
  isSystem: boolean
  /** Active accounts holding it. */
  userCount: number
  permissions: string[]
}

/** One permission of the catalog (one row of the matrix). */
export type PermissionInfo = { code: string; module: string; description: string }

export type UnlinkedEmployee = { id: string; employeeCode: string; fullName: string; departmentName: string | null }

// --- Settings ------------------------------------------------------------------------------------------------

export type SystemSetting = {
  key: string
  group: "shiftDefaults" | "notifications"
  dataType: "Integer" | "Boolean"
  value: string
  defaultValue: string
  isDefault: boolean
  description: string
  min: number | null
  max: number | null
}

export type SystemSettings = { timeZone: string; settings: SystemSetting[] }

// --- Audit log -----------------------------------------------------------------------------------------------

export type AuditLogEntry = {
  entityName: string
  entityId: string
  action: string
  oldValues: Record<string, unknown> | null
  newValues: Record<string, unknown> | null
  /** The actor's user PublicId, or `system`. */
  userId: string
  userName: string | null
  ipAddress: string | null
  timestampUtc: string
  correlationId: string | null
}

// --- Punch import --------------------------------------------------------------------------------------------

export type PunchImportError = { rowNumber: number; employeeCode: string | null; column: string | null; message: string }

export type PunchImportPreviewRow = {
  rowNumber: number
  employeeCode: string
  employeeName: string
  /** Asia/Dhaka wall-clock time, `yyyy-MM-ddTHH:mm:ss`. */
  punchTimeLocal: string
  punchType: "In" | "Out" | "Unknown"
  deviceId: string | null
  /** Already stored, or repeated earlier in the file: the commit skips it. */
  isDuplicate: boolean
}

/** A dry run (`dryRun: true`, nothing saved) or a commit; the same counts either way. */
export type PunchImportResult = {
  totalRows: number
  imported: number
  duplicates: number
  failed: number
  errors: PunchImportError[]
  dryRun: boolean
  /** The dates the importable rows cover; null when none would import. */
  fromDate: string | null
  toDate: string | null
  employees: number
  /** The first rows that would import (dry run only; at most 100). */
  preview: PunchImportPreviewRow[] | null
}
