"use client"

import { format, parseISO } from "date-fns"
import { PencilIcon, PlusIcon, Undo2Icon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useState } from "react"
import { z } from "zod"

import { FormAlert } from "@/components/forms/form-alert"
import { PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Skeleton } from "@/components/ui/skeleton"
import { useRegularizationMutations, useRegularizations } from "@/lib/api/attendance-queries"
import type { Regularization } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { formatClockOn, formatInstant } from "@/lib/attendance-format"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { RegularizationFormDialog } from "./regularization-dialogs"
import { RegularizationStatusBadge } from "./regularization-status"

const paramsSchema = z.object({
  view: z.enum(["all", "pending", "decided"]).default("all").catch("all"),
  /** Opens the form for a date, e.g. from the day drawer's "Request a correction". */
  new: z.iso.date().optional().catch(undefined),
})

const PAGE_SIZE = 50

/**
 * Screen 11, My Regularization Requests (FR-3.5): your requests to correct a missed or wrong punch, newest date
 * first, and the form to raise one. A pending request can be changed or withdrawn; a decided one shows who
 * decided and why. Mobile-first: one column of cards.
 */
export function MyRegularizations() {
  const t = useTranslations("attendance.requests")
  const errorText = useErrorText()
  const { employeeId } = useSession()
  const [params, setParams] = useUrlState(paramsSchema)
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<Regularization | null>(null)
  const [cancelling, setCancelling] = useState<Regularization | null>(null)

  const list = useRegularizations({ employeeId: employeeId ?? undefined, pageSize: PAGE_SIZE }, !!employeeId)
  const items = (list.data?.items ?? []).filter((request) =>
    params.view === "pending" ? request.status === "Pending" : params.view === "decided" ? request.status !== "Pending" : true,
  )
  const pendingCount = (list.data?.items ?? []).filter((request) => request.status === "Pending").length

  if (!employeeId) {
    return (
      <div className="flex min-h-full flex-col">
        <PageHeader title={t("title")} />
        <PageBody>
          <p className="rounded-card bg-surface p-3 text-14 text-ink-muted shadow-card">{t("noEmployee")}</p>
        </PageBody>
      </div>
    )
  }

  const formOpen = creating || !!params.new

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          <Button onClick={() => setCreating(true)}>
            <PlusIcon aria-hidden="true" />
            {t("new")}
          </Button>
        }
      >
        <div role="tablist" aria-label={t("viewLabel")} className="flex gap-0.5">
          {(["all", "pending", "decided"] as const).map((view) => (
            <button
              key={view}
              type="button"
              role="tab"
              aria-selected={params.view === view}
              onClick={() => setParams({ view })}
              className={cn(
                "h-4 rounded-pill px-1.5 text-13 font-medium",
                params.view === view ? "bg-surface text-ink" : "text-on-band-soft not-aria-selected:hover:bg-band-hover",
              )}
            >
              {t(`views.${view}`, { count: pendingCount })}
            </button>
          ))}
        </div>
      </PageHeader>

      <PageBody>
        <div className="mx-auto w-full max-w-[880px]">
        {list.isError ? (
          <FormAlert>
            <p>{errorText(list.error)}</p>
          </FormAlert>
        ) : list.isPending ? (
          <div className="grid gap-1" aria-hidden="true">
            {Array.from({ length: 3 }, (_, index) => (
              <Skeleton key={index} className="h-12 rounded-card" />
            ))}
          </div>
        ) : items.length === 0 ? (
          <div className="rounded-card bg-surface p-3 text-center shadow-card">
            <p className="text-14 text-ink-muted">{params.view === "pending" ? t("emptyPending") : t("empty")}</p>
            <Button variant="outline" className="mt-1.5" onClick={() => setCreating(true)}>
              {t("new")}
            </Button>
          </div>
        ) : (
          <ul className="grid gap-1">
            {items.map((request) => (
              <RequestCard
                key={request.publicId}
                request={request}
                onEdit={() => setEditing(request)}
                onCancel={() => setCancelling(request)}
              />
            ))}
          </ul>
        )}
        </div>
      </PageBody>

      {formOpen && (
        <RegularizationFormDialog
          employeeId={employeeId}
          date={params.new}
          onClose={() => {
            setCreating(false)
            if (params.new) setParams({ new: undefined }, { replace: true })
          }}
        />
      )}
      {editing && <RegularizationFormDialog employeeId={employeeId} existing={editing} onClose={() => setEditing(null)} />}
      {cancelling && <CancelDialog request={cancelling} onClose={() => setCancelling(null)} />}
    </div>
  )
}

function RequestCard({ request, onEdit, onCancel }: { request: Regularization; onEdit: () => void; onCancel: () => void }) {
  const t = useTranslations("attendance.requests")
  const pending = request.status === "Pending"
  return (
    <li className="rounded-card bg-surface p-2 shadow-card">
      <div className="flex flex-wrap items-center justify-between gap-1">
        <h2 className="font-heading text-16 font-semibold">{format(parseISO(request.attendanceDate), "EEEE, d MMMM yyyy")}</h2>
        <RegularizationStatusBadge status={request.status} />
      </div>
      <dl className="mt-1 flex flex-wrap gap-x-3 gap-y-0.5 text-14">
        <div className="flex gap-0.5">
          <dt className="text-ink-muted">{t("in")}</dt>
          <dd className="font-mono font-semibold tabular">{formatClockOn(request.requestedInLocal, request.attendanceDate) || "—"}</dd>
        </div>
        <div className="flex gap-0.5">
          <dt className="text-ink-muted">{t("out")}</dt>
          <dd className="font-mono font-semibold tabular">{formatClockOn(request.requestedOutLocal, request.attendanceDate) || "—"}</dd>
        </div>
      </dl>
      <p className="mt-0.5 text-14 text-ink">{request.reason}</p>
      <p className="mt-0.5 text-12 text-ink-muted">
        {t("raised", { time: formatInstant(request.createdAt) })}
        {request.approver && request.approvedAtUtc && (
          <> · {t(request.status === "Approved" ? "approvedBy" : "rejectedBy", { name: request.approver.fullName, time: formatInstant(request.approvedAtUtc) })}</>
        )}
        {request.status === "Approved" && (request.appliedToAttendance ? ` · ${t("applied")}` : ` · ${t("notApplied")}`)}
      </p>
      {request.approverComment && <p className="mt-0.5 rounded-md bg-surface-muted px-1 py-0.5 text-13">“{request.approverComment}”</p>}
      {pending && (
        <div className="mt-1 flex gap-0.5">
          <Button variant="outline" size="sm" onClick={onEdit}>
            <PencilIcon aria-hidden="true" />
            {t("edit")}
          </Button>
          <Button variant="ghost" size="sm" onClick={onCancel}>
            <Undo2Icon aria-hidden="true" />
            {t("withdraw")}
          </Button>
        </div>
      )}
    </li>
  )
}

function CancelDialog({ request, onClose }: { request: Regularization; onClose: () => void }) {
  const t = useTranslations("attendance.requests.withdrawDialog")
  const errorText = useErrorText()
  const { cancel } = useRegularizationMutations()
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t("title")}</DialogTitle>
          <DialogDescription>{t("body", { date: format(parseISO(request.attendanceDate), "d MMMM yyyy") })}</DialogDescription>
        </DialogHeader>
        {cancel.isError && (
          <FormAlert>
            <p>{errorText(cancel.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("keep")}
          </Button>
          <Button
            variant="destructive"
            disabled={cancel.isPending}
            onClick={() => cancel.mutate(request.publicId, { onSuccess: onClose })}
          >
            {t("confirm")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
