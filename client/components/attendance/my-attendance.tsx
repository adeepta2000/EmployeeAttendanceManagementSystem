"use client"

import {
  addMonths,
  eachDayOfInterval,
  endOfMonth,
  format,
  getDay,
  isValid,
  parse,
  startOfMonth,
} from "date-fns"
import { ChevronLeftIcon, ChevronRightIcon, FilePenLineIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useMemo } from "react"
import { z } from "zod"

import { FormAlert } from "@/components/forms/form-alert"
import { PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { useAttendanceDaily } from "@/lib/api/attendance-queries"
import type { AttendanceDaily } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { useEmployeeCalendar } from "@/lib/api/scheduling-queries"
import type { CalendarDay } from "@/lib/api/scheduling-types"
import { formatClock, formatMinutes } from "@/lib/attendance-format"
import { todayInBusinessZone } from "@/lib/dates"
import { AttendanceStatuses, statusFromApi, type AttendanceStatus } from "@/lib/status"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { DayDrawer } from "./day-drawer"
import { MonthSummary } from "./month-summary"

const paramsSchema = z.object({
  month: z
    .string()
    .regex(/^\d{4}-\d{2}$/)
    .default(() => todayInBusinessZone().slice(0, 7))
    .catch(() => todayInBusinessZone().slice(0, 7)),
  day: z.iso.date().optional().catch(undefined),
})

const WEEKDAYS = [0, 1, 2, 3, 4, 5, 6] as const

/**
 * Screen 7, My Attendance: the month as a calendar, each date showing its status letter on its tint, and a
 * day drawer with the raw punches, shift and calculated values (§4.4). Mobile-first (§4.6): the grid keeps
 * seven columns down to 360px, with the times dropped below `sm`. The month and the open day are in the URL.
 */
export function MyAttendance() {
  const t = useTranslations("attendance.mine")
  const errorText = useErrorText()
  const { employeeId } = useSession()
  const [params, setParams] = useUrlState(paramsSchema)
  const today = todayInBusinessZone()

  const month = useMemo(() => {
    const parsed = parse(`${params.month}-01`, "yyyy-MM-dd", new Date())
    return isValid(parsed) ? parsed : startOfMonth(new Date())
  }, [params.month])
  const fromDate = format(startOfMonth(month), "yyyy-MM-dd")
  const toDate = format(endOfMonth(month), "yyyy-MM-dd")

  const daily = useAttendanceDaily({ employeeId: employeeId ?? undefined, fromDate, toDate, pageSize: 31 }, !!employeeId)
  const calendar = useEmployeeCalendar(employeeId ?? "", fromDate, toDate)

  const byDate = useMemo(() => new Map((daily.data?.items ?? []).map((row) => [row.attendanceDate, row])), [daily.data])
  const calendarByDate = useMemo(() => new Map((calendar.data ?? []).map((day) => [day.date, day])), [calendar.data])
  const days = useMemo(() => eachDayOfInterval({ start: startOfMonth(month), end: endOfMonth(month) }), [month])

  if (!employeeId) {
    return (
      <div className="flex min-h-full flex-col">
        <PageHeader title={t("title")} />
        <PageBody>
          <p className="rounded-card bg-surface p-3 text-14 text-ink-muted shadow-card">{t("noEmployee")}</p>
        </PageBody>
      </div>
    )
  }

  const goTo = (offset: number) => setParams({ month: format(addMonths(month, offset), "yyyy-MM"), day: undefined })
  const isCurrentMonth = params.month === today.slice(0, 7)

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          <Button asChild variant="outline">
            <Link href="/attendance/requests">
              <FilePenLineIcon aria-hidden="true" />
              {t("requests")}
            </Link>
          </Button>
        }
      />
      <PageBody className="grid gap-2">
        <section className="rounded-card bg-surface shadow-card" aria-labelledby="month-title">
          <div className="flex items-center gap-1 border-b border-rule-soft px-2 py-1.5">
            <Button variant="outline" size="icon-sm" onClick={() => goTo(-1)} aria-label={t("previousMonth")}>
              <ChevronLeftIcon aria-hidden="true" />
            </Button>
            <h2 id="month-title" className="min-w-16 text-center font-heading text-20 font-semibold" aria-live="polite">
              {format(month, "MMMM yyyy")}
            </h2>
            <Button
              variant="outline"
              size="icon-sm"
              onClick={() => goTo(1)}
              disabled={isCurrentMonth}
              aria-label={t("nextMonth")}
            >
              <ChevronRightIcon aria-hidden="true" />
            </Button>
            {!isCurrentMonth && (
              <Button variant="ghost" size="sm" onClick={() => setParams({ month: today.slice(0, 7), day: undefined })}>
                {t("thisMonth")}
              </Button>
            )}
          </div>

          {daily.isError ? (
            <div className="p-2">
              <FormAlert>
                <p>{errorText(daily.error)}</p>
              </FormAlert>
            </div>
          ) : (
            <div aria-label={t("gridLabel", { month: format(month, "MMMM yyyy") })} role="group" className="p-1 sm:p-2">
              <div aria-hidden="true" className="grid grid-cols-7 gap-0.5 pb-0.5">
                {WEEKDAYS.map((weekday) => (
                  <div key={weekday} className="text-center text-12 font-semibold text-ink-muted">
                    <span className="sm:hidden">{format(days.find((d) => getDay(d) === weekday) ?? month, "EEEEE")}</span>
                    <span className="hidden sm:inline">{format(days.find((d) => getDay(d) === weekday) ?? month, "EEE")}</span>
                  </div>
                ))}
              </div>
              <div className="grid grid-cols-7 gap-0.5">
                {Array.from({ length: getDay(days[0]) }, (_, blank) => (
                  <div key={`blank-${blank}`} aria-hidden="true" />
                ))}
                {days.map((date) => {
                  const iso = format(date, "yyyy-MM-dd")
                  return (
                    <DayCell
                      key={iso}
                      date={date}
                      row={byDate.get(iso)}
                      calendarDay={calendarByDate.get(iso)}
                      isToday={iso === today}
                      isFuture={iso > today}
                      loading={daily.isPending}
                      selected={params.day === iso}
                      onOpen={() => setParams({ day: iso })}
                    />
                  )
                })}
              </div>
            </div>
          )}
          <Legend />
        </section>

        <section className="rounded-card bg-surface p-2 shadow-card sm:p-3">
          <MonthSummary employeeId={employeeId} today={isCurrentMonth ? today : toDate} showLink={false} />
        </section>
      </PageBody>

      <DayDrawer
        employeeId={params.day ? employeeId : undefined}
        date={params.day}
        onClose={() => setParams({ day: undefined }, { replace: true })}
        ownRecord
        today={today}
      />
    </div>
  )
}

function DayCell({
  date,
  row,
  calendarDay,
  isToday,
  isFuture,
  loading,
  selected,
  onOpen,
}: {
  date: Date
  row: AttendanceDaily | undefined
  calendarDay: CalendarDay | undefined
  isToday: boolean
  isFuture: boolean
  loading: boolean
  selected: boolean
  onOpen: () => void
}) {
  const t = useTranslations("attendance.mine")
  const tStatus = useTranslations("status")

  // A processed day shows its status; a future or unprocessed one shows only what the calendar knows.
  const status: AttendanceStatus | null = row
    ? row.lateInMinutes > 0 && row.status === "Present"
      ? "late"
      : statusFromApi[row.status]
    : calendarDay?.dayType === "WeeklyOff"
      ? "weeklyOff"
      : calendarDay?.dayType === "Holiday"
        ? "holiday"
        : null
  const style = status ? AttendanceStatuses[status] : null
  const label = [
    format(date, "EEEE d MMMM"),
    status ? tStatus(status) : isFuture ? t("upcoming") : t("notProcessed"),
    row?.hasAnomaly ? t("anomaly") : null,
  ]
    .filter(Boolean)
    .join(", ")

  return (
    <button
      type="button"
      aria-label={label}
      aria-current={isToday ? "date" : undefined}
      onClick={onOpen}
      className={cn(
        "relative flex aspect-square min-h-5 flex-col items-start rounded-md border p-0.5 text-left transition-colors sm:aspect-auto sm:h-9 sm:p-0.75",
        "hover:border-brand focus-visible:ring-2 focus-visible:ring-brand focus-visible:outline-none",
        style ? cn(style.tint, style.border) : "border-rule-soft bg-surface",
        isFuture && !style && "bg-surface-muted/60",
        selected && "ring-2 ring-brand",
      )}
    >
      <span className={cn("text-12 font-semibold tabular", isToday ? "rounded-pill bg-brand px-0.25 text-white" : "text-ink")}>
        {format(date, "d")}
      </span>
      {loading ? (
        <Skeleton className="mt-auto h-1.5 w-3" />
      ) : (
        style && (
          <span aria-hidden="true" className={cn("mt-auto text-13 font-bold sm:text-14", style.text)}>
            {style.code}
          </span>
        )
      )}
      {row?.hasAnomaly && <span aria-hidden="true" className="absolute top-0.5 right-0.5 size-0.75 rounded-full bg-danger" />}
      {row && row.firstInLocal && (
        <span aria-hidden="true" className="hidden font-mono text-12 text-ink-muted tabular sm:block">
          {formatClock(row.firstInLocal)}
          {row.workedMinutes > 0 && ` · ${formatMinutes(row.workedMinutes)}`}
        </span>
      )}
    </button>
  )
}

function Legend() {
  const t = useTranslations("attendance.mine")
  const tStatus = useTranslations("status")
  const keys: AttendanceStatus[] = ["present", "late", "halfDay", "absent", "leave", "weeklyOff", "holiday", "pending"]
  return (
    <div className="flex flex-wrap items-center gap-x-1.5 gap-y-0.5 border-t border-rule-soft px-2 py-1 text-12 text-ink-muted">
      {keys.map((key) => {
        const style = AttendanceStatuses[key]
        return (
          <span key={key} className="inline-flex items-center gap-0.5">
            <span className={cn("rounded-pill border px-0.25 font-semibold", style.text, style.tint, style.border)}>{style.code}</span>
            {tStatus(key)}
          </span>
        )
      })}
      <span className="inline-flex items-center gap-0.5">
        <span aria-hidden="true" className="size-0.75 rounded-full bg-danger" />
        {t("anomalyLegend")}
      </span>
    </div>
  )
}
