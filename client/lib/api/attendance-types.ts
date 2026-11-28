import type { DayType, Shift, ShiftRef } from "./scheduling-types"
import type { EmployeeRef, OrgUnitRef } from "./types"

// Response shapes of punch capture and processing (src/Attendance.Application/Capture/CaptureDtos.cs,
// Processing/Daily/AttendanceDailyQueries.cs, Processing/ProcessingRunQueries.cs). Local times are Asia/Dhaka
// wall-clock `yyyy-MM-ddTHH:mm:ss` without an offset; `*Utc` instants end in `Z`.

export const AttendanceStatusNames = ["Present", "Absent", "HalfDay", "OnLeave", "WeeklyOff", "Holiday", "Pending"] as const
export type AttendanceStatusName = (typeof AttendanceStatusNames)[number]

export const PunchTypes = ["In", "Out", "Unknown"] as const
export type PunchType = (typeof PunchTypes)[number]

export type PunchSource = "Web" | "Mobile" | "Device" | "Import" | "Manual"

export type Punch = {
  publicId: string
  employee: EmployeeRef
  punchTimeUtc: string
  punchTimeLocal: string
  punchType: PunchType
  source: PunchSource
  deviceId: string | null
  /** True when checked against the work location's geofence; null when there was none. */
  isWithinGeofence: boolean | null
}

export type Geofence = { latitude: number; longitude: number; radiusMeters: number }

export type MyPunchStatus = {
  employee: EmployeeRef
  /** The server's clock: the punch screen shows this, never the device's. */
  serverTimeUtc: string
  today: string
  dayType: DayType
  holidayName: string | null
  shift: Shift | null
  workLocation: { code: string; name: string; geofence: Geofence | null }
  /** The in punch the caller is punched in with; null when punched out. */
  openPunch: Punch | null
  lastPunch: Punch | null
}

export type AttendanceDaily = {
  publicId: string
  employee: EmployeeRef
  department: OrgUnitRef
  attendanceDate: string
  shift: ShiftRef | null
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
  processedAtUtc: string
}

export type AttendanceDailySummary = {
  days: number
  present: number
  absent: number
  halfDay: number
  onLeave: number
  weeklyOff: number
  holiday: number
  pending: number
  late: number
  anomalies: number
  regularized: number
  workedMinutes: number
  otMinutes: number
}

export const RegularizationStatuses = ["Pending", "Approved", "Rejected", "Cancelled"] as const
export type RegularizationStatus = (typeof RegularizationStatuses)[number]

export type Regularization = {
  publicId: string
  employee: EmployeeRef
  attendanceDate: string
  requestedInLocal: string | null
  requestedOutLocal: string | null
  reason: string
  status: RegularizationStatus
  approver: EmployeeRef | null
  approvedAtUtc: string | null
  approverComment: string | null
  appliedToAttendance: boolean
  createdAt: string
}

export type AttendanceDay = {
  employee: EmployeeRef
  date: string
  dayType: DayType
  holidayName: string | null
  isRostered: boolean
  shift: Shift | null
  windowStartLocal: string
  windowEndLocal: string
  isEmployed: boolean
  processed: AttendanceDaily | null
  punches: Punch[]
  regularizations: Regularization[]
}

export type ProcessingPreview = {
  fromDate: string
  toDate: string
  dateCount: number
  employeeCount: number
  employeeDays: number
  outsideEmploymentDays: number
  alreadyProcessed: number
  lockedDates: string[]
  includesToday: boolean
}

export type ProcessingQueued = { runId: string; jobId: string; fromDate: string; toDate: string; employeeCount: number | null }

export type ProcessingRunStatus = "Queued" | "Running" | "Succeeded" | "Failed"

export type ProcessingRun = {
  publicId: string
  fromDate: string
  toDate: string
  scope: "Everyone" | "Department" | "Employees"
  department: OrgUnitRef | null
  employee: EmployeeRef | null
  requestedEmployeeCount: number | null
  requestedBy: EmployeeRef | null
  isMine: boolean
  status: ProcessingRunStatus
  attempts: number
  queuedAtUtc: string
  startedAtUtc: string | null
  finishedAtUtc: string | null
  totalEmployees: number | null
  totalDays: number | null
  employeesDone: number
  daysDone: number
  created: number
  updated: number
  unchanged: number
  removed: number
  anomalies: number
  pending: number
}
