// Response shapes of the dashboards (spec §4.4; screens 12 and 18). Mirrors
// src/Attendance.Application/Dashboards/DashboardQueries.cs. Rates are fractions with four places (0.9312).

/** Today, live from the punches so far: today isn't processed until tonight. `late` is part of `present`. */
export type DashboardToday = {
  /** Working today and not on full-day leave. */
  expected: number
  present: number
  late: number
  onLeave: number
  absent: number
  notYetIn: number
  off: number
}

export type AttendanceTrendPoint = {
  date: string
  present: number
  late: number
  halfDay: number
  absent: number
  onLeave: number
  off: number
  pending: number
  employed: number
  /** (Present + ½ half days) ÷ (present + half days + absent); null on a day with nobody expected. */
  attendanceRate: number | null
}

export type DepartmentAttendance = {
  departmentId: string
  code: string
  name: string
  present: number
  halfDay: number
  absent: number
  onLeave: number
  attendanceRate: number | null
}

export type DashboardAttention = {
  pendingLeave: number
  pendingRegularizations: number
  pendingOvertime: number
  overtimeCapBreaches: number
  anomalies: number
  unprocessedEmployeeDays: number
  unprocessedDates: { date: string; missing: number }[]
  /** The pending OT and cap breaches are counted from this date. */
  overtimeFrom: string
}

export type Dashboard = {
  kind: "Company" | "Team"
  date: string
  generatedAtUtc: string
  headcount: number
  today: DashboardToday
  /** 30 days, ending yesterday. */
  trend: AttendanceTrendPoint[]
  /** Over the trend's 30 days, worst attendance first. */
  departments: DepartmentAttendance[]
  attention: DashboardAttention
}

export type LiveDayState = "Off" | "OnLeave" | "Present" | "NotYetIn" | "Absent"

/** One person behind one of today's figures. */
export type LiveTodayEmployee = {
  employeeId: string
  employeeCode: string
  fullName: string
  departmentName: string | null
  state: LiveDayState
  isLate: boolean
  /** Asia/Dhaka wall-clock time of the first punch today. */
  firstPunchLocal: string | null
  /** `HH:mm:ss`. */
  shiftStart: string | null
}
