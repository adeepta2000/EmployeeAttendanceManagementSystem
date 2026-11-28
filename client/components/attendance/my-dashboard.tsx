"use client"

import { format, parseISO, subDays } from "date-fns"
import { ArrowRightIcon, CalendarClockIcon, CircleAlertIcon, PalmtreeIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"

import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { StatusPill } from "@/components/status-pill"
import { Skeleton } from "@/components/ui/skeleton"
import { useAttendanceDaily, usePunchStatus, useRegularizations } from "@/lib/api/attendance-queries"
import type { MyPunchStatus } from "@/lib/api/attendance-types"
import { formatClock, formatMinutes, formatTimeOfDay } from "@/lib/attendance-format"
import { statusFromApi } from "@/lib/status"

import { PunchStatusContent } from "./punch-screen"

/**
 * Screen 5, My Dashboard: the punch control itself (the entry point is the button, not a link to it), today's
 * status, the month so far, recent days and leave balances. Mobile-first: one column on a phone, two from `lg`.
 */
export function MyDashboard() {
  const t = useTranslations("attendance.dashboard")
  const status = usePunchStatus()
  const today = status.data?.today

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("title")}
        description={today ? format(parseISO(today), "EEEE, d MMMM yyyy") : " "}
      />
      <PageBody className="grid items-start gap-2 lg:grid-cols-[minmax(0,480px)_minmax(0,1fr)]">
        <section aria-label={t("punchLabel")} className="rounded-card bg-surface px-2 py-3 shadow-card sm:px-3">
          <PunchStatusContent status={status} />
        </section>

        <div className="grid gap-2">
          {status.data && <TodayCard status={status.data} />}
          {status.data && <RecentDays employeeId={status.data.employee.publicId} today={status.data.today} />}
          <LeaveBalances />
        </div>
      </PageBody>
    </div>
  )
}

function TodayCard({ status }: { status: MyPunchStatus }) {
  const t = useTranslations("attendance.dashboard.today")
  const pending = useRegularizations({ employeeId: status.employee.publicId, status: "Pending", pageSize: 1 })
  const shift = status.shift
  const pendingCount = pending.data?.totalCount ?? 0

  return (
    <section className="rounded-card bg-surface p-2 shadow-card sm:p-3">
      <CardTitle>{t("title")}</CardTitle>
      <dl className="mt-1.5 grid gap-1 text-14 sm:grid-cols-3">
        <div>
          <dt className="text-12 font-medium text-ink-muted">{t("dayType")}</dt>
          <dd className="mt-0.25 font-medium">
            {status.dayType === "Holiday" ? (status.holidayName ?? t("holiday")) : t(status.dayType === "WeeklyOff" ? "weeklyOff" : "working")}
          </dd>
        </div>
        <div>
          <dt className="text-12 font-medium text-ink-muted">{t("shift")}</dt>
          <dd className="mt-0.25 font-medium">
            {shift ? (
              <>
                {shift.code} <span className="font-mono text-13 text-ink-muted tabular">{formatTimeOfDay(shift.startTime)}–{formatTimeOfDay(shift.endTime)}</span>
              </>
            ) : (
              t("noShift")
            )}
          </dd>
        </div>
        <div>
          <dt className="text-12 font-medium text-ink-muted">{t("location")}</dt>
          <dd className="mt-0.25 font-medium">{status.workLocation.name}</dd>
        </div>
      </dl>
      {pendingCount > 0 && (
        <Link
          href="/attendance/requests"
          className="mt-2 flex items-center gap-1 rounded-md bg-brand-soft px-1.5 py-1 text-14 font-medium text-brand hover:underline"
        >
          <CalendarClockIcon aria-hidden="true" className="size-2" />
          {t("pendingRequests", { count: pendingCount })}
          <ArrowRightIcon aria-hidden="true" className="ml-auto size-2" />
        </Link>
      )}
    </section>
  )
}

/** The last week of processed days: the quickest answer to "did yesterday count?". */
function RecentDays({ employeeId, today }: { employeeId: string; today: string }) {
  const t = useTranslations("attendance.dashboard.recent")
  const date = parseISO(today)
  const days = useAttendanceDaily({
    employeeId,
    fromDate: format(subDays(date, 7), "yyyy-MM-dd"),
    toDate: format(subDays(date, 1), "yyyy-MM-dd"),
    pageSize: 7,
  })

  return (
    <section className="rounded-card bg-surface p-2 shadow-card sm:p-3">
      <div className="flex items-baseline justify-between gap-1">
        <CardTitle>{t("title")}</CardTitle>
        <Link href="/attendance/me" className="text-13 font-medium text-brand hover:underline">
          {t("open")}
        </Link>
      </div>
      {days.isPending ? (
        <div className="mt-1.5 grid gap-0.5" aria-hidden="true">
          {Array.from({ length: 4 }, (_, index) => (
            <Skeleton key={index} className="h-4" />
          ))}
        </div>
      ) : !days.data?.items.length ? (
        <p className="mt-1.5 text-14 text-ink-muted">{t("empty")}</p>
      ) : (
        <ul className="mt-1 divide-y divide-rule-soft">
          {days.data.items.map((day) => (
            <li key={day.publicId} className="flex items-center gap-1.5 py-0.75 text-14">
              <span className="w-12 shrink-0 font-medium">{format(parseISO(day.attendanceDate), "EEE d MMM")}</span>
              <StatusPill status={statusFromApi[day.status]} showLabel />
              {day.lateInMinutes > 0 && <StatusPill status="late" />}
              {day.hasAnomaly && (
                <span className="inline-flex items-center gap-0.25 text-12 text-danger" title={day.anomalyNote ?? undefined}>
                  <CircleAlertIcon aria-hidden="true" className="size-1.5" />
                  {t("attention")}
                </span>
              )}
              <span className="ml-auto font-mono text-13 text-ink-muted tabular">
                {day.firstInLocal ? `${formatClock(day.firstInLocal)}–${formatClock(day.lastOutLocal) || "?"}` : ""}
                {day.workedMinutes > 0 && ` · ${formatMinutes(day.workedMinutes)}`}
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

/** Leave balance cards (§3.1 screen 5). Balances come with the leave module; until then the card says so, rather than show numbers that don't exist. */
function LeaveBalances() {
  const t = useTranslations("attendance.dashboard.leave")
  return (
    <section className="rounded-card bg-surface p-2 shadow-card sm:p-3">
      <CardTitle>{t("title")}</CardTitle>
      <div className="mt-1.5 flex items-start gap-1 rounded-md bg-surface-muted px-1.5 py-1.25 text-14 text-ink-muted">
        <PalmtreeIcon aria-hidden="true" className="mt-0.25 size-2 shrink-0" />
        <p>{t("notYet")}</p>
      </div>
    </section>
  )
}
