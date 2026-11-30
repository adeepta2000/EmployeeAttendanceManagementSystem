"use client"

import { useTranslations } from "next-intl"

import type { LeaveApplication, LeaveApplicationStatus } from "@/lib/api/leave-types"
import { formatDayCount, initials } from "@/lib/leave-format"
import { cn } from "@/lib/utils"

/**
 * An application's workflow state. Like regularization requests, these are not attendance statuses, so they
 * stay out of the status palette: neutral tiles, with the decided ones marked by weight.
 */
export function LeaveStatusBadge({ application, className }: { application: Pick<LeaveApplication, "status">; className?: string }) {
  const t = useTranslations("leave.status")
  const status: LeaveApplicationStatus = application.status
  return (
    <span
      className={cn(
        "inline-flex h-2.5 shrink-0 items-center rounded-pill border px-0.5 text-12 font-semibold whitespace-nowrap",
        (status === "Pending" || status === "ManagerApproved") && "border-brand/30 bg-brand-soft text-brand",
        status === "Approved" && "border-rule bg-surface text-ink",
        status === "Rejected" && "border-danger/30 bg-danger/5 text-danger",
        (status === "Cancelled" || status === "Draft") && "border-rule bg-surface-muted text-ink-muted line-through decoration-1",
        className,
      )}
    >
      {t(status)}
    </span>
  )
}

/** "3 days", "0.5 days": the decimal stays visible, so a half day never reads as a whole one. */
export function DayCount({ days, className }: { days: number; className?: string }) {
  const t = useTranslations("leave")
  return <span className={cn("tabular", className)}>{t("days", { count: days, days: formatDayCount(days) })}</span>
}

/** The photo's stand-in (no photos are stored): initials on a neutral disc. */
export function Avatar({ name, className }: { name: string; className?: string }) {
  return (
    <span
      aria-hidden="true"
      className={cn(
        "inline-flex size-4 shrink-0 items-center justify-center rounded-full bg-brand-soft text-12 font-semibold text-brand",
        className,
      )}
    >
      {initials(name)}
    </span>
  )
}
