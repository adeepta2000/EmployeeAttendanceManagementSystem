"use client"

import { format, parseISO } from "date-fns"
import Link from "next/link"
import { useTranslations } from "next-intl"

import { Avatar } from "@/components/leave/leave-bits"
import { StatusPill } from "@/components/status-pill"
import { Skeleton } from "@/components/ui/skeleton"
import { useAttendanceDay } from "@/lib/api/attendance-queries"
import type { Regularization } from "@/lib/api/attendance-types"
import { formatClockOn, formatInstant, formatMinutes } from "@/lib/attendance-format"
import { statusFromApi } from "@/lib/status"

/**
 * Screen 15 for a regularization: the requested times beside what was actually recorded (raw punches,
 * shift, the processed day), so the correction is judged against the facts. Approval layers the times
 * over the raw punches and never changes them (BR-10).
 */
export function RegularizationApprovalDetail({ request, headingId }: { request: Regularization; headingId: string }) {
  const t = useTranslations("approvals.regularization")
  const day = useAttendanceDay(request.employee.publicId, request.attendanceDate)
  const recorded = day.data

  return (
    <article aria-labelledby={headingId} className="grid gap-2">
      <header className="flex items-start gap-1.5">
        <Avatar name={request.employee.fullName} className="size-6 text-14" />
        <div className="min-w-0">
          <h2 id={headingId} tabIndex={-1} className="font-heading text-24 font-semibold text-ink outline-none">
            {request.employee.fullName}
          </h2>
          <p className="text-13 text-ink-muted">
            <Link href={`/employees/${request.employee.publicId}`} className="font-mono hover:text-brand hover:underline">
              {request.employee.employeeCode}
            </Link>
            {" · "}
            {t("raised", { time: formatInstant(request.createdAt) })}
          </p>
        </div>
      </header>

      <dl className="grid gap-1 sm:grid-cols-3">
        <div className="rounded-md bg-surface-muted px-1.25 py-1">
          <dt className="text-12 text-ink-muted">{t("date")}</dt>
          <dd className="mt-0.25 text-16 font-semibold">{format(parseISO(request.attendanceDate), "EEE d MMM yyyy")}</dd>
        </div>
        <div className="rounded-md bg-surface-muted px-1.25 py-1">
          <dt className="text-12 text-ink-muted">{t("requestedIn")}</dt>
          <dd className="mt-0.25 font-mono text-16 font-semibold tabular">{formatClockOn(request.requestedInLocal, request.attendanceDate) || "—"}</dd>
        </div>
        <div className="rounded-md bg-surface-muted px-1.25 py-1">
          <dt className="text-12 text-ink-muted">{t("requestedOut")}</dt>
          <dd className="mt-0.25 font-mono text-16 font-semibold tabular">{formatClockOn(request.requestedOutLocal, request.attendanceDate) || "—"}</dd>
        </div>
      </dl>

      <section>
        <h3 className="text-12 font-semibold tracking-wide text-ink-muted uppercase">{t("reason")}</h3>
        <p className="mt-0.25 text-14 whitespace-pre-line">{request.reason}</p>
      </section>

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
                {recorded.processed.anomalyNote && <span>· {recorded.processed.anomalyNote}</span>}
              </p>
            )}
          </div>
        )}
      </section>

      <p className="text-13 text-ink-muted">{t("effect")}</p>
    </article>
  )
}
