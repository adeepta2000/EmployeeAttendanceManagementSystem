"use client"

import { endOfMonth, format, parseISO, startOfMonth } from "date-fns"
import Link from "next/link"
import { useTranslations } from "next-intl"

import { Skeleton } from "@/components/ui/skeleton"
import { useAttendanceSummary } from "@/lib/api/attendance-queries"
import { formatMinutes } from "@/lib/attendance-format"
import { AttendanceStatuses } from "@/lib/status"
import { cn } from "@/lib/utils"

/**
 * "This month" under the punch button (§4.4): present, late, OT and leave, from the processed days of the
 * month so far. Each number carries its status letter, so colour never carries the meaning alone (§4.7).
 */
export function MonthSummary({
  employeeId,
  today,
  className,
  showLink = true,
}: {
  employeeId: string
  today: string
  className?: string
  /** Off on My attendance itself. */
  showLink?: boolean
}) {
  const t = useTranslations("attendance.monthSummary")
  const date = parseISO(today)
  const fromDate = format(startOfMonth(date), "yyyy-MM-dd")
  const summary = useAttendanceSummary({ fromDate, toDate: format(endOfMonth(date), "yyyy-MM-dd"), employeeId })

  const tiles = summary.data
    ? [
        { key: "present", label: t("present"), value: String(summary.data.present + summary.data.halfDay), style: AttendanceStatuses.present },
        { key: "late", label: t("late"), value: String(summary.data.late), style: AttendanceStatuses.late },
        { key: "ot", label: t("overtime"), value: formatMinutes(summary.data.otMinutes), style: AttendanceStatuses.overtime },
        { key: "leave", label: t("leave"), value: String(summary.data.onLeave), style: AttendanceStatuses.leave },
      ]
    : null

  return (
    <section aria-labelledby="month-summary-title" className={className}>
      <div className="flex items-center gap-1">
        <h2 id="month-summary-title" className="shrink-0 text-13 font-semibold text-ink-muted">
          {t("title", { month: format(date, "MMMM") })}
        </h2>
        <span aria-hidden="true" className="h-px flex-1 bg-rule-soft" />
        {showLink && (
          <Link href="/attendance/me" className="shrink-0 text-13 font-medium text-brand hover:underline">
            {t("open")}
          </Link>
        )}
      </div>
      <dl className="mt-1 grid grid-cols-2 gap-1 sm:grid-cols-4">
        {tiles
          ? tiles.map((tile) => (
              <div key={tile.key} className="rounded-md bg-surface-muted px-1.5 py-1 text-left">
                <dt className="flex items-center gap-0.5 text-12 font-medium text-ink-muted">
                  <span aria-hidden="true" className={cn("rounded-pill border px-0.25 text-[10px] font-semibold", tile.style.text, tile.style.tint, tile.style.border)}>
                    {tile.style.code}
                  </span>
                  {tile.label}
                </dt>
                <dd className="mt-0.25 font-mono text-20 font-semibold text-ink tabular">{tile.value}</dd>
              </div>
            ))
          : Array.from({ length: 4 }, (_, index) => <Skeleton key={index} className="h-7 rounded-md" />)}
      </dl>
      {summary.data && (
        <p className="mt-1 text-12 text-ink-muted">
          {summary.data.days === 0 ? t("nothingYet") : t("footnote", { days: summary.data.days, from: format(startOfMonth(date), "d MMM") })}
        </p>
      )}
      {summary.isError && <p className="mt-1 text-12 text-danger">{t("error")}</p>}
    </section>
  )
}
