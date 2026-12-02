"use client"

import { useTranslations } from "next-intl"

import { StatusPill } from "@/components/status-pill"
import type { OvertimeRecord } from "@/lib/api/overtime-types"
import type { DayType } from "@/lib/api/scheduling-types"
import { formatFactor, formatMinutes, formatMultiplier, overtimeStanding } from "@/lib/overtime-format"
import { cn } from "@/lib/utils"

/**
 * A day type as the attendance screens show it: weekly offs and holidays in their status hue and letter code
 * (WO, H); a working day neutral, because it isn't a status of its own.
 */
export function DayTypePill({ dayType, className }: { dayType: DayType; className?: string }) {
  const t = useTranslations("overtime.dayType")
  if (dayType === "WeeklyOff") return <StatusPill status="weeklyOff" showLabel className={className} />
  if (dayType === "Holiday") return <StatusPill status="holiday" showLabel className={className} />
  return (
    <span className={cn("inline-flex h-2.5 items-center rounded-pill border border-rule px-0.5 text-12 font-medium whitespace-nowrap text-ink-muted", className)}>
      {t("Working")}
    </span>
  )
}

/**
 * Where a record stands, in words: what it waits for first (HR's cap release, then the manager), else the
 * outcome. A workflow state, not an attendance status, so it stays out of the status palette like the leave
 * and regularization badges; a held cap uses the danger red because payroll is blocked until someone acts.
 */
export function OvertimeStandingBadge({ record, className }: { record: OvertimeRecord; className?: string }) {
  const t = useTranslations("overtime.standing")
  const standing = overtimeStanding(record)
  return (
    <span
      className={cn(
        "inline-flex h-2.5 shrink-0 items-center rounded-pill border px-0.5 text-12 font-semibold whitespace-nowrap",
        standing === "capHeld" && "border-danger/30 bg-danger/5 text-danger",
        standing === "pending" && "border-brand/30 bg-brand-soft text-brand",
        standing === "approved" && "border-rule bg-surface text-ink",
        standing === "ready" && "border-rule bg-surface text-ink",
        standing === "rejected" && "border-rule bg-surface-muted text-ink-muted line-through decoration-1",
        className,
      )}
    >
      {t(standing)}
    </span>
  )
}

/** Which caps a record is above, as small flags; nothing when it is within both. */
export function CapFlags({ record, className }: { record: OvertimeRecord; className?: string }) {
  const t = useTranslations("overtime.caps")
  if (!record.exceedsDailyCap && !record.exceedsMonthlyCap) return null
  const released = !!record.capOverriddenAtUtc
  return (
    <span className={cn("inline-flex flex-wrap gap-0.5", className)}>
      {record.exceedsDailyCap && <CapFlag released={released}>{t("daily")}</CapFlag>}
      {record.exceedsMonthlyCap && <CapFlag released={released}>{t("monthly")}</CapFlag>}
      {released && <span className="text-12 text-ink-muted">{t("released")}</span>}
    </span>
  )
}

function CapFlag({ released, children }: { released: boolean; children: React.ReactNode }) {
  return (
    <span
      className={cn(
        "inline-flex h-2.5 items-center rounded-sm border px-0.5 text-12 font-semibold whitespace-nowrap",
        released ? "border-rule text-ink-muted" : "border-danger/40 text-danger",
      )}
    >
      {children}
    </span>
  )
}

/**
 * The record's sum in one line, so the number is never magic: counted minutes × the day type's multiplier =
 * the equivalent minutes payroll pays. All three figures come from the API.
 */
export function OvertimeSum({ record, className }: { record: Pick<OvertimeRecord, "rawOtMinutes" | "appliedMultiplier" | "equivalentMinutes">; className?: string }) {
  const t = useTranslations("overtime.sum")
  return (
    <span className={cn("font-mono tabular whitespace-nowrap", className)} aria-label={t("label", {
      raw: formatMinutes(record.rawOtMinutes),
      multiplier: formatMultiplier(record.appliedMultiplier),
      equivalent: formatMinutes(record.equivalentMinutes),
    })}>
      <span aria-hidden="true">
        {formatMinutes(record.rawOtMinutes)}
        <span className="text-ink-muted"> × {formatFactor(record.appliedMultiplier)} = </span>
        <span className="font-semibold text-ink">{formatMinutes(record.equivalentMinutes)}</span>
      </span>
    </span>
  )
}

/**
 * How the counted minutes came about: what the punches showed after the threshold and rounding, and, in
 * pre-approved mode, the authorization that limited them (FR-5.5). Null when nothing limited them.
 */
export function useCountedNote() {
  const t = useTranslations("overtime.counted")
  return (record: Pick<OvertimeRecord, "punchedOtMinutes" | "authorizedMinutes" | "rawOtMinutes">): string | null => {
    if (record.authorizedMinutes === null) return null
    if (record.punchedOtMinutes <= record.rawOtMinutes) return t("withinAuthorization", { authorized: formatMinutes(record.authorizedMinutes) })
    return t("limited", { punched: formatMinutes(record.punchedOtMinutes), authorized: formatMinutes(record.authorizedMinutes) })
  }
}
