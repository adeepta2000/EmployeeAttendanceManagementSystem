"use client"

import { format, parseISO } from "date-fns"
import { ArrowRightIcon, CheckIcon, ClockIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useId, useMemo, useState, type ReactNode } from "react"
import { CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts"

import { FormAlert } from "@/components/forms/form-alert"
import { CardTitle } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { StatusPill } from "@/components/status-pill"
import { Skeleton } from "@/components/ui/skeleton"
import { Tooltip as HoverTip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import type { AttendanceTrendPoint, Dashboard, DashboardAttention } from "@/lib/api/dashboard-types"
import { useErrorText } from "@/lib/api/errors"
import { Permissions } from "@/lib/permissions"
import type { LiveTodayFilter } from "@/lib/schemas/admin"
import type { AttendanceStatus } from "@/lib/status"
import { cn } from "@/lib/utils"

import { LiveTodaySheet } from "./live-today-sheet"

const percent = new Intl.NumberFormat("en", {
  style: "percent",
  maximumFractionDigits: 1,
})
const count = new Intl.NumberFormat("en")

export function formatRate(rate: number | null | undefined): string {
  return rate === null || rate === undefined ? "—" : percent.format(rate)
}

/**
 * The four questions of spec §4.4's HR dashboard, above the fold at 1366×768: who is in today (live from the
 * punches), how the last 30 days went, which departments do worst, and what needs someone's attention.
 * Shared by the HR dashboard (screen 18, company-wide) and the team dashboard (screen 12, a manager's people).
 */
export function DashboardView({
  dashboard,
  isLoading,
  error,
  kind,
  directOnly = false,
}: {
  dashboard: Dashboard | undefined
  isLoading: boolean
  error: unknown
  kind: "Company" | "Team"
  directOnly?: boolean
}) {
  const errorText = useErrorText()
  const [listing, setListing] = useState<LiveTodayFilter | null>(null)

  if (error && !dashboard) {
    return (
      <FormAlert>
        <p>{errorText(error)}</p>
      </FormAlert>
    )
  }

  return (
    <div className="grid gap-2 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)_320px] xl:grid-cols-[minmax(0,1.25fr)_minmax(0,1fr)_340px]">
      <TodayCard dashboard={dashboard} isLoading={isLoading} onOpen={setListing} className="lg:col-span-2" />
      <AttentionCard dashboard={dashboard} isLoading={isLoading} className="lg:row-span-2" />
      <TrendCard dashboard={dashboard} isLoading={isLoading} />
      <DepartmentsCard dashboard={dashboard} isLoading={isLoading} />
      <LiveTodaySheet
        kind={kind}
        filter={listing}
        directOnly={directOnly}
        date={dashboard?.date}
        onClose={() => setListing(null)}
      />
    </div>
  )
}

const cardClass = "relative rounded-card bg-surface p-2 shadow-card"

// --- Today --------------------------------------------------------------------------------------------------

const figures: {
  filter: LiveTodayFilter
  status: AttendanceStatus
  key: "present" | "late" | "absent" | "onLeave"
}[] = [
  { filter: "Present", status: "present", key: "present" },
  { filter: "Late", status: "late", key: "late" },
  { filter: "Absent", status: "absent", key: "absent" },
  { filter: "OnLeave", status: "leave", key: "onLeave" },
]

function TodayCard({
  dashboard,
  isLoading,
  onOpen,
  className,
}: {
  dashboard: Dashboard | undefined
  isLoading: boolean
  onOpen: (filter: LiveTodayFilter) => void
  className?: string
}) {
  const t = useTranslations("dashboards.today")
  const today = dashboard?.today
  const headingId = useId()

  const note = (key: (typeof figures)[number]["key"]) => {
    if (!today) return ""
    switch (key) {
      case "present":
        return t("presentNote", { expected: today.expected })
      case "late":
        return t("lateNote", {
          share: today.present ? percent.format(today.late / today.present) : "—",
        })
      case "absent":
        return t("absentNote", { count: today.notYetIn })
      case "onLeave":
        return t("onLeaveNote", { count: today.off })
    }
  }

  return (
    <section aria-labelledby={headingId} className={cn(cardClass, className)}>
      <div className="mb-1.5 flex flex-wrap items-baseline justify-between gap-1">
        <CardTitle id={headingId}>{t("title")}</CardTitle>
        <p className="flex items-center gap-0.5 text-13 text-ink-muted">
          <ClockIcon aria-hidden="true" className="size-1.75" />
          {dashboard
            ? t("asOf", {
                date: format(parseISO(dashboard.date), "EEEE d MMMM"),
                time: format(new Date(dashboard.generatedAtUtc), "HH:mm"),
              })
            : " "}
        </p>
      </div>
      <ul className="grid grid-cols-2 gap-1 sm:grid-cols-4">
        {figures.map((figure) => (
          <li key={figure.key}>
            {isLoading || !today ? (
              <Skeleton className="h-[104px] rounded-lg" />
            ) : (
              <button
                type="button"
                onClick={() => onOpen(figure.filter)}
                aria-haspopup="dialog"
                className="group flex h-full w-full flex-col items-start gap-0.5 rounded-lg border border-rule-soft bg-surface-muted px-1.5 py-1.25 text-left transition-colors hover:border-rule hover:bg-brand-soft"
              >
                <span className="flex w-full items-center justify-between gap-1 text-14 font-medium text-ink">
                  {t(figure.key)}
                  <StatusPill status={figure.status} />
                </span>
                <span className="font-heading text-36 font-semibold text-ink tabular-nums">
                  {count.format(today[figure.key])}
                </span>
                <span className="flex w-full items-center justify-between gap-0.5 text-12 text-ink-muted">
                  {note(figure.key)}
                  <ArrowRightIcon
                    aria-hidden="true"
                    className="size-1.5 opacity-0 transition-opacity group-hover:opacity-100"
                  />
                </span>
              </button>
            )}
          </li>
        ))}
      </ul>
      {today && today.notYetIn > 0 && (
        <p className="mt-1 text-13 text-ink-muted">
          {t.rich("notYetIn", {
            count: today.notYetIn,
            link: (chunks) => (
              <button
                type="button"
                className="font-medium text-brand underline underline-offset-2"
                onClick={() => onOpen("NotYetIn")}
              >
                {chunks}
              </button>
            ),
          })}
        </p>
      )}
    </section>
  )
}

// --- 30-day trend -------------------------------------------------------------------------------------------

function TrendCard({ dashboard, isLoading }: { dashboard: Dashboard | undefined; isLoading: boolean }) {
  const t = useTranslations("dashboards.trend")
  const headingId = useId()
  const descriptionId = useId()
  const trend = dashboard?.trend
  const rated = useMemo(() => (trend ?? []).filter((p) => p.attendanceRate !== null), [trend])

  const average = useMemo(() => {
    const totals = (trend ?? []).reduce(
      (sum, p) => ({
        came: sum.came + p.present + p.halfDay / 2,
        expected: sum.expected + p.present + p.halfDay + p.absent,
      }),
      { came: 0, expected: 0 },
    )
    return totals.expected ? totals.came / totals.expected : null
  }, [trend])

  // Start the axis a little under the worst day, so a dip from 96% to 88% is visible, never below 0.
  const floor = useMemo(() => {
    if (rated.length === 0) return 0
    const lowest = Math.min(...rated.map((p) => p.attendanceRate!))
    return Math.max(0, Math.floor((lowest - 0.05) * 10) / 10)
  }, [rated])

  return (
    <section
      aria-labelledby={headingId}
      aria-describedby={descriptionId}
      className={cn(cardClass, "flex min-h-[300px] flex-col")}
    >
      <div className="flex flex-wrap items-baseline justify-between gap-1">
        <CardTitle id={headingId}>{t("title")}</CardTitle>
        {dashboard && <p className="text-13 text-ink-muted">{t("average", { rate: formatRate(average) })}</p>}
      </div>
      <p id={descriptionId} className="mb-1 text-13 text-ink-muted">
        {trend?.length
          ? t("range", {
              from: format(parseISO(trend[0].date), "d MMM"),
              to: format(parseISO(trend[trend.length - 1].date), "d MMM"),
            })
          : t("intro")}
      </p>
      {isLoading || !trend ? (
        <Skeleton className="min-h-[200px] flex-1 rounded-lg" />
      ) : rated.length === 0 ? (
        <p className="flex flex-1 items-center justify-center rounded-lg bg-surface-muted p-2 text-center text-14 text-ink-muted">
          {t("empty")}
        </p>
      ) : (
        <>
          <div className="min-h-[200px] flex-1" aria-hidden="true">
            <ResponsiveContainer width="100%" height="100%">
              <LineChart data={trend} margin={{ top: 8, right: 8, bottom: 0, left: 0 }}>
                <CartesianGrid vertical={false} stroke="var(--rule-soft)" />
                <XAxis
                  dataKey="date"
                  tickFormatter={(value: string) => format(parseISO(value), "d MMM")}
                  tick={{ fill: "var(--ink-muted)", fontSize: 12 }}
                  tickLine={false}
                  axisLine={{ stroke: "var(--rule)" }}
                  interval="preserveStartEnd"
                  minTickGap={24}
                />
                <YAxis
                  domain={[floor, 1]}
                  tickFormatter={(value: number) => percent.format(value)}
                  tick={{ fill: "var(--ink-muted)", fontSize: 12 }}
                  tickLine={false}
                  axisLine={false}
                  width={48}
                />
                <Tooltip
                  content={(props) => (
                    <TrendTooltip
                      active={props.active}
                      point={props.payload?.[0]?.payload as AttendanceTrendPoint | undefined}
                    />
                  )}
                  cursor={{ stroke: "var(--rule)", strokeWidth: 1 }}
                />
                <Line
                  type="monotone"
                  dataKey="attendanceRate"
                  stroke="var(--brand)"
                  strokeWidth={2}
                  dot={false}
                  activeDot={{
                    r: 4,
                    fill: "var(--brand)",
                    stroke: "var(--surface)",
                    strokeWidth: 2,
                  }}
                  connectNulls={false}
                  isAnimationActive={false}
                />
              </LineChart>
            </ResponsiveContainer>
          </div>
          <TrendTable trend={trend} />
        </>
      )}
    </section>
  )
}

function TrendTooltip({ active, point }: { active: boolean | undefined; point: AttendanceTrendPoint | undefined }) {
  const t = useTranslations("dashboards.trend")
  if (!active || !point) return null
  return (
    <div className="rounded-md border border-rule bg-surface px-1.25 py-1 text-13 shadow-card">
      <p className="font-medium text-ink">{format(parseISO(point.date), "EEEE d MMMM")}</p>
      <p className="text-ink">{t("rate", { rate: formatRate(point.attendanceRate) })}</p>
      <p className="text-ink-muted">
        {t("counts", {
          present: point.present,
          late: point.late,
          absent: point.absent,
          leave: point.onLeave,
        })}
      </p>
      {point.pending > 0 && <p className="text-ink-muted">{t("pending", { count: point.pending })}</p>}
    </div>
  )
}

/** The chart's figures as a table for screen readers (§4.7): the chart itself is hidden from them. */
function TrendTable({ trend }: { trend: AttendanceTrendPoint[] }) {
  const t = useTranslations("dashboards.trend")
  return (
    // The wrapper carries sr-only: a table ignores the 1px box and would stretch the card's scroll height.
    <div className="sr-only">
      <table>
        <caption>{t("tableCaption")}</caption>
        <thead>
          <tr>
            <th scope="col">{t("date")}</th>
            <th scope="col">{t("rateColumn")}</th>
            <th scope="col">{t("presentColumn")}</th>
            <th scope="col">{t("absentColumn")}</th>
          </tr>
        </thead>
        <tbody>
          {trend.map((point) => (
            <tr key={point.date}>
              <th scope="row">{format(parseISO(point.date), "d MMMM")}</th>
              <td>{formatRate(point.attendanceRate)}</td>
              <td>{point.present}</td>
              <td>{point.absent}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

// --- Departments --------------------------------------------------------------------------------------------

function DepartmentsCard({ dashboard, isLoading }: { dashboard: Dashboard | undefined; isLoading: boolean }) {
  const t = useTranslations("dashboards.departments")
  const headingId = useId()
  const departments = dashboard?.departments

  return (
    <section aria-labelledby={headingId} className={cn(cardClass, "flex min-h-[300px] flex-col")}>
      <CardTitle id={headingId}>{t("title")}</CardTitle>
      <p className="mb-1 text-13 text-ink-muted">{t("intro")}</p>
      {isLoading || !departments ? (
        <div className="grid gap-1">
          {Array.from({ length: 5 }, (_, i) => (
            <Skeleton key={i} className="h-3 rounded-md" />
          ))}
        </div>
      ) : departments.length === 0 ? (
        <p className="flex flex-1 items-center justify-center rounded-lg bg-surface-muted p-2 text-center text-14 text-ink-muted">
          {t("empty")}
        </p>
      ) : (
        // Worst first (the API's order): the department that needs a look is at the top.
        <ol
          className="-mr-1 grid max-h-[232px] content-start gap-0.75 overflow-y-auto pr-1"
          aria-label={t("listLabel")}
        >
          {departments.map((department) => (
            <li key={department.departmentId}>
              <HoverTip>
                <TooltipTrigger asChild>
                  <div
                    tabIndex={0}
                    className="grid grid-cols-[minmax(0,9rem)_minmax(0,1fr)_3.5rem] items-center gap-1 rounded-sm py-0.25 text-13 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus"
                    aria-label={t("rowLabel", {
                      name: department.name,
                      rate: formatRate(department.attendanceRate),
                    })}
                  >
                    <span className="truncate text-ink" title={department.name}>
                      {department.name}
                    </span>
                    <span className="h-1.5 rounded-[4px] bg-surface-muted" aria-hidden="true">
                      <span
                        className="block h-full rounded-[4px] bg-brand"
                        style={{
                          width: `${Math.max(0, Math.min(1, department.attendanceRate ?? 0)) * 100}%`,
                        }}
                      />
                    </span>
                    <span className="text-right font-medium text-ink tabular-nums">
                      {formatRate(department.attendanceRate)}
                    </span>
                  </div>
                </TooltipTrigger>
                <TooltipContent side="top">
                  {t("tooltip", {
                    present: department.present,
                    halfDay: department.halfDay,
                    absent: department.absent,
                    leave: department.onLeave,
                  })}
                </TooltipContent>
              </HoverTip>
            </li>
          ))}
        </ol>
      )}
    </section>
  )
}

// --- Needs your attention -----------------------------------------------------------------------------------

function AttentionCard({
  dashboard,
  isLoading,
  className,
}: {
  dashboard: Dashboard | undefined
  isLoading: boolean
  className?: string
}) {
  const t = useTranslations("dashboards.attention")
  const { can } = useSession()
  const headingId = useId()
  const attention = dashboard?.attention

  return (
    <section aria-labelledby={headingId} className={cn(cardClass, "flex flex-col", className)}>
      <CardTitle id={headingId}>{t("title")}</CardTitle>
      <p className="mb-1 text-13 text-ink-muted">{t("intro")}</p>
      {isLoading || !attention || !dashboard ? (
        <div className="grid gap-1">
          {Array.from({ length: 4 }, (_, i) => (
            <Skeleton key={i} className="h-8 rounded-lg" />
          ))}
        </div>
      ) : (
        <ul className="grid gap-1">
          <AttentionRow
            count={attention.pendingLeave + attention.pendingRegularizations + attention.pendingOvertime}
            label={t("approvals")}
            detail={t("approvalsDetail", {
              leave: attention.pendingLeave,
              corrections: attention.pendingRegularizations,
              overtime: attention.pendingOvertime,
            })}
            href={
              can(Permissions.Leave.Approve) ||
              can(Permissions.Overtime.Approve) ||
              can(Permissions.Regularization.Approve)
                ? "/approvals"
                : undefined
            }
            action={t("openApprovals")}
          />
          <AttentionRow
            count={attention.overtimeCapBreaches}
            label={t("capBreaches")}
            detail={t("capBreachesDetail", {
              from: format(parseISO(attention.overtimeFrom), "d MMM"),
            })}
            href={can(Permissions.Overtime.Override) ? "/overtime/review?view=capHeld" : undefined}
            action={t("openOtReview")}
            danger
          />
          <AttentionRow
            count={attention.anomalies}
            label={t("anomalies")}
            detail={t("anomaliesDetail")}
            href={anomaliesHref(dashboard)}
            action={t("openRegister")}
          />
          <UnprocessedRow attention={attention} canProcess={can(Permissions.Attendance.Process)} />
        </ul>
      )}
    </section>
  )
}

function anomaliesHref(dashboard: Dashboard): string | undefined {
  const first = dashboard.trend[0]?.date
  const last = dashboard.trend[dashboard.trend.length - 1]?.date
  if (!first || !last) return undefined
  return `/attendance/register?from=${first}&to=${last}&anomaly=1`
}

function AttentionRow({
  count: value,
  label,
  detail,
  href,
  action,
  danger = false,
  children,
}: {
  count: number
  label: string
  detail: string
  href: string | undefined
  action: string
  danger?: boolean
  children?: ReactNode
}) {
  const t = useTranslations("dashboards.attention")
  const clear = value === 0
  const body = (
    <>
      <span
        className={cn(
          "flex min-w-5 shrink-0 items-center justify-center rounded-md px-0.5 font-heading text-20 font-semibold tabular-nums",
          clear ? "bg-surface-muted text-ink-muted" : danger ? "bg-danger/10 text-danger" : "bg-brand-soft text-ink",
        )}
      >
        {clear ? <CheckIcon aria-label={t("clear")} className="size-2" /> : count.format(value)}
      </span>
      <span className="min-w-0 flex-1">
        <span className="block text-14 font-medium text-ink">{label}</span>
        <span className="block text-12 text-ink-muted">{clear ? t("nothing") : detail}</span>
        {children}
      </span>
      {href && !clear && <ArrowRightIcon aria-hidden="true" className="mt-0.5 size-1.75 shrink-0 text-ink-muted" />}
    </>
  )

  return (
    <li>
      {href && !clear ? (
        <Link
          href={href}
          className="flex items-start gap-1 rounded-lg border border-rule-soft p-1 transition-colors hover:border-rule hover:bg-brand-soft"
          aria-label={`${label}: ${count.format(value)}. ${action}`}
        >
          {body}
        </Link>
      ) : (
        <div className="flex items-start gap-1 rounded-lg border border-rule-soft p-1">{body}</div>
      )}
    </li>
  )
}

function UnprocessedRow({ attention, canProcess }: { attention: DashboardAttention; canProcess: boolean }) {
  const t = useTranslations("dashboards.attention")
  const dates = attention.unprocessedDates
  const sorted = [...dates].sort((a, b) => a.date.localeCompare(b.date))
  const href =
    canProcess && sorted.length
      ? `/attendance/processing?from=${sorted[0].date}&to=${sorted[sorted.length - 1].date}`
      : undefined
  const shown = sorted.slice(-3).reverse()

  return (
    <AttentionRow
      count={dates.length}
      label={t("unprocessed")}
      detail={t("unprocessedDetail", {
        days: attention.unprocessedEmployeeDays,
      })}
      href={href}
      action={t("openProcessing")}
    >
      {shown.length > 0 && (
        <span className="mt-0.5 flex flex-wrap gap-0.5">
          {shown.map((d) => (
            <span key={d.date} className="rounded-pill bg-surface-muted px-0.5 text-12 text-ink-muted tabular-nums">
              {t("dateMissing", {
                date: format(parseISO(d.date), "d MMM"),
                missing: d.missing,
              })}
            </span>
          ))}
          {sorted.length > shown.length && (
            <span className="text-12 text-ink-muted">{t("more", { count: sorted.length - shown.length })}</span>
          )}
        </span>
      )}
    </AttentionRow>
  )
}
