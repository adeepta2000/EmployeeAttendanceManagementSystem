"use client"

import { addMonths, endOfMonth, format, parseISO } from "date-fns"
import { CheckIcon, ChevronLeftIcon, ChevronRightIcon, ShieldAlertIcon, XIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { Fragment, useCallback, useState } from "react"
import { toast } from "sonner"
import { z } from "zod"

import { FilterSelect, SearchBox } from "@/components/data-table/filters"
import { Pagination } from "@/components/data-table/pagination"
import { FormAlert } from "@/components/forms/form-alert"
import { PageHeader, PagePanel, panelToolbarClass } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { useErrorText } from "@/lib/api/errors"
import { useOvertimeRecordMutations, useOvertimeRecords } from "@/lib/api/overtime-queries"
import type { OvertimeRecord } from "@/lib/api/overtime-types"
import { useDepartments } from "@/lib/api/queries"
import { todayInBusinessZone } from "@/lib/dates"
import { overtimeStanding } from "@/lib/overtime-format"
import { Permissions } from "@/lib/permissions"
import type { OvertimeRecordListQuery } from "@/lib/schemas/overtime"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { CapFlags, DayTypePill, OvertimeStandingBadge, OvertimeSum, useCountedNote } from "./overtime-bits"
import { OverrideCapDialog, RejectOvertimeDialog } from "./overtime-dialogs"

const PAGE_SIZES = [25, 50, 100] as const
const VIEWS = ["attention", "capHeld", "pending", "ready", "rejected", "all"] as const
type View = (typeof VIEWS)[number]

const thisMonth = () => todayInBusinessZone().slice(0, 7)

const paramsSchema = z.object({
  month: z
    .string()
    .regex(/^20\d\d-(0[1-9]|1[0-2])$/)
    .default(thisMonth)
    .catch(thisMonth),
  view: z.enum(VIEWS).default("attention").catch("attention"),
  department: z.guid().optional().catch(undefined),
  q: z.string().trim().max(100).optional().catch(undefined),
  page: z.coerce.number().int().min(1).default(1).catch(1),
  pageSize: z.coerce
    .number()
    .refine((size) => (PAGE_SIZES as readonly number[]).includes(size))
    .default(50)
    .catch(50),
})

/** Each view as a filter on the list: "attention" is everything, sorted by what needs a decision. */
const VIEW_QUERIES: Record<View, Partial<OvertimeRecordListQuery>> = {
  attention: { order: "Attention" },
  capHeld: { awaitingOverride: true, order: "Attention" },
  pending: { status: "Pending", awaitingOverride: false, order: "Attention" },
  ready: { payrollReady: true },
  rejected: { status: "Rejected" },
  all: {},
}

/** The group a record sorts into under the attention order; the list shows a heading where it changes. */
type Group = "capHeld" | "pending" | "decided"
function groupOf(record: OvertimeRecord): Group {
  const standing = overtimeStanding(record)
  return standing === "capHeld" ? "capHeld" : standing === "pending" ? "pending" : "decided"
}

/**
 * Screen 23, OT Review: HR's month of overtime, led by exceptions. The default view sorts by what needs a
 * decision, not by date: cap breaches held back from payroll first (BR-07), then OT still waiting for its
 * manager, then everything decided. A count per kind sits on top and filters the list. A breach is released
 * for payroll with a typed reason (§4.5); pending OT can be approved or rejected here too, except your own (BR-09).
 * Desktop-first, like the other registers (§4.6): a card per record on a phone.
 */
export function OtReview() {
  const t = useTranslations("overtime.review")
  const errorText = useErrorText()
  const { can, employeeId: ownId } = useSession()
  const [params, setParams] = useUrlState(paramsSchema)
  const departments = useDepartments()
  const [rejecting, setRejecting] = useState<OvertimeRecord | null>(null)
  const [overriding, setOverriding] = useState<OvertimeRecord | null>(null)
  const { approve } = useOvertimeRecordMutations()

  const first = parseISO(`${params.month}-01`)
  const base: OvertimeRecordListQuery = {
    fromDate: format(first, "yyyy-MM-dd"),
    toDate: format(endOfMonth(first), "yyyy-MM-dd"),
    departmentId: params.department,
    search: params.q || undefined,
  }

  const list = useOvertimeRecords({ ...base, ...VIEW_QUERIES[params.view], page: params.page, pageSize: params.pageSize })
  // The counts on top: one cheap page each (pageSize 1), with the month and filters applied.
  const counts = {
    capHeld: useOvertimeRecords({ ...base, ...VIEW_QUERIES.capHeld, pageSize: 1 }).data?.totalCount,
    pending: useOvertimeRecords({ ...base, ...VIEW_QUERIES.pending, pageSize: 1 }).data?.totalCount,
    ready: useOvertimeRecords({ ...base, ...VIEW_QUERIES.ready, pageSize: 1 }).data?.totalCount,
    rejected: useOvertimeRecords({ ...base, ...VIEW_QUERIES.rejected, pageSize: 1 }).data?.totalCount,
    all: useOvertimeRecords({ ...base, pageSize: 1 }).data?.totalCount,
  }

  const setFilter = (patch: Partial<z.output<typeof paramsSchema>>) => setParams({ ...patch, page: 1 })
  const setSearch = useCallback((q: string) => setParams({ q: q || undefined, page: 1 }), [setParams])
  const step = (months: number) => setFilter({ month: format(addMonths(first, months), "yyyy-MM") })

  const quickApprove = async (record: OvertimeRecord) => {
    try {
      await approve.mutateAsync({ id: record.publicId, comment: null })
      toast.success(t("approved", { name: record.employee.fullName, date: format(parseISO(record.attendanceDate), "d MMM") }))
    } catch (error) {
      toast.error(errorText(error))
    }
  }

  const grouped = params.view === "attention"
  const items = list.data?.items ?? []

  return (
    <div className="flex h-full flex-col">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          <div className="flex items-center gap-0.5 text-on-band" role="group" aria-label={t("monthLabel")}>
            <Button variant="ghost" size="icon-sm" aria-label={t("previousMonth")} onClick={() => step(-1)}>
              <ChevronLeftIcon aria-hidden="true" />
            </Button>
            <span className="min-w-15 text-center font-heading text-20 font-semibold" aria-live="polite">
              {format(first, "MMMM yyyy")}
            </span>
            <Button variant="ghost" size="icon-sm" aria-label={t("nextMonth")} onClick={() => step(1)} disabled={params.month >= thisMonth()}>
              <ChevronRightIcon aria-hidden="true" />
            </Button>
          </div>
        }
      >
        <div role="tablist" aria-label={t("viewLabel")} className="flex flex-wrap gap-0.5">
          {VIEWS.map((view) => {
            const count = view === "attention" ? undefined : counts[view]
            return (
              <button
                key={view}
                type="button"
                role="tab"
                aria-selected={params.view === view}
                onClick={() => setFilter({ view })}
                className={cn(
                  "inline-flex h-4 items-center gap-0.75 rounded-pill px-1.5 text-13 font-medium",
                  params.view === view ? "bg-surface text-ink" : "text-on-band-soft not-aria-selected:hover:bg-band-hover",
                )}
              >
                {view === "capHeld" && <ShieldAlertIcon aria-hidden="true" className="size-1.75" />}
                {t(`views.${view}`)}
                {count !== undefined && (
                  <span
                    className={cn(
                      "min-w-2.5 rounded-pill px-0.5 text-center text-12 font-semibold tabular",
                      view === "capHeld" && count > 0
                        ? "bg-danger text-surface"
                        : params.view === view
                          ? "bg-brand text-on-band"
                          : "bg-band-hover text-on-band",
                    )}
                  >
                    {count}
                  </span>
                )}
              </button>
            )
          })}
        </div>
      </PageHeader>

      <PagePanel>
        <div role="search" aria-label={t("filtersLabel")} className={panelToolbarClass}>
          <SearchBox value={params.q ?? ""} onChange={setSearch} label={t("search")} placeholder={t("search")} />
          <FilterSelect
            label={t("department")}
            allLabel={t("allDepartments")}
            value={params.department}
            onChange={(department) => setFilter({ department })}
            options={(departments.data ?? []).map((department) => ({ value: department.publicId, label: department.name }))}
          />
          {params.view === "attention" && <p className="ml-auto text-13 text-ink-muted">{t("orderNote")}</p>}
        </div>

        <div className="relative min-h-0 flex-1 overflow-y-auto">
          {list.isError && !list.data ? (
            <div className="p-3">
              <FormAlert>
                <p>{errorText(list.error)}</p>
              </FormAlert>
            </div>
          ) : list.isPending ? (
            <ul aria-hidden="true">
              {Array.from({ length: 6 }, (_, index) => (
                <li key={index} className="grid h-6 grid-cols-[minmax(160px,1fr)_minmax(180px,1.2fr)_minmax(140px,1fr)_320px] items-center gap-1.5 border-b border-rule-soft px-2">
                  <Skeleton className="h-2 w-20" />
                  <Skeleton className="h-2 w-24" />
                  <Skeleton className="h-2 w-12" />
                  <Skeleton className="h-3 w-16 justify-self-end" />
                </li>
              ))}
            </ul>
          ) : items.length === 0 ? (
            <div className="flex flex-col items-center gap-1 px-2 py-6 text-center">
              <p className="text-16 font-semibold text-ink">{params.view === "attention" || params.view === "capHeld" || params.view === "pending" ? t("emptyAttention") : t("empty")}</p>
              <p className="text-14 text-ink-muted">{t("emptyBody", { month: format(first, "MMMM") })}</p>
              {params.view !== "all" && (
                <Button variant="outline" onClick={() => setFilter({ view: "all" })}>
                  {t("seeAll")}
                </Button>
              )}
            </div>
          ) : (
            <ul className={cn(list.isPlaceholderData && "opacity-60")}>
              {items.map((record, index) => {
                const group = groupOf(record)
                const heading = grouped && (index === 0 || groupOf(items[index - 1]!) !== group)
                return (
                  <Fragment key={record.publicId}>
                    {heading && <GroupHeading group={group} />}
                    <ReviewRow
                      record={record}
                      own={record.employee.publicId === ownId}
                      canApprove={can(Permissions.Overtime.Approve)}
                      canOverride={can(Permissions.Overtime.Override)}
                      busy={approve.isPending && approve.variables?.id === record.publicId}
                      onApprove={() => void quickApprove(record)}
                      onReject={() => setRejecting(record)}
                      onOverride={() => setOverriding(record)}
                    />
                  </Fragment>
                )
              })}
            </ul>
          )}
        </div>

        {list.data && (
          <Pagination
            page={list.data.page}
            pageSize={list.data.pageSize}
            totalCount={list.data.totalCount}
            totalPages={list.data.totalPages}
            pageSizes={PAGE_SIZES}
            onPageChange={(page) => setParams({ page })}
            onPageSizeChange={(pageSize) => setParams({ pageSize, page: 1 })}
          />
        )}
      </PagePanel>

      {rejecting && <RejectOvertimeDialog record={rejecting} onClose={() => setRejecting(null)} />}
      {overriding && <OverrideCapDialog record={overriding} onClose={() => setOverriding(null)} />}
    </div>
  )
}

function GroupHeading({ group }: { group: Group }) {
  const t = useTranslations("overtime.review.groups")
  return (
    <li
      className={cn(
        // Opaque, because it sticks over the rows as they scroll; the breach group is marked by its red edge and title.
        "sticky top-0 z-10 flex flex-wrap items-baseline gap-x-1 border-b border-l-4 border-rule-soft bg-surface-muted px-2 py-0.75 text-13",
        group === "capHeld" ? "border-l-danger" : "border-l-transparent",
      )}
    >
      <span className={cn("font-semibold", group === "capHeld" ? "text-danger" : "text-ink")}>{t(`${group}.title`)}</span>
      <span className="text-ink-muted">{t(`${group}.hint`)}</span>
    </li>
  )
}

/** A record: who and when, the sum, why it is flagged, and the action that moves it on. */
function ReviewRow({
  record,
  own,
  canApprove,
  canOverride,
  busy,
  onApprove,
  onReject,
  onOverride,
}: {
  record: OvertimeRecord
  own: boolean
  canApprove: boolean
  canOverride: boolean
  busy: boolean
  onApprove: () => void
  onReject: () => void
  onOverride: () => void
}) {
  const t = useTranslations("overtime.review")
  const countedNote = useCountedNote()
  const standing = overtimeStanding(record)
  const note = countedNote(record)
  const canRelease = standing === "capHeld" && canOverride
  const canDecide = record.status === "Pending" && canApprove
  // Where there is something to do, the buttons say what; the badge is for rows that are settled (or not yours to move).
  const acts = !own && (canRelease || canDecide)

  return (
    <li className="grid gap-1 border-b border-rule-soft px-2 py-1.25 lg:grid-cols-[minmax(160px,1fr)_minmax(180px,1.2fr)_minmax(140px,1fr)_320px] lg:items-center lg:gap-1.5">
      <div className="min-w-0">
        <p className="truncate text-14 font-medium text-ink">
          <Link href={`/employees/${record.employee.publicId}`} className="hover:text-brand hover:underline">
            {record.employee.fullName}
          </Link>{" "}
          <span className="font-mono text-12 text-ink-muted">{record.employee.employeeCode}</span>
        </p>
        <p className="flex flex-wrap items-center gap-0.5 text-13 text-ink-muted">
          {format(parseISO(record.attendanceDate), "EEE d MMM")}
          <DayTypePill dayType={record.dayType} />
        </p>
      </div>
      <div className="grid gap-0.25 text-14">
        <OvertimeSum record={record} />
        {note && <p className="text-12 text-ink-muted">{note}</p>}
        <p className="text-12 text-ink-muted">{record.overtimeRule.name}</p>
      </div>
      <div className="grid gap-0.25 text-13">
        <CapFlags record={record} />
        {record.overrideReason && (
          <p className="line-clamp-2 text-ink-muted">{t("released", { name: record.capOverriddenBy?.fullName ?? "", reason: record.overrideReason })}</p>
        )}
        {record.approver && record.status !== "Pending" && (
          <p className="line-clamp-2 text-ink-muted">
            {t(record.status === "Approved" ? "approvedBy" : "rejectedBy", { name: record.approver.fullName })}
            {record.approverComment && ` · “${record.approverComment}”`}
          </p>
        )}
      </div>
      <div className="flex flex-wrap items-center gap-0.5 lg:justify-end">
        {!acts && <OvertimeStandingBadge record={record} />}
        {own && (standing === "capHeld" || standing === "pending") ? (
          <Tooltip>
            <TooltipTrigger asChild>
              <span tabIndex={0} className="rounded-pill border border-rule px-0.75 py-0.25 text-12 text-ink-muted">
                {t("own")}
              </span>
            </TooltipTrigger>
            <TooltipContent>{t("ownHint")}</TooltipContent>
          </Tooltip>
        ) : (
          <>
            {canRelease && (
              <Button size="sm" onClick={onOverride}>
                <ShieldAlertIcon aria-hidden="true" />
                {t("release")}
              </Button>
            )}
            {canDecide && (
              <>
                <Button size="sm" variant={standing === "capHeld" ? "outline" : "default"} onClick={onApprove} disabled={busy}>
                  <CheckIcon aria-hidden="true" />
                  {t("approve")}
                </Button>
                <Button size="sm" variant="outline" onClick={onReject}>
                  <XIcon aria-hidden="true" />
                  {t("reject")}
                </Button>
              </>
            )}
          </>
        )}
      </div>
    </li>
  )
}
