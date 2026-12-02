"use client"

import { addMonths, endOfMonth, format, parseISO } from "date-fns"
import { ChevronLeftIcon, ChevronRightIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useMemo } from "react"
import { z } from "zod"

import { FormAlert } from "@/components/forms/form-alert"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { useErrorText } from "@/lib/api/errors"
import { useEffectiveOvertimeRules, useOvertimeRecords } from "@/lib/api/overtime-queries"
import type { EffectiveOvertimeRule, OvertimeRecord } from "@/lib/api/overtime-types"
import { useEmployee } from "@/lib/api/queries"
import { DayTypes, type DayType } from "@/lib/api/scheduling-types"
import { todayInBusinessZone } from "@/lib/dates"
import { formatMinutes, formatMultiplier, sumOvertime } from "@/lib/overtime-format"
import { OVERTIME_MAX_PAGE_SIZE } from "@/lib/schemas/overtime"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { CapFlags, DayTypePill, OvertimeStandingBadge, OvertimeSum, useCountedNote } from "./overtime-bits"

const thisMonth = () => todayInBusinessZone().slice(0, 7)

const paramsSchema = z.object({
  month: z
    .string()
    .regex(/^20\d\d-(0[1-9]|1[0-2])$/)
    .default(thisMonth)
    .catch(thisMonth),
})

/**
 * Screen 10, My Overtime: a month of the employee's OT, so the figure is explainable rather than magic. The
 * headline (equivalent hours) is followed by the sum that makes it, per day type (counted minutes × the rate =
 * equivalent), then every day with its own sum and where it stands, then the rules that produced them.
 * Every figure comes from the API; the page only adds them up. Mobile-first (§4.6).
 */
export function MyOvertime() {
  const t = useTranslations("overtime.mine")
  const errorText = useErrorText()
  const { employeeId } = useSession()
  const [params, setParams] = useUrlState(paramsSchema)

  const first = parseISO(`${params.month}-01`)
  const fromDate = format(first, "yyyy-MM-dd")
  const toDate = format(endOfMonth(first), "yyyy-MM-dd")
  const today = todayInBusinessZone()
  // The rules in force on the month's last day, or today while the month is running.
  const ruleDate = today >= fromDate && today <= toDate ? today : toDate

  const records = useOvertimeRecords(
    { employeeId: employeeId ?? undefined, fromDate, toDate, pageSize: OVERTIME_MAX_PAGE_SIZE },
    { enabled: !!employeeId },
  )
  const employee = useEmployee(employeeId ?? "", !!employeeId)
  const rules = useEffectiveOvertimeRules(employee.data?.department.publicId, ruleDate, !!employee.data)

  // Oldest first: a month reads like a calendar. The API pages newest first.
  const days = useMemo(
    () => [...(records.data?.items ?? [])].sort((a, b) => a.attendanceDate.localeCompare(b.attendanceDate)),
    [records.data],
  )
  const monthlyCap = rules.data?.find((rule) => rule.dayType === "Working")?.rule?.monthlyCapMinutes ?? null

  const step = (months: number) => setParams({ month: format(addMonths(first, months), "yyyy-MM") })

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader title={t("title")} description={t("description")}>
        <div className="flex items-center gap-0.5 text-on-band" role="group" aria-label={t("monthLabel")}>
          <Button variant="ghost" size="icon-sm" aria-label={t("previousMonth")} onClick={() => step(-1)} disabled={params.month <= "2000-01"}>
            <ChevronLeftIcon aria-hidden="true" />
          </Button>
          <span className="min-w-15 text-center font-heading text-20 font-semibold" aria-live="polite">
            {format(first, "MMMM yyyy")}
          </span>
          <Button variant="ghost" size="icon-sm" aria-label={t("nextMonth")} onClick={() => step(1)} disabled={params.month >= thisMonth()}>
            <ChevronRightIcon aria-hidden="true" />
          </Button>
        </div>
      </PageHeader>

      <PageBody className="grid gap-2">
        {!employeeId ? (
          <section className="rounded-card bg-surface p-3 shadow-card">
            <p className="text-14 text-ink-muted">{t("noEmployee")}</p>
          </section>
        ) : records.isError && !records.data ? (
          <section className="rounded-card bg-surface p-2 shadow-card">
            <FormAlert>
              <p>{errorText(records.error)}</p>
            </FormAlert>
          </section>
        ) : records.isPending ? (
          <div className="grid gap-2" aria-hidden="true">
            <Skeleton className="h-16 rounded-card" />
            <Skeleton className="h-20 rounded-card" />
          </div>
        ) : (
          <div className={cn("grid gap-2", records.isPlaceholderData && "opacity-60")}>
            <Summary records={days} monthlyCap={monthlyCap} month={format(first, "MMMM")} />
            {days.length > 0 && <Breakdown records={days} />}
            {days.length > 0 && <DayList records={days} />}
            <HowCounted rules={rules.data} loading={employee.isPending || rules.isPending} />
          </div>
        )}
      </PageBody>
    </div>
  )
}

/** The headline: what the month's OT is worth, then the counted minutes it comes from and how much is cleared for payroll. */
function Summary({ records, monthlyCap, month }: { records: OvertimeRecord[]; monthlyCap: number | null; month: string }) {
  const t = useTranslations("overtime.mine")
  const total = sumOvertime(records)
  const rejected = records.filter((record) => record.status === "Rejected").length

  if (records.length === 0) {
    return (
      <section className="rounded-card bg-surface p-2 shadow-card sm:p-3">
        <CardTitle>{t("emptyTitle", { month })}</CardTitle>
        <p className="mt-0.5 text-14 text-ink-muted">{t("emptyBody")}</p>
      </section>
    )
  }

  const capShare = monthlyCap ? Math.min(1, total.raw / monthlyCap) : null

  return (
    <section className="rounded-card bg-surface p-2 shadow-card sm:p-3" aria-labelledby="ot-summary">
      <h2 id="ot-summary" className="sr-only">
        {t("summaryLabel")}
      </h2>
      <dl className="grid grid-cols-2 gap-1.5 sm:grid-cols-4">
        <div className="col-span-2 sm:col-span-1">
          <dt className="text-13 text-ink-muted">{t("equivalent")}</dt>
          <dd className="font-heading text-36 leading-none font-semibold text-ink tabular">{formatMinutes(total.equivalent)}</dd>
        </div>
        <Figure label={t("counted")} value={formatMinutes(total.raw)} />
        <Figure label={t("days")} value={String(total.days)} />
        <Figure label={t("cleared")} value={formatMinutes(total.approved)} />
      </dl>
      <p className="mt-1.5 text-14 text-ink">
        {t("sentence", { counted: formatMinutes(total.raw), equivalent: formatMinutes(total.equivalent) })}
        {rejected > 0 && <span className="text-ink-muted"> {t("rejectedNote", { count: rejected })}</span>}
      </p>
      {monthlyCap !== null && capShare !== null && (
        <div className="mt-1.5 grid gap-0.5">
          <div className="flex justify-between text-13 text-ink-muted">
            <span>{t("monthlyCap")}</span>
            <span className="tabular">{t("capOf", { used: formatMinutes(total.raw), cap: formatMinutes(monthlyCap) })}</span>
          </div>
          <div
            role="meter"
            aria-label={t("monthlyCap")}
            aria-valuemin={0}
            aria-valuemax={monthlyCap}
            aria-valuenow={Math.min(total.raw, monthlyCap)}
            className="h-1 overflow-hidden rounded-pill bg-surface-muted"
          >
            <div className={cn("h-full rounded-pill", total.raw > monthlyCap ? "bg-danger" : "bg-overtime")} style={{ width: `${capShare * 100}%` }} />
          </div>
        </div>
      )}
    </section>
  )
}

function Figure({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-13 text-ink-muted">{label}</dt>
      <dd className="text-20 font-semibold text-ink tabular">{value}</dd>
    </div>
  )
}

/**
 * The sum per day type: days, counted minutes, the rate and what they are worth. A rate that changed mid-month
 * (a new rule) gets a row of its own, so each row still multiplies out. Rejected OT isn't counted.
 */
function Breakdown({ records }: { records: OvertimeRecord[] }) {
  const t = useTranslations("overtime.mine")
  const rows = useMemo(() => {
    const groups = new Map<string, { dayType: DayType; multiplier: number; days: number; raw: number; equivalent: number }>()
    for (const record of records) {
      if (record.status === "Rejected") continue
      const key = `${record.dayType}|${record.appliedMultiplier}`
      const group = groups.get(key) ?? { dayType: record.dayType, multiplier: record.appliedMultiplier, days: 0, raw: 0, equivalent: 0 }
      group.days += 1
      group.raw += record.rawOtMinutes
      group.equivalent += record.equivalentMinutes
      groups.set(key, group)
    }
    return [...groups.values()].sort((a, b) => DayTypes.indexOf(a.dayType) - DayTypes.indexOf(b.dayType) || a.multiplier - b.multiplier)
  }, [records])
  const total = sumOvertime(records)

  return (
    <section className="rounded-card bg-surface shadow-card" aria-labelledby="ot-breakdown">
      <div className="border-b border-rule-soft px-2 py-1.5 sm:px-3">
        <CardTitle id="ot-breakdown">{t("byDayType")}</CardTitle>
      </div>
      <div className="overflow-x-auto">
        <table className="w-full text-13 whitespace-nowrap sm:text-14">
          <thead className="bg-surface-muted text-12 text-ink-muted">
            <tr>
              <th scope="col" className="px-2 py-0.75 text-left font-medium sm:px-3">
                {t("dayType")}
              </th>
              <th scope="col" className="px-1 py-0.75 text-right font-medium">
                {t("daysShort")}
              </th>
              <th scope="col" className="px-1 py-0.75 text-right font-medium">
                {t("countedShort")}
              </th>
              <th scope="col" className="px-1 py-0.75 text-right font-medium">
                {t("rate")}
              </th>
              <th scope="col" className="px-2 py-0.75 text-right font-medium sm:px-3">
                {t("equivalentShort")}
              </th>
            </tr>
          </thead>
          <tbody className="divide-y divide-rule-soft">
            {rows.map((row) => (
              <tr key={`${row.dayType}|${row.multiplier}`}>
                <th scope="row" className="px-2 py-1 text-left font-normal sm:px-3">
                  <DayTypePill dayType={row.dayType} />
                </th>
                <td className="px-1 py-1 text-right">{row.days}</td>
                <td className="px-1 py-1 text-right font-mono">{formatMinutes(row.raw)}</td>
                <td className="px-1 py-1 text-right font-mono text-ink-muted">{formatMultiplier(row.multiplier)}</td>
                <td className="px-2 py-1 text-right font-mono font-semibold sm:px-3">{formatMinutes(row.equivalent)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot className="border-t border-rule font-semibold">
            <tr>
              <th scope="row" className="px-2 py-1 text-left sm:px-3">
                {t("total")}
              </th>
              <td className="px-1 py-1 text-right">{total.days}</td>
              <td className="px-1 py-1 text-right font-mono">{formatMinutes(total.raw)}</td>
              <td />
              <td className="px-2 py-1 text-right font-mono sm:px-3">{formatMinutes(total.equivalent)}</td>
            </tr>
          </tfoot>
        </table>
      </div>
    </section>
  )
}

/** Every day with OT: its own sum, how the counted minutes came about, and where it stands. */
function DayList({ records }: { records: OvertimeRecord[] }) {
  const t = useTranslations("overtime.mine")
  const countedNote = useCountedNote()

  return (
    <section className="rounded-card bg-surface shadow-card" aria-labelledby="ot-days">
      <div className="border-b border-rule-soft px-2 py-1.5 sm:px-3">
        <CardTitle id="ot-days">{t("daysTitle")}</CardTitle>
      </div>
      <ul className="divide-y divide-rule-soft">
        {records.map((record) => {
          const note = countedNote(record)
          return (
            <li key={record.publicId} className="grid gap-0.5 px-2 py-1.25 sm:grid-cols-[150px_1fr_auto] sm:items-start sm:gap-1.5 sm:px-3">
              <div className="flex items-center gap-1 sm:block">
                <p className="text-14 font-semibold text-ink">{format(parseISO(record.attendanceDate), "EEE d MMM")}</p>
                <DayTypePill dayType={record.dayType} className="sm:mt-0.25" />
              </div>
              <div className="grid gap-0.25 text-14">
                <OvertimeSum record={record} className={cn(record.status === "Rejected" && "line-through decoration-1 opacity-60")} />
                {note && <p className="text-13 text-ink-muted">{note}</p>}
                <CapFlags record={record} />
                {record.status === "Rejected" && record.approverComment && (
                  <p className="text-13 text-ink-muted">{t("rejectedBecause", { name: record.approver?.fullName ?? "", reason: record.approverComment })}</p>
                )}
                {record.status === "Approved" && record.approverComment && (
                  <p className="text-13 text-ink-muted">“{record.approverComment}” · {record.approver?.fullName}</p>
                )}
                {record.overrideReason && (
                  <p className="text-13 text-ink-muted">{t("releasedBecause", { name: record.capOverriddenBy?.fullName ?? "", reason: record.overrideReason })}</p>
                )}
              </div>
              <OvertimeStandingBadge record={record} className="justify-self-start sm:justify-self-end" />
            </li>
          )
        })}
      </ul>
    </section>
  )
}

/** The rules that produce the figures, in words: rate, when OT starts, rounding, caps and the mode. */
function HowCounted({ rules, loading }: { rules: EffectiveOvertimeRule[] | undefined; loading: boolean }) {
  const t = useTranslations("overtime.rules")
  return (
    <section className="rounded-card bg-surface shadow-card" aria-labelledby="ot-rules">
      <div className="border-b border-rule-soft px-2 py-1.5 sm:px-3">
        <CardTitle id="ot-rules">{t("title")}</CardTitle>
      </div>
      {loading ? (
        <div className="p-2" aria-hidden="true">
          <Skeleton className="h-8 rounded-md" />
        </div>
      ) : (
        <ul className="grid gap-1 p-2 sm:grid-cols-3 sm:p-3">
          {(rules ?? []).map(({ dayType, rule }) => (
            <li key={dayType} className="grid content-start gap-0.5 rounded-md bg-surface-muted px-1.25 py-1 text-13">
              <div className="flex items-center justify-between gap-1">
                <DayTypePill dayType={dayType} />
                {rule && <span className="font-mono text-16 font-semibold">{formatMultiplier(rule.multiplier)}</span>}
              </div>
              {!rule ? (
                <p className="text-ink-muted">{t("none")}</p>
              ) : (
                <>
                  <p>{dayType === "Working" ? t("startsWorking", { minutes: rule.minimumMinutes }) : t("startsOff", { minutes: rule.minimumMinutes })}</p>
                  {rule.roundingMinutes > 0 && <p>{t(rule.roundingMode === "Down" ? "roundDown" : "roundNearest", { minutes: rule.roundingMinutes })}</p>}
                  <p className="text-ink-muted">
                    {rule.dailyCapMinutes !== null ? t("dailyCap", { cap: formatMinutes(rule.dailyCapMinutes) }) : t("noDailyCap")}
                    {" · "}
                    {rule.monthlyCapMinutes !== null ? t("monthlyCap", { cap: formatMinutes(rule.monthlyCapMinutes) }) : t("noMonthlyCap")}
                  </p>
                  {rule.requiresPreApproval && <p className="font-medium text-ink">{t("preApproval")}</p>}
                </>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
