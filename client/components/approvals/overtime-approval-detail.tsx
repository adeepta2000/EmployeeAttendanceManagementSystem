"use client"

import { endOfMonth, format, parseISO, startOfMonth } from "date-fns"
import Link from "next/link"
import { useTranslations } from "next-intl"

import { Avatar } from "@/components/leave/leave-bits"
import { CapFlags, DayTypePill, OvertimeStandingBadge, OvertimeSum, useCountedNote } from "@/components/overtime/overtime-bits"
import { StatusPill } from "@/components/status-pill"
import { Skeleton } from "@/components/ui/skeleton"
import { useAttendanceDay } from "@/lib/api/attendance-queries"
import { useOvertimeRecords } from "@/lib/api/overtime-queries"
import type { OvertimeRecord } from "@/lib/api/overtime-types"
import { formatClockOn } from "@/lib/attendance-format"
import { formatMinutes, formatMultiplier, sumOvertime } from "@/lib/overtime-format"
import { statusFromApi } from "@/lib/status"

/**
 * Screen 15 for overtime: the figures that decide it first (counted minutes, the rate, what they are worth, any
 * cap), then the punches they came from and the rest of the employee's OT that month, so the manager judges the
 * claim against the facts. Approving doesn't release a record above a cap for payroll: HR does that (BR-07).
 */
export function OvertimeApprovalDetail({ record, headingId }: { record: OvertimeRecord; headingId: string }) {
  const t = useTranslations("approvals.overtime")
  const countedNote = useCountedNote()
  const note = countedNote(record)
  const day = useAttendanceDay(record.employee.publicId, record.attendanceDate)
  const recorded = day.data
  const date = parseISO(record.attendanceDate)
  const month = useOvertimeRecords({
    employeeId: record.employee.publicId,
    fromDate: format(startOfMonth(date), "yyyy-MM-dd"),
    toDate: format(endOfMonth(date), "yyyy-MM-dd"),
    pageSize: 200,
  })
  const monthRecords = [...(month.data?.items ?? [])].sort((a, b) => a.attendanceDate.localeCompare(b.attendanceDate))
  const monthTotal = sumOvertime(monthRecords)

  return (
    <article aria-labelledby={headingId} className="grid gap-2">
      <header className="flex items-start gap-1.5">
        <Avatar name={record.employee.fullName} className="size-6 text-14" />
        <div className="min-w-0">
          <h2 id={headingId} tabIndex={-1} className="font-heading text-24 font-semibold text-ink outline-none">
            {record.employee.fullName}
          </h2>
          <p className="text-13 text-ink-muted">
            <Link href={`/employees/${record.employee.publicId}`} className="font-mono hover:text-brand hover:underline">
              {record.employee.employeeCode}
            </Link>
            {" · "}
            {record.overtimeRule.name}
          </p>
        </div>
        <OvertimeStandingBadge record={record} className="ml-auto" />
      </header>

      <dl className="grid gap-1 sm:grid-cols-3">
        <Tile label={t("date")}>
          {format(date, "EEE d MMM yyyy")}
          <span className="mt-0.25 block">
            <DayTypePill dayType={record.dayType} />
          </span>
        </Tile>
        <Tile label={t("counted")}>
          <span className="font-mono">{formatMinutes(record.rawOtMinutes)}</span>
          {note && <span className="block text-12 font-normal text-ink-muted">{note}</span>}
        </Tile>
        <Tile label={t("worth")}>
          <span className="font-mono">{formatMinutes(record.equivalentMinutes)}</span>
          <span className="block text-12 font-normal text-ink-muted">
            {t("atRate", { rate: formatMultiplier(record.appliedMultiplier) })}
          </span>
        </Tile>
      </dl>

      {(record.exceedsDailyCap || record.exceedsMonthlyCap) && (
        <div className="grid gap-0.5 rounded-md border border-danger/30 bg-danger/5 px-1.5 py-1 text-13 text-ink">
          <CapFlags record={record} />
          <p>{record.capOverriddenAtUtc ? t("capReleased", { name: record.capOverriddenBy?.fullName ?? "" }) : t("capHeld")}</p>
        </div>
      )}

      <section>
        <h3 className="text-12 font-semibold tracking-wide text-ink-muted uppercase">{t("recorded")}</h3>
        {day.isPending ? (
          <Skeleton className="mt-0.5 h-4 w-28" />
        ) : !recorded ? (
          <p className="mt-0.25 text-14 text-ink-muted">{t("recordedUnavailable")}</p>
        ) : (
          <div className="mt-0.25 grid gap-0.5 text-14">
            <p className="font-mono tabular">
              {recorded.punches.length === 0
                ? t("noPunches")
                : recorded.punches.map((punch) => `${formatClockOn(punch.punchTimeLocal, recorded.date)} ${t(`direction.${punch.punchType}`)}`).join(" · ")}
            </p>
            {recorded.shift && (
              <p className="text-ink-muted">
                {t("shift", { code: recorded.shift.code, start: recorded.shift.startTime.slice(0, 5), end: recorded.shift.endTime.slice(0, 5) })}
              </p>
            )}
            {recorded.processed && (
              <p className="flex flex-wrap items-center gap-0.5 text-ink-muted">
                <StatusPill status={statusFromApi[recorded.processed.status]} />
                {t("worked", { time: formatMinutes(recorded.processed.workedMinutes) })}
              </p>
            )}
          </div>
        )}
      </section>

      <section>
        <h3 className="text-12 font-semibold tracking-wide text-ink-muted uppercase">{t("month", { month: format(date, "MMMM") })}</h3>
        {month.isPending ? (
          <Skeleton className="mt-0.5 h-6 w-full" />
        ) : (
          <>
            <ul className="mt-0.25 grid gap-0.25 text-14">
              {monthRecords.map((other) => (
                <li key={other.publicId} className="flex flex-wrap items-center gap-x-1 gap-y-0.25">
                  <span className={other.publicId === record.publicId ? "font-semibold" : undefined}>{format(parseISO(other.attendanceDate), "EEE d")}</span>
                  <OvertimeSum record={other} className="text-13" />
                  <OvertimeStandingBadge record={other} />
                </li>
              ))}
            </ul>
            <p className="mt-0.5 text-13 text-ink-muted">
              {t("monthTotal", { days: monthTotal.days, counted: formatMinutes(monthTotal.raw), worth: formatMinutes(monthTotal.equivalent) })}
            </p>
          </>
        )}
      </section>

      <p className="text-13 text-ink-muted">{t("effect")}</p>
    </article>
  )
}

function Tile({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="rounded-md bg-surface-muted px-1.25 py-1">
      <dt className="text-12 text-ink-muted">{label}</dt>
      <dd className="mt-0.25 text-16 font-semibold text-ink">{children}</dd>
    </div>
  )
}
