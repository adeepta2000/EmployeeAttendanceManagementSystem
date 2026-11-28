"use client"

import { format, parseISO } from "date-fns"
import { CheckIcon, XIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useState } from "react"
import { z } from "zod"

import { Pagination } from "@/components/data-table/pagination"
import { FormAlert } from "@/components/forms/form-alert"
import { PageHeader, PagePanel, panelToolbarClass } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Skeleton } from "@/components/ui/skeleton"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { useRegularizations } from "@/lib/api/attendance-queries"
import { RegularizationStatuses, type Regularization, type RegularizationStatus } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { formatClockOn, formatInstant } from "@/lib/attendance-format"
import { todayInBusinessZone } from "@/lib/dates"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { DayDrawer } from "./day-drawer"
import { DecisionDialog } from "./regularization-dialogs"
import { RegularizationStatusBadge } from "./regularization-status"

const PAGE_SIZES = [25, 50, 100] as const

const paramsSchema = z.object({
  status: z.enum([...RegularizationStatuses, "all"]).default("Pending").catch("Pending"),
  from: z.iso.date().optional().catch(undefined),
  to: z.iso.date().optional().catch(undefined),
  page: z.coerce.number().int().min(1).default(1).catch(1),
  pageSize: z.coerce
    .number()
    .refine((size) => (PAGE_SIZES as readonly number[]).includes(size))
    .default(25)
    .catch(25),
})

/**
 * Screen 22, the Regularization Queue: requests in the caller's scope (HR: everyone; a manager: their team),
 * pending first by default. Each row shows enough to decide (requested times and reason); "Day" opens the
 * raw punches and shift beside the list. Approve takes an optional comment, reject a required reason (§4.5).
 * Nobody decides their own request (BR-09): those rows say so instead of offering the buttons.
 */
export function RegularizationQueue() {
  const t = useTranslations("attendance.queue")
  const errorText = useErrorText()
  const { employeeId: ownId } = useSession()
  const [params, setParams] = useUrlState(paramsSchema)
  const [decision, setDecision] = useState<{ request: Regularization; decision: "approve" | "reject" } | null>(null)
  const [drawer, setDrawer] = useState<Regularization | null>(null)

  const list = useRegularizations({
    status: params.status === "all" ? undefined : params.status,
    fromDate: params.from,
    toDate: params.to,
    page: params.page,
    pageSize: params.pageSize,
  })

  const setFilter = (patch: Partial<z.output<typeof paramsSchema>>) => setParams({ ...patch, page: 1 })

  return (
    <div className="flex h-full flex-col">
      <PageHeader
        title={t("title")}
        description={list.data ? t("count", { count: list.data.totalCount, status: params.status }) : " "}
      >
        <div role="tablist" aria-label={t("statusLabel")} className="flex flex-wrap gap-0.5">
          {(["Pending", "Approved", "Rejected", "Cancelled", "all"] as const).map((status) => (
            <button
              key={status}
              type="button"
              role="tab"
              aria-selected={params.status === status}
              onClick={() => setFilter({ status })}
              className={cn(
                "h-4 rounded-pill px-1.5 text-13 font-medium",
                params.status === status ? "bg-surface text-ink" : "text-on-band-soft not-aria-selected:hover:bg-band-hover",
              )}
            >
              {t(`statuses.${status}`)}
            </button>
          ))}
        </div>
      </PageHeader>

      <PagePanel>
        <div role="search" aria-label={t("filtersLabel")} className={panelToolbarClass}>
          <label className="flex items-center gap-0.5 text-13 text-ink-muted">
            {t("from")}
            <Input type="date" value={params.from ?? ""} max={params.to} onChange={(e) => setFilter({ from: e.target.value || undefined })} className="w-[150px]" />
          </label>
          <label className="flex items-center gap-0.5 text-13 text-ink-muted">
            {t("to")}
            <Input type="date" value={params.to ?? ""} min={params.from} onChange={(e) => setFilter({ to: e.target.value || undefined })} className="w-[150px]" />
          </label>
          {(params.from || params.to) && (
            <Button variant="ghost" onClick={() => setFilter({ from: undefined, to: undefined })}>
              <XIcon aria-hidden="true" />
              {t("clearDates")}
            </Button>
          )}
        </div>

        <div className="min-h-0 flex-1 overflow-y-auto">
          {list.isError && !list.data ? (
            <div className="p-3">
              <FormAlert>
                <p>{errorText(list.error)}</p>
              </FormAlert>
            </div>
          ) : list.isPending ? (
            <div className="grid gap-1 p-2" aria-hidden="true">
              {Array.from({ length: 5 }, (_, index) => (
                <Skeleton key={index} className="h-9 rounded-md" />
              ))}
            </div>
          ) : list.data.items.length === 0 ? (
            <div className="flex flex-col items-center gap-1 px-2 py-6 text-center">
              <p className="text-14 text-ink-muted">{params.status === "Pending" ? t("emptyPending") : t("empty")}</p>
              {params.status === "Pending" && (
                <Button variant="outline" onClick={() => setFilter({ status: "all" })}>
                  {t("seeDecided")}
                </Button>
              )}
            </div>
          ) : (
            <ul className={cn("divide-y divide-rule-soft", list.isPlaceholderData && "opacity-60")}>
              {list.data.items.map((request) => (
                <QueueRow
                  key={request.publicId}
                  request={request}
                  own={request.employee.publicId === ownId}
                  onDecide={(d) => setDecision({ request, decision: d })}
                  onDay={() => setDrawer(request)}
                />
              ))}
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

      {decision && <DecisionDialog request={decision.request} decision={decision.decision} onClose={() => setDecision(null)} />}
      <DayDrawer
        employeeId={drawer?.employee.publicId}
        date={drawer?.attendanceDate}
        onClose={() => setDrawer(null)}
        ownRecord={false}
        today={todayInBusinessZone()}
      />
    </div>
  )
}

function QueueRow({
  request,
  own,
  onDecide,
  onDay,
}: {
  request: Regularization
  own: boolean
  onDecide: (decision: "approve" | "reject") => void
  onDay: () => void
}) {
  const t = useTranslations("attendance.queue")
  const pending = request.status === "Pending"

  return (
    <li className="grid gap-1 px-2 py-1.5 md:grid-cols-[minmax(200px,1.2fr)_140px_minmax(160px,2fr)_auto] md:items-center">
      <div className="min-w-0">
        <p className="truncate text-14 font-medium text-ink">
          <Link href={`/employees/${request.employee.publicId}`} className="hover:text-brand hover:underline">
            {request.employee.fullName}
          </Link>{" "}
          <span className="font-mono text-12 text-ink-muted">{request.employee.employeeCode}</span>
        </p>
        <p className="text-13 text-ink-muted">
          {format(parseISO(request.attendanceDate), "EEE d MMM yyyy")} ·{" "}
          <button type="button" onClick={onDay} className="font-medium text-brand hover:underline">
            {t("viewDay")}
          </button>
        </p>
      </div>
      <div className="font-mono text-14 tabular">
        <span className="text-12 text-ink-muted">{t("in")} </span>
        {formatClockOn(request.requestedInLocal, request.attendanceDate) || "—"}
        <span className="ml-1 text-12 text-ink-muted">{t("out")} </span>
        {formatClockOn(request.requestedOutLocal, request.attendanceDate) || "—"}
      </div>
      <div className="min-w-0 text-14">
        <p className="line-clamp-2">{request.reason}</p>
        <p className="text-12 text-ink-muted">
          {t("raised", { time: formatInstant(request.createdAt) })}
          {request.approver && request.approvedAtUtc && ` · ${request.approver.fullName}, ${formatInstant(request.approvedAtUtc)}`}
          {request.approverComment && ` · “${request.approverComment}”`}
        </p>
      </div>
      <div className="flex items-center gap-0.5 md:justify-end">
        {!pending ? (
          <RegularizationStatusBadge status={request.status as RegularizationStatus} />
        ) : own ? (
          <Tooltip>
            <TooltipTrigger asChild>
              <span tabIndex={0} className="rounded-pill border border-rule px-0.75 py-0.25 text-12 text-ink-muted">
                {t("ownRequest")}
              </span>
            </TooltipTrigger>
            <TooltipContent>{t("ownRequestHint")}</TooltipContent>
          </Tooltip>
        ) : (
          <>
            <Button size="sm" onClick={() => onDecide("approve")}>
              <CheckIcon aria-hidden="true" />
              {t("approve")}
            </Button>
            <Button size="sm" variant="outline" onClick={() => onDecide("reject")}>
              <XIcon aria-hidden="true" />
              {t("reject")}
            </Button>
          </>
        )}
      </div>
    </li>
  )
}
