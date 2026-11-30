"use client"

import { format, parseISO } from "date-fns"
import { ArrowRightIcon, PaperclipIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"

import { Avatar, DayCount, LeaveStatusBadge } from "@/components/leave/leave-bits"
import { Skeleton } from "@/components/ui/skeleton"
import { useLeaveApplications } from "@/lib/api/leave-queries"
import type { LeaveApplication } from "@/lib/api/leave-types"
import { formatInstant } from "@/lib/attendance-format"
import { formatDayCount, formatLeaveRange } from "@/lib/leave-format"
import { cn } from "@/lib/utils"

const LIVE: ReadonlySet<string> = new Set(["Pending", "ManagerApproved", "Approved"])

/**
 * Screen 15, the approval detail for leave: everything needed to decide, side by side. The figures that
 * matter (dates, days, balance after approval) come first; then the reason and document, the trail so far,
 * who else in scope is away on those dates, and the applicant's recent leave.
 */
export function LeaveApprovalDetail({ application, headingId }: { application: LeaveApplication; headingId: string }) {
  const t = useTranslations("approvals.leave")
  const balances = application.balances ?? []

  return (
    <article aria-labelledby={headingId} className="grid gap-2">
      <header className="flex items-start gap-1.5">
        <Avatar name={application.employee.fullName} className="size-6 text-14" />
        <div className="min-w-0">
          <h2 id={headingId} tabIndex={-1} className="font-heading text-24 font-semibold text-ink outline-none">
            {application.employee.fullName}
          </h2>
          <p className="text-13 text-ink-muted">
            <Link href={`/employees/${application.employee.publicId}`} className="font-mono hover:text-brand hover:underline">
              {application.employee.employeeCode}
            </Link>
            {" · "}
            {t("applied", { time: formatInstant(application.appliedAtUtc) })}
          </p>
        </div>
        <LeaveStatusBadge application={application} className="ml-auto" />
      </header>

      <dl className="grid gap-1 sm:grid-cols-3">
        <Tile label={t("type")}>
          {application.leaveType.name}
          {!application.leaveType.isPaid && <span className="block text-12 font-normal text-ink-muted">{t("unpaid")}</span>}
        </Tile>
        <Tile label={t("dates")}>
          {formatLeaveRange(application.fromDate, application.toDate)}
          <span className="block text-12 font-normal text-ink-muted">
            <DayCount days={application.totalDays} />
          </span>
        </Tile>
        <Tile label={t("balanceAfter")}>
          {balances.length === 0 || !application.leaveType.isPaid ? (
            <span className="text-ink-muted">{t("noBalanceUsed")}</span>
          ) : (
            balances.map((balance) => (
              <span key={balance.year} className="flex items-center gap-0.5">
                {balances.length > 1 && <span className="text-12 font-normal text-ink-muted">{balance.year}</span>}
                {balance.availableDays === null || balance.availableAfter === null ? (
                  <span className="text-danger">{t("noBalance")}</span>
                ) : (
                  <>
                    <span className="font-normal text-ink-muted tabular">{formatDayCount(balance.availableDays)}</span>
                    <ArrowRightIcon aria-label={t("to")} className="size-1.5 text-ink-muted" />
                    <DayCount days={balance.availableAfter} />
                  </>
                )}
              </span>
            ))
          )}
        </Tile>
      </dl>

      {application.awaitingLevel === "Hr" && <p className="rounded-md bg-brand-soft px-1.5 py-1 text-13 text-ink">{t("hrLevel")}</p>}

      <section aria-label={t("daysLabel")}>
        <ul className="flex flex-wrap gap-0.5">
          {application.days.map((day) => (
            <li
              key={day.leaveDate}
              className={cn(
                "rounded-sm border border-rule px-0.5 py-0.25 text-12 tabular",
                day.dayPortion !== "Full" && "border-dashed",
              )}
            >
              {format(parseISO(day.leaveDate), "EEE d MMM")}
              {day.dayPortion !== "Full" && <span className="text-ink-muted"> · {t(`portion.${day.dayPortion}`)}</span>}
            </li>
          ))}
        </ul>
      </section>

      <section>
        <h3 className="text-12 font-semibold tracking-wide text-ink-muted uppercase">{t("reason")}</h3>
        <p className="mt-0.25 text-14 whitespace-pre-line">{application.reason}</p>
        {application.hasAttachment && (
          <a
            href={`/api/backend/leave-applications/${application.publicId}/attachment`}
            target="_blank"
            rel="noopener"
            className="mt-0.5 inline-flex items-center gap-0.5 text-14 font-medium text-brand hover:underline"
          >
            <PaperclipIcon aria-hidden="true" className="size-1.75" />
            {t("attachment")}
          </a>
        )}
      </section>

      {application.approvals.length > 0 && (
        <section>
          <h3 className="text-12 font-semibold tracking-wide text-ink-muted uppercase">{t("trail")}</h3>
          <ol className="mt-0.25 grid gap-0.5 text-14">
            {application.approvals.map((approval) => (
              <li key={`${approval.approvalLevel}-${approval.actionedAtUtc}`}>
                {t(approval.status === "Approved" ? "trailApproved" : "trailRejected", {
                  level: approval.approvalLevel,
                  name: approval.approver.fullName,
                  time: formatInstant(approval.actionedAtUtc),
                })}
                {approval.comment && <span className="text-ink-muted"> · “{approval.comment}”</span>}
              </li>
            ))}
          </ol>
        </section>
      )}

      <AlsoAway application={application} />
      <RecentLeave application={application} />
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

/** Others in the approver's scope with leave on any of these dates: the team cover question. */
function AlsoAway({ application }: { application: LeaveApplication }) {
  const t = useTranslations("approvals.leave")
  const overlapping = useLeaveApplications({ fromDate: application.fromDate, toDate: application.toDate, pageSize: 50 })
  const others = (overlapping.data?.items ?? []).filter(
    (other) => other.publicId !== application.publicId && other.employee.publicId !== application.employee.publicId && LIVE.has(other.status),
  )

  return (
    <section>
      <h3 className="text-12 font-semibold tracking-wide text-ink-muted uppercase">{t("alsoAway")}</h3>
      {overlapping.isPending ? (
        <Skeleton className="mt-0.5 h-2 w-24" />
      ) : others.length === 0 ? (
        <p className="mt-0.25 text-14 text-ink-muted">{t("nobodyElse")}</p>
      ) : (
        <ul className="mt-0.25 grid gap-0.25 text-14">
          {others.slice(0, 8).map((other) => (
            <li key={other.publicId} className="flex flex-wrap items-center gap-0.5">
              <span className="font-medium">{other.employee.fullName}</span>
              <span className="text-ink-muted">{formatLeaveRange(other.fromDate, other.toDate, { year: false })}</span>
              <LeaveStatusBadge application={other} />
            </li>
          ))}
          {others.length > 8 && <li className="text-13 text-ink-muted">{t("andMore", { count: others.length - 8 })}</li>}
        </ul>
      )}
    </section>
  )
}

function RecentLeave({ application }: { application: LeaveApplication }) {
  const t = useTranslations("approvals.leave")
  const recent = useLeaveApplications({ employeeId: application.employee.publicId, pageSize: 6 })
  const others = (recent.data?.items ?? []).filter((other) => other.publicId !== application.publicId).slice(0, 5)

  return (
    <section>
      <h3 className="text-12 font-semibold tracking-wide text-ink-muted uppercase">{t("recent")}</h3>
      {recent.isPending ? (
        <Skeleton className="mt-0.5 h-2 w-24" />
      ) : others.length === 0 ? (
        <p className="mt-0.25 text-14 text-ink-muted">{t("noRecent")}</p>
      ) : (
        <ul className="mt-0.25 grid gap-0.25 text-14">
          {others.map((other) => (
            <li key={other.publicId} className="flex flex-wrap items-center gap-0.5">
              <span>{formatLeaveRange(other.fromDate, other.toDate)}</span>
              <span className="text-ink-muted">
                {other.leaveType.code} · <DayCount days={other.totalDays} />
              </span>
              <LeaveStatusBadge application={other} />
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
