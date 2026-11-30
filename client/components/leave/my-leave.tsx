"use client"

import { ChevronLeftIcon, ChevronRightIcon, PaperclipIcon, PlusIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useState } from "react"
import { z } from "zod"

import { Pagination } from "@/components/data-table/pagination"
import { FormAlert } from "@/components/forms/form-alert"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { useErrorText } from "@/lib/api/errors"
import { useLeaveApplications, useLeaveBalances, useLeaveTypes } from "@/lib/api/leave-queries"
import type { LeaveApplication, LeaveBalance, LeaveType } from "@/lib/api/leave-types"
import { formatInstant } from "@/lib/attendance-format"
import { todayInBusinessZone } from "@/lib/dates"
import { formatDayCount, formatLeaveRange } from "@/lib/leave-format"
import { LEAVE_EARLIEST_YEAR, LEAVE_LATEST_YEAR } from "@/lib/schemas/leave"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { DayCount, LeaveStatusBadge } from "./leave-bits"
import { CancelLeaveDialog } from "./leave-dialogs"

const PAGE_SIZE = 20
const STATUS_FILTERS = ["all", "Pending", "Approved", "Rejected", "Cancelled"] as const

const currentYear = () => Number(todayInBusinessZone().slice(0, 4))

const paramsSchema = z.object({
  year: z.coerce.number().int().min(LEAVE_EARLIEST_YEAR).max(LEAVE_LATEST_YEAR).default(currentYear).catch(currentYear),
  status: z.enum(STATUS_FILTERS).default("all").catch("all"),
  page: z.coerce.number().int().min(1).default(1).catch(1),
})

/**
 * Screen 8, My Leave: a card per leave type with what is available this year, the history of applications
 * and the way to apply. Mobile-first (§4.6): one column on a phone, the cards side by side from `sm`.
 */
export function MyLeave() {
  const t = useTranslations("leave.mine")
  const errorText = useErrorText()
  const { employeeId } = useSession()
  const [params, setParams] = useUrlState(paramsSchema)
  const [cancelling, setCancelling] = useState<LeaveApplication | null>(null)

  const types = useLeaveTypes()
  const balances = useLeaveBalances({ year: params.year, employeeId: employeeId ?? undefined, pageSize: 50 }, !!employeeId)
  const applications = useLeaveApplications(
    {
      employeeId: employeeId ?? undefined,
      status: params.status === "all" ? undefined : params.status,
      fromDate: `${params.year}-01-01`,
      toDate: `${params.year}-12-31`,
      page: params.page,
      pageSize: PAGE_SIZE,
    },
    { enabled: !!employeeId },
  )

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          <Button asChild>
            <Link href="/leave/apply">
              <PlusIcon aria-hidden="true" />
              {t("apply")}
            </Link>
          </Button>
        }
      >
        <div className="flex items-center gap-0.5 text-on-band" role="group" aria-label={t("yearLabel")}>
          <Button
            variant="ghost"
            size="icon-sm"
            aria-label={t("previousYear")}
            disabled={params.year <= LEAVE_EARLIEST_YEAR}
            onClick={() => setParams({ year: params.year - 1, page: 1 })}
          >
            <ChevronLeftIcon aria-hidden="true" />
          </Button>
          <span className="min-w-6 text-center font-heading text-20 font-semibold tabular" aria-live="polite">
            {params.year}
          </span>
          <Button
            variant="ghost"
            size="icon-sm"
            aria-label={t("nextYear")}
            disabled={params.year >= LEAVE_LATEST_YEAR}
            onClick={() => setParams({ year: params.year + 1, page: 1 })}
          >
            <ChevronRightIcon aria-hidden="true" />
          </Button>
        </div>
      </PageHeader>

      <PageBody className="grid gap-2">
        {!employeeId ? (
          <section className="rounded-card bg-surface p-3 shadow-card">
            <p className="text-14 text-ink-muted">{t("noEmployee")}</p>
          </section>
        ) : (
          <>
            <BalanceCards
              year={params.year}
              types={types.data}
              balances={balances.data?.items}
              loading={types.isPending || balances.isPending}
              error={balances.isError ? errorText(balances.error) : null}
            />

            <section className="rounded-card bg-surface shadow-card" aria-labelledby="my-leave-history">
              <div className="flex flex-wrap items-center justify-between gap-1 border-b border-rule-soft px-2 py-1.5 sm:px-3">
                <CardTitle id="my-leave-history">{t("history", { year: params.year })}</CardTitle>
                <div role="tablist" aria-label={t("statusLabel")} className="flex flex-wrap gap-0.5">
                  {STATUS_FILTERS.map((status) => (
                    <button
                      key={status}
                      type="button"
                      role="tab"
                      aria-selected={params.status === status}
                      onClick={() => setParams({ status, page: 1 })}
                      className={cn(
                        "h-4 rounded-pill px-1 text-13 font-medium",
                        params.status === status ? "bg-brand text-on-band" : "text-ink-muted not-aria-selected:hover:bg-surface-muted",
                      )}
                    >
                      {t(`statuses.${status}`)}
                    </button>
                  ))}
                </div>
              </div>

              {applications.isError && !applications.data ? (
                <div className="p-2">
                  <FormAlert>
                    <p>{errorText(applications.error)}</p>
                  </FormAlert>
                </div>
              ) : applications.isPending ? (
                <div className="grid gap-1 p-2" aria-hidden="true">
                  {Array.from({ length: 3 }, (_, index) => (
                    <Skeleton key={index} className="h-9 rounded-md" />
                  ))}
                </div>
              ) : applications.data.items.length === 0 ? (
                <div className="flex flex-col items-start gap-1 px-2 py-3 sm:px-3">
                  <p className="text-14 text-ink-muted">{params.status === "all" ? t("emptyYear", { year: params.year }) : t("emptyStatus")}</p>
                  <Button variant="outline" asChild>
                    <Link href="/leave/apply">{t("apply")}</Link>
                  </Button>
                </div>
              ) : (
                <ul className={cn("divide-y divide-rule-soft", applications.isPlaceholderData && "opacity-60")}>
                  {applications.data.items.map((application) => (
                    <ApplicationRow key={application.publicId} application={application} onCancel={() => setCancelling(application)} />
                  ))}
                </ul>
              )}

              {applications.data && applications.data.totalPages > 1 && (
                <Pagination
                  page={applications.data.page}
                  pageSize={applications.data.pageSize}
                  totalCount={applications.data.totalCount}
                  totalPages={applications.data.totalPages}
                  pageSizes={[PAGE_SIZE]}
                  onPageChange={(page) => setParams({ page })}
                  onPageSizeChange={() => undefined}
                />
              )}
            </section>
          </>
        )}
      </PageBody>

      {cancelling && <CancelLeaveDialog application={cancelling} onClose={() => setCancelling(null)} />}
    </div>
  )
}

/**
 * A card per active leave type: available days in large figures, then how they add up. A paid type without
 * a balance for the year says so (HR opens balances); an unpaid type needs none.
 */
function BalanceCards({
  year,
  types,
  balances,
  loading,
  error,
}: {
  year: number
  types: LeaveType[] | undefined
  balances: LeaveBalance[] | undefined
  loading: boolean
  error: string | null
}) {
  const t = useTranslations("leave.mine")

  if (error) {
    return (
      <FormAlert>
        <p>{error}</p>
      </FormAlert>
    )
  }
  if (loading || !types || !balances) {
    return (
      <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4" aria-hidden="true">
        {Array.from({ length: 3 }, (_, index) => (
          <Skeleton key={index} className="h-18 rounded-card" />
        ))}
      </div>
    )
  }

  // Active types, plus any retired type the employee still holds a balance of this year.
  const shown = types.filter((type) => type.isActive || balances.some((b) => b.leaveType.publicId === type.publicId))
  if (shown.length === 0) {
    return (
      <section className="rounded-card bg-surface p-3 shadow-card">
        <p className="text-14 text-ink-muted">{t("noTypes")}</p>
      </section>
    )
  }

  return (
    <ul className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4" aria-label={t("balancesLabel", { year })}>
      {shown.map((type) => (
        <BalanceCard key={type.publicId} type={type} balance={balances.find((b) => b.leaveType.publicId === type.publicId)} year={year} />
      ))}
    </ul>
  )
}

function BalanceCard({ type, balance, year }: { type: LeaveType; balance: LeaveBalance | undefined; year: number }) {
  const t = useTranslations("leave.mine.card")
  const granted = balance ? balance.openingDays + balance.accruedDays + balance.carriedForwardDays + balance.adjustmentDays : 0
  const takenShare = granted > 0 && balance ? Math.min(100, (balance.takenDays / granted) * 100) : 0
  const pendingShare = granted > 0 && balance ? Math.min(100 - takenShare, (balance.pendingDays / granted) * 100) : 0

  return (
    <li className="flex flex-col gap-1 rounded-card bg-surface p-2 shadow-card">
      <div className="flex items-start justify-between gap-1">
        <h3 className="text-14 font-semibold text-ink">{type.name}</h3>
        <span className="font-mono text-12 text-ink-muted">{type.code}</span>
      </div>

      {/* Unpaid types keep a zero balance only for bookkeeping: "0 available" would read as "none left". */}
      {balance && type.isPaid ? (
        <>
          <p>
            <span className="font-heading text-36 leading-none font-semibold text-ink tabular">{formatDayCount(balance.availableDays)}</span>{" "}
            <span className="text-13 text-ink-muted">{t("available")}</span>
          </p>
          {/* Taken (solid) and reserved by pending applications (hatched) out of what was granted. */}
          <div
            className="flex h-1 overflow-hidden rounded-full bg-rule-soft"
            role="img"
            aria-label={t("meter", {
              taken: formatDayCount(balance.takenDays),
              pending: formatDayCount(balance.pendingDays),
              granted: formatDayCount(granted),
            })}
          >
            <span className="bg-brand" style={{ width: `${takenShare}%` }} />
            <span className="bg-[repeating-linear-gradient(135deg,var(--brand)_0_2px,transparent_2px_5px)] opacity-60" style={{ width: `${pendingShare}%` }} />
          </div>
          <dl className="grid grid-cols-3 gap-0.5 text-12">
            <div>
              <dt className="text-ink-muted">{t("granted")}</dt>
              <dd className="font-semibold tabular">{formatDayCount(granted)}</dd>
            </div>
            <div>
              <dt className="text-ink-muted">{t("taken")}</dt>
              <dd className="font-semibold tabular">{formatDayCount(balance.takenDays)}</dd>
            </div>
            <div>
              <dt className="text-ink-muted">{t("pending")}</dt>
              <dd className="font-semibold tabular">{formatDayCount(balance.pendingDays)}</dd>
            </div>
          </dl>
        </>
      ) : (
        <p className="flex-1 text-13 text-ink-muted">{type.isPaid ? t("noBalance", { year }) : t("unpaid")}</p>
      )}

      {type.isActive && (balance || !type.isPaid) && (
        <Button variant="outline" size="sm" asChild className="mt-auto self-start">
          <Link href={`/leave/apply?type=${type.publicId}`}>{t("apply")}</Link>
        </Button>
      )}
    </li>
  )
}

function ApplicationRow({ application, onCancel }: { application: LeaveApplication; onCancel: () => void }) {
  const t = useTranslations("leave.mine.row")
  const last = application.approvals.at(-1)
  const cancellable = application.status === "Pending" || application.status === "ManagerApproved" || application.status === "Approved"

  return (
    <li className="grid gap-1 px-2 py-1.5 sm:grid-cols-[minmax(0,1fr)_auto] sm:items-center sm:px-3">
      <div className="min-w-0">
        <div className="flex flex-wrap items-center gap-1">
          <p className="text-14 font-semibold text-ink">{formatLeaveRange(application.fromDate, application.toDate)}</p>
          <LeaveStatusBadge application={application} />
        </div>
        <p className="text-13 text-ink-muted">
          {application.leaveType.name} · <DayCount days={application.totalDays} />
          {application.isHalfDayStart && ` · ${t("halfStart")}`}
          {application.isHalfDayEnd && ` · ${t("halfEnd")}`}
          {" · "}
          {t("applied", { time: formatInstant(application.appliedAtUtc) })}
        </p>
        <p className="mt-0.25 line-clamp-2 text-14">{application.reason}</p>
        {last && (
          <p className="text-13 text-ink-muted">
            {t(last.status === "Approved" ? "approvedBy" : "rejectedBy", { name: last.approver.fullName, time: formatInstant(last.actionedAtUtc) })}
            {last.comment && ` · “${last.comment}”`}
          </p>
        )}
        {application.status === "Cancelled" && application.cancelReason && (
          <p className="text-13 text-ink-muted">{t("cancelReason", { reason: application.cancelReason })}</p>
        )}
      </div>
      <div className="flex flex-wrap items-center gap-0.5 sm:justify-end">
        {application.hasAttachment && (
          <Button variant="ghost" size="sm" asChild>
            <a href={`/api/backend/leave-applications/${application.publicId}/attachment`} target="_blank" rel="noopener">
              <PaperclipIcon aria-hidden="true" />
              {t("attachment")}
            </a>
          </Button>
        )}
        {cancellable && (
          <Button variant="outline" size="sm" onClick={onCancel}>
            {application.status === "Approved" ? t("cancel") : t("withdraw")}
          </Button>
        )}
      </div>
    </li>
  )
}
