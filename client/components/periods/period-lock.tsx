"use client"

import { format, parseISO } from "date-fns"
import { ChevronLeftIcon, ChevronRightIcon, CircleAlertIcon, LockIcon, LockOpenIcon, Grid3x3Icon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useState } from "react"

import { FormAlert } from "@/components/forms/form-alert"
import { ReasonBox } from "@/components/leave/leave-dialogs"
import { PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Skeleton } from "@/components/ui/skeleton"
import type { AttendanceDailySummary } from "@/lib/api/attendance-types"
import { useErrorText, useMessageText } from "@/lib/api/errors"
import { useMonthSummary, usePeriodMutations, usePeriods } from "@/lib/api/report-queries"
import type { AttendancePeriod } from "@/lib/api/report-types"
import { formatInstant } from "@/lib/attendance-format"
import { todayInBusinessZone } from "@/lib/dates"
import { Permissions } from "@/lib/permissions"
import { monthRange, periodParamsSchema, UNLOCK_REASON_MAX } from "@/lib/schemas/reports"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

/** Where a month stands, from the API's status and whether it has ended. */
type Standing = "locked" | "ready" | "running" | "upcoming"

function standingOf(period: AttendancePeriod, thisMonth: string): Standing {
  if (period.status === "Locked") return "locked"
  if (period.canLock) return "ready"
  return monthKey(period) === thisMonth ? "running" : "upcoming"
}

function monthKey(period: Pick<AttendancePeriod, "year" | "month">) {
  return `${period.year}-${String(period.month).padStart(2, "0")}`
}

/**
 * Screen 25, Period Lock (FR-10): a board of the year's twelve months with each one's lock state. A month
 * that has ended can be locked (`period.lock`): from then on no punch, import, regularization, leave, OT,
 * roster change or processing run can touch it, which the API enforces. Unlocking (`period.unlock`, HR
 * managers only) takes a typed reason (§4.5), which goes to the audit log with the unlock.
 *
 * Before locking, an open month shows what processing left in it (pending days, anomalies), so HR locks
 * a month they have checked rather than one they hope is right.
 */
export function PeriodLock() {
  const t = useTranslations("periods")
  const errorText = useErrorText()
  const { can } = useSession()
  const [params, setParams] = useUrlState(periodParamsSchema)
  const periods = usePeriods(params.year)
  const thisMonth = todayInBusinessZone().slice(0, 7)

  const [locking, setLocking] = useState<AttendancePeriod | null>(null)
  const [unlocking, setUnlocking] = useState<AttendancePeriod | null>(null)

  const list = periods.data ?? []
  const lockedCount = list.filter((p) => p.status === "Locked").length
  const readyCount = list.filter((p) => p.status !== "Locked" && p.canLock).length

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("title")}
        description={periods.data ? t("description", { year: params.year, locked: lockedCount, ready: readyCount }) : t("intro")}
        actions={
          <div className="flex items-center gap-0.5" role="group" aria-label={t("yearLabel")}>
            <Button variant="outline" size="icon" aria-label={t("previousYear")} onClick={() => setParams({ year: params.year - 1 })} disabled={params.year <= 2000}>
              <ChevronLeftIcon aria-hidden="true" />
            </Button>
            <span className="min-w-8 text-center font-heading text-20 font-semibold text-on-band tabular-nums" aria-live="polite">
              {params.year}
            </span>
            <Button variant="outline" size="icon" aria-label={t("nextYear")} onClick={() => setParams({ year: params.year + 1 })} disabled={params.year >= 2099}>
              <ChevronRightIcon aria-hidden="true" />
            </Button>
          </div>
        }
      />
      <PageBody className="grid gap-2">
        <p className="rounded-card bg-surface px-2 py-1.5 text-14 text-ink-muted shadow-card">{t("whatLocks")}</p>
        {periods.isError && !periods.data ? (
          <FormAlert>
            <p>{errorText(periods.error)}</p>
          </FormAlert>
        ) : (
          <ol
            aria-label={t("boardLabel", { year: params.year })}
            className={cn("grid gap-2 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4", periods.isPlaceholderData && "opacity-60 transition-opacity")}
          >
            {periods.isPending
              ? Array.from({ length: 12 }, (_, i) => (
                  <li key={i} aria-hidden="true">
                    <Skeleton className="h-[196px] rounded-card" />
                  </li>
                ))
              : list.map((period) => (
                  <MonthCard
                    key={period.month}
                    period={period}
                    standing={standingOf(period, thisMonth)}
                    canLock={can(Permissions.Period.Lock)}
                    canUnlock={can(Permissions.Period.Unlock)}
                    onLock={() => setLocking(period)}
                    onUnlock={() => setUnlocking(period)}
                  />
                ))}
          </ol>
        )}
      </PageBody>

      {locking && <LockDialog period={locking} onClose={() => setLocking(null)} />}
      {unlocking && <UnlockDialog period={unlocking} onClose={() => setUnlocking(null)} />}
    </div>
  )
}

function MonthCard({
  period,
  standing,
  canLock,
  canUnlock,
  onLock,
  onUnlock,
}: {
  period: AttendancePeriod
  standing: Standing
  canLock: boolean
  canUnlock: boolean
  onLock: () => void
  onUnlock: () => void
}) {
  const t = useTranslations("periods")
  const key = monthKey(period)
  const name = format(parseISO(`${key}-01`), "MMMM")
  const range = monthRange(key)
  // What processing left in the month: only worth asking for a month that could be locked now.
  const summary = useMonthSummary({ fromDate: range.from, toDate: range.to }, standing === "ready")

  return (
    <li
      aria-labelledby={`period-${key}`}
      className={cn(
        "flex min-h-[196px] flex-col rounded-card bg-surface p-2 shadow-card",
        standing === "locked" && "ring-1 ring-brand/30",
        standing === "upcoming" && "bg-surface/70",
      )}
    >
      <div className="flex items-start justify-between gap-1">
        <h2 id={`period-${key}`} className="font-heading text-20 font-semibold text-ink">
          {name}
          <span className="sr-only"> {period.year}</span>
        </h2>
        <StandingBadge standing={standing} />
      </div>

      <div className="mt-1 grid flex-1 content-start gap-0.5 text-13 text-ink-muted">
        {standing === "locked" && period.lockedAtUtc && (
          <p>{t("lockedBy", { name: period.lockedBy ?? t("someone"), time: formatInstant(period.lockedAtUtc) })}</p>
        )}
        {standing === "ready" && <Readiness summary={summary.data} loading={summary.isPending} />}
        {standing === "running" && <p>{t("runningBody", { end: format(parseISO(range.to), "d MMMM") })}</p>}
        {standing === "upcoming" && <p>{t("upcomingBody")}</p>}
        {period.unlockedAtUtc && (
          <div className="mt-0.5 rounded-md bg-surface-muted px-1 py-0.5">
            <p>{t("unlockedBy", { name: period.unlockedBy ?? t("someone"), time: formatInstant(period.unlockedAtUtc) })}</p>
            {period.unlockReason && <p className="text-ink">“{period.unlockReason}”</p>}
          </div>
        )}
      </div>

      <div className="mt-1.5 flex flex-wrap items-center gap-1">
        {standing === "ready" && canLock && (
          <Button size="sm" onClick={onLock}>
            <LockIcon aria-hidden="true" />
            {t("lock")}
            <span className="sr-only"> {name}</span>
          </Button>
        )}
        {standing === "locked" &&
          (canUnlock ? (
            <Button size="sm" variant="outline" onClick={onUnlock}>
              <LockOpenIcon aria-hidden="true" />
              {t("unlock")}
              <span className="sr-only"> {name}</span>
            </Button>
          ) : (
            <p className="text-12 text-ink-muted">{t("unlockNeedsManager")}</p>
          ))}
        {(standing === "ready" || standing === "locked" || standing === "running") && (
          <Button asChild size="sm" variant="ghost">
            <Link href={`/attendance/muster?month=${key}`}>
              <Grid3x3Icon aria-hidden="true" />
              {t("musterRoll")}
              <span className="sr-only"> {name}</span>
            </Link>
          </Button>
        )}
      </div>
    </li>
  )
}

/** The lock state as a badge. Not an attendance status, so it stays in the brand teal and neutrals. */
function StandingBadge({ standing }: { standing: Standing }) {
  const t = useTranslations("periods.standing")
  return (
    <span
      className={cn(
        "inline-flex h-2.5 shrink-0 items-center gap-0.5 rounded-pill border px-0.75 text-12 font-semibold",
        standing === "locked" && "border-brand bg-brand text-white",
        standing === "ready" && "border-brand/40 text-brand",
        standing === "running" && "border-rule bg-surface-muted text-ink-muted",
        standing === "upcoming" && "border-dashed border-rule text-ink-muted",
      )}
    >
      {standing === "locked" ? <LockIcon aria-hidden="true" className="size-1.25" /> : null}
      {t(standing)}
    </span>
  )
}

/** What processing left in an ended, open month: what HR checks before locking it. */
function Readiness({ summary, loading }: { summary: AttendanceDailySummary | undefined; loading: boolean }) {
  const t = useTranslations("periods.readiness")
  if (loading) return <Skeleton className="h-4 w-full" />
  if (!summary) return null
  if (summary.days === 0) return <p className="flex items-start gap-0.5 text-ink"><CircleAlertIcon aria-hidden="true" className="mt-0.25 size-1.75 shrink-0 text-late" />{t("nothingProcessed")}</p>
  return (
    <dl className="grid grid-cols-3 gap-0.5">
      <Figure label={t("days")} value={summary.days} />
      <Figure label={t("pending")} value={summary.pending} warn={summary.pending > 0} />
      <Figure label={t("anomalies")} value={summary.anomalies} warn={summary.anomalies > 0} />
    </dl>
  )
}

function Figure({ label, value, warn }: { label: string; value: number; warn?: boolean }) {
  return (
    <div className="rounded-md bg-surface-muted px-0.75 py-0.5">
      <dt className="text-12 text-ink-muted">{label}</dt>
      <dd className={cn("font-mono text-16 font-semibold tabular-nums", warn ? "text-danger" : "text-ink")}>{value.toLocaleString("en")}</dd>
    </div>
  )
}

function LockDialog({ period, onClose }: { period: AttendancePeriod; onClose: () => void }) {
  const t = useTranslations("periods.lockDialog")
  const errorText = useErrorText()
  const { lock } = usePeriodMutations()
  const key = monthKey(period)
  const name = format(parseISO(`${key}-01`), "MMMM yyyy")
  const range = monthRange(key)
  const summary = useMonthSummary({ fromDate: range.from, toDate: range.to }, true)
  const open = summary.data ? summary.data.pending + summary.data.anomalies : 0

  const submit = async () => {
    try {
      await lock.mutateAsync({ year: period.year, month: period.month })
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="sm:max-w-[520px]">
        <DialogHeader>
          <DialogTitle>{t("title", { month: name })}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
        <ul className="grid list-disc gap-0.25 pl-2 text-14 text-ink">
          <li>{t("effectPunches")}</li>
          <li>{t("effectRequests")}</li>
          <li>{t("effectProcessing")}</li>
        </ul>
        {open > 0 && summary.data && (
          <div className="flex items-start gap-1 rounded-md border border-late/30 bg-late/5 px-1.5 py-1 text-14">
            <CircleAlertIcon aria-hidden="true" className="mt-0.25 size-2 shrink-0 text-late" />
            <p>{t("openIssues", { pending: summary.data.pending, anomalies: summary.data.anomalies })}</p>
          </div>
        )}
        {lock.isError && (
          <FormAlert>
            <p>{errorText(lock.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button onClick={submit} disabled={lock.isPending}>
            <LockIcon aria-hidden="true" />
            {t("confirm", { month: name })}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Unlocking is the destructive way round: a typed reason (§4.5, FR-10.2), kept in the audit log. */
function UnlockDialog({ period, onClose }: { period: AttendancePeriod; onClose: () => void }) {
  const t = useTranslations("periods.unlockDialog")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { unlock } = usePeriodMutations()
  const [reason, setReason] = useState("")
  const [touched, setTouched] = useState(false)
  const missing = !reason.trim()
  const name = format(parseISO(`${monthKey(period)}-01`), "MMMM yyyy")

  const submit = async () => {
    setTouched(true)
    if (missing) return
    try {
      await unlock.mutateAsync({ year: period.year, month: period.month, reason: reason.trim() })
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="sm:max-w-[520px]">
        <DialogHeader>
          <DialogTitle>{t("title", { month: name })}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
        {period.lockedAtUtc && (
          <p className="rounded-md bg-surface-muted px-1.25 py-1 text-14 text-ink-muted">
            {t("lockedSince", { name: period.lockedBy ?? "—", time: formatInstant(period.lockedAtUtc) })}
          </p>
        )}
        <ReasonBox
          label={t("reason")}
          value={reason}
          onChange={setReason}
          required
          autoFocus
          maxLength={UNLOCK_REASON_MAX}
          error={touched && missing ? messageText("validation.unlockReason") : undefined}
          onSubmitShortcut={submit}
        />
        {unlock.isError && (
          <FormAlert>
            <p>{errorText(unlock.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button variant="destructive" onClick={submit} disabled={unlock.isPending}>
            <LockOpenIcon aria-hidden="true" />
            {t("confirm", { month: name })}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
