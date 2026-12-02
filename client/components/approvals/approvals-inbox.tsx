"use client"

import { format, parseISO } from "date-fns"
import { CheckIcon, InboxIcon, XIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react"
import { z } from "zod"

import { DecisionDialog } from "@/components/attendance/regularization-dialogs"
import { FormAlert } from "@/components/forms/form-alert"
import { Avatar, DayCount } from "@/components/leave/leave-bits"
import { RejectLeaveDialog } from "@/components/leave/leave-dialogs"
import { CapFlags, OvertimeSum } from "@/components/overtime/overtime-bits"
import { RejectOvertimeDialog } from "@/components/overtime/overtime-dialogs"
import { PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Kbd } from "@/components/ui/kbd"
import { Sheet, SheetBody, SheetContent, SheetFooter, SheetTitle } from "@/components/ui/sheet"
import { Skeleton } from "@/components/ui/skeleton"
import { Textarea } from "@/components/ui/textarea"
import { attendanceKeys, useRegularizations } from "@/lib/api/attendance-queries"
import type { Regularization } from "@/lib/api/attendance-types"
import { backend } from "@/lib/api/client"
import { useErrorText } from "@/lib/api/errors"
import { approveLeave, leaveKeys, useLeaveApplications } from "@/lib/api/leave-queries"
import type { LeaveApplication } from "@/lib/api/leave-types"
import { approveOvertime, overtimeKeys, useOvertimeRecords } from "@/lib/api/overtime-queries"
import type { OvertimeRecord } from "@/lib/api/overtime-types"
import { formatClockOn } from "@/lib/attendance-format"
import { formatDayCount, formatLeaveRange } from "@/lib/leave-format"
import { Permissions } from "@/lib/permissions"
import { LEAVE_COMMENT_MAX, LEAVE_MAX_PAGE_SIZE } from "@/lib/schemas/leave"
import { OVERTIME_MAX_PAGE_SIZE } from "@/lib/schemas/overtime"
import { useMediaQuery } from "@/lib/use-media-query"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"
import { useQueryClient } from "@tanstack/react-query"

import { LeaveApprovalDetail } from "./leave-approval-detail"
import { OvertimeApprovalDetail } from "./overtime-approval-detail"
import { RegularizationApprovalDetail } from "./regularization-approval-detail"
import { useDeferredDecisions, type DeferredDecision } from "./use-deferred-decisions"

const TABS = ["leave", "overtime", "regularization"] as const
type Tab = (typeof TABS)[number]

/** The live counts refresh this often, and whenever the window regains focus. */
const REFRESH_MS = 60_000

const paramsSchema = z.object({
  tab: z.enum(TABS).optional().catch(undefined),
  selected: z.guid().optional().catch(undefined),
})

/** One row of the inbox, whichever kind of request it is. */
type Item =
  | { kind: "leave"; id: string; name: string; leave: LeaveApplication }
  | { kind: "overtime"; id: string; name: string; overtime: OvertimeRecord }
  | { kind: "regularization"; id: string; name: string; regularization: Regularization }

/**
 * Screen 14, the Approvals Inbox (§4.4), with screen 15's detail beside it: the most-used manager screen,
 * built for speed. Tabs with live counts; a 280px list where each row is enough to decide; the full context
 * on the right; bulk approve with one confirm; J/K/A/R/X/Enter on the keyboard, shown in a footer bar; and
 * optimistic approval: the row leaves at once, with a 5-second undo. Rejecting always takes a typed reason
 * (§4.5). On a phone it is one column, and the detail opens as a full-screen sheet (§4.6).
 */
export function ApprovalsInbox() {
  const t = useTranslations("approvals")
  const errorText = useErrorText()
  const queryClient = useQueryClient()
  const { can, employeeId: ownId } = useSession()
  const desktop = useMediaQuery("(min-width: 768px)", true)
  const [params, setParams] = useUrlState(paramsSchema)

  const tabs = TABS.filter((tab) =>
    tab === "leave"
      ? can(Permissions.Leave.Approve)
      : tab === "overtime"
        ? can(Permissions.Overtime.Approve)
        : can(Permissions.Regularization.Approve),
  )
  const tab: Tab = params.tab && tabs.includes(params.tab) ? params.tab : (tabs[0] ?? "leave")

  // Every queue loads whichever tab is open, so every tab's count is live.
  const leave = useLeaveApplications(
    { awaitingMe: true, pageSize: LEAVE_MAX_PAGE_SIZE },
    { enabled: tabs.includes("leave"), refetchInterval: REFRESH_MS },
  )
  const overtime = useOvertimeRecords(
    { awaitingMe: true, pageSize: OVERTIME_MAX_PAGE_SIZE },
    { enabled: tabs.includes("overtime"), refetchInterval: REFRESH_MS },
  )
  const regularizations = useRegularizations({ status: "Pending", pageSize: 200 }, tabs.includes("regularization"))

  const refresh = useCallback(
    () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: leaveKeys.all }),
        queryClient.invalidateQueries({ queryKey: overtimeKeys.all }),
        queryClient.invalidateQueries({ queryKey: attendanceKeys.all }),
      ]),
    [queryClient],
  )
  const { hidden, decide } = useDeferredDecisions(refresh)

  const leaveItems = useMemo<Item[]>(
    () => (leave.data?.items ?? []).map((application) => ({ kind: "leave", id: application.publicId, name: application.employee.fullName, leave: application })),
    [leave.data],
  )
  // The API's inbox already leaves out the caller's own OT (BR-09).
  const overtimeItems = useMemo<Item[]>(
    () => (overtime.data?.items ?? []).map((record) => ({ kind: "overtime", id: record.publicId, name: record.employee.fullName, overtime: record })),
    [overtime.data],
  )
  // Nobody decides their own request (BR-09), so the inbox never offers one.
  const regularizationItems = useMemo<Item[]>(
    () =>
      (regularizations.data?.items ?? [])
        .filter((request) => request.employee.publicId !== ownId)
        .map((request) => ({ kind: "regularization", id: request.publicId, name: request.employee.fullName, regularization: request })),
    [regularizations.data, ownId],
  )

  const counts: Record<Tab, number | null> = {
    leave: leave.data ? leaveItems.filter((item) => !hidden.has(item.id)).length : null,
    overtime: overtime.data ? overtimeItems.filter((item) => !hidden.has(item.id)).length : null,
    regularization: regularizations.data ? regularizationItems.filter((item) => !hidden.has(item.id)).length : null,
  }

  const items = tab === "leave" ? leaveItems : tab === "overtime" ? overtimeItems : regularizationItems
  const visible = useMemo(() => items.filter((item) => !hidden.has(item.id)), [items, hidden])
  const query = tab === "leave" ? leave : tab === "overtime" ? overtime : regularizations
  // The open row is React state, mirrored into the URL: a decision hides a row and moves the cursor in the
  // same render, where the URL (useSearchParams) would catch up a render later and lose the move.
  const [selectedId, setSelectedId] = useState(params.selected)
  // On a desktop the detail always shows something: the first row until another is chosen.
  const current = visible.find((item) => item.id === selectedId) ?? (desktop ? visible[0] : undefined)

  const [checked, setChecked] = useState<ReadonlySet<string>>(() => new Set())
  const [sheetOpen, setSheetOpen] = useState(false)
  const [rejecting, setRejecting] = useState<Item | null>(null)
  const [bulkOpen, setBulkOpen] = useState(false)
  // The approval comment belongs to one row: moving on starts a fresh one.
  const [note, setNote] = useState<{ id: string | undefined; text: string }>({ id: undefined, text: "" })
  const detailHeadingId = useId()
  const rowRefs = useRef(new Map<string, HTMLElement>())

  const select = useCallback(
    (id: string | undefined) => {
      setSelectedId(id)
      setParams({ selected: id }, { replace: true })
    },
    [setParams],
  )

  const comment = note.id === current?.id ? note.text : ""
  const setComment = (text: string) => setNote({ id: current?.id, text })

  useEffect(() => {
    if (current) rowRefs.current.get(current.id)?.scrollIntoView({ block: "nearest" })
  }, [current])

  /** The row after `ids` leave the list, so the cursor never falls off the end. */
  const nextAfter = (ids: ReadonlySet<string>): string | undefined => {
    const index = visible.findIndex((item) => item.id === current?.id)
    const remaining = visible.filter((item) => !ids.has(item.id))
    if (remaining.length === 0) return undefined
    const after = visible.slice(index + 1).find((item) => !ids.has(item.id))
    return (after ?? remaining[remaining.length - 1])!.id
  }

  const toDecision = (item: Item, note: string | null): DeferredDecision => ({
    id: item.id,
    label: item.name,
    send: (keepalive) =>
      item.kind === "leave"
        ? approveLeave(item.id, note, { keepalive })
        : item.kind === "overtime"
          ? approveOvertime(item.id, note, { keepalive })
          : backend.post(`regularizations/${item.id}/approve`, { comment: note }, { keepalive }),
  })

  const approve = (targets: Item[], note: string | null) => {
    if (targets.length === 0) return
    const ids = new Set(targets.map((item) => item.id))
    if (current && ids.has(current.id)) {
      select(nextAfter(ids))
      if (!desktop) setSheetOpen(false)
    }
    setChecked((existing) => new Set([...existing].filter((id) => !ids.has(id))))
    decide(
      targets.map((item) => toDecision(item, note)),
      targets.length === 1
        ? t(`undo.approved.${targets[0]!.kind}`, { name: targets[0]!.name })
        : t("undo.approvedMany", { count: targets.length }),
    )
  }

  const toggleCheck = (id: string) =>
    setChecked((existing) => {
      const next = new Set(existing)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })

  const openDetail = () => {
    if (!current) return
    if (desktop) document.getElementById(detailHeadingId)?.focus()
    else setSheetOpen(true)
  }

  // §4.4's keyboard: J/K move, A approves, R rejects, X checks, Enter opens, Esc clears the checks.
  // The listener is attached once and reads the latest handler through a ref, updated after each render.
  const keyboard = useRef<(event: KeyboardEvent) => void>(() => undefined)
  const onKey = (event: KeyboardEvent) => {
    if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey) return
    const target = event.target as HTMLElement | null
    if (target?.closest("input, textarea, select, [contenteditable=true], [role=combobox], [role=listbox], [role=menu]")) return
    if (rejecting || bulkOpen) return
    if (visible.length === 0) return

    const index = visible.findIndex((item) => item.id === current?.id)
    const key = event.key.toLowerCase()
    if (key === "j" || key === "k") {
      event.preventDefault()
      const next = key === "j" ? Math.min(visible.length - 1, index + 1) : Math.max(0, index === -1 ? 0 : index - 1)
      select(visible[next]!.id)
    } else if (key === "a" && current) {
      event.preventDefault()
      approve([current], comment.trim() || null)
    } else if (key === "r" && current) {
      event.preventDefault()
      setRejecting(current)
    } else if (key === "x" && current) {
      event.preventDefault()
      toggleCheck(current.id)
    } else if (event.key === "Enter" && current && !target?.closest("button, a")) {
      event.preventDefault()
      openDetail()
    } else if (event.key === "Escape" && checked.size > 0) {
      setChecked(new Set())
    }
  }
  useEffect(() => {
    keyboard.current = onKey
  })
  useEffect(() => {
    const listener = (event: KeyboardEvent) => keyboard.current(event)
    document.addEventListener("keydown", listener)
    return () => document.removeEventListener("keydown", listener)
  }, [])

  const checkedItems = visible.filter((item) => checked.has(item.id))
  const allChecked = visible.length > 0 && checkedItems.length === visible.length

  const detail = current ? (
    current.kind === "leave" ? (
      <LeaveApprovalDetail application={current.leave} headingId={detailHeadingId} />
    ) : current.kind === "overtime" ? (
      <OvertimeApprovalDetail record={current.overtime} headingId={detailHeadingId} />
    ) : (
      <RegularizationApprovalDetail request={current.regularization} headingId={detailHeadingId} />
    )
  ) : null

  const actions = current && (
    <DecisionBar
      comment={comment}
      onComment={setComment}
      onApprove={() => approve([current], comment.trim() || null)}
      onReject={() => setRejecting(current)}
    />
  )

  return (
    <div className="flex h-full flex-col">
      <PageHeader title={t("title")} description={t("description")}>
        <div role="tablist" aria-label={t("tabsLabel")} className="flex flex-wrap gap-0.5">
          {tabs.map((id) => (
            <button
              key={id}
              type="button"
              role="tab"
              aria-selected={tab === id}
              onClick={() => {
                setSelectedId(undefined)
                setParams({ tab: id, selected: undefined })
                setChecked(new Set())
              }}
              className={cn(
                "inline-flex h-4 items-center gap-0.75 rounded-pill px-1.5 text-13 font-medium",
                tab === id ? "bg-surface text-ink" : "text-on-band-soft not-aria-selected:hover:bg-band-hover",
              )}
            >
              {t(`tabs.${id}`)}
              <span
                aria-label={counts[id] === null ? undefined : t("countLabel", { count: counts[id] })}
                className={cn(
                  "min-w-2.5 rounded-pill px-0.5 text-center text-12 font-semibold tabular",
                  tab === id ? "bg-brand text-on-band" : "bg-band-hover text-on-band",
                )}
              >
                {counts[id] ?? "·"}
              </span>
            </button>
          ))}
        </div>
      </PageHeader>

      <PageBody className="flex min-h-0 flex-1 flex-col overflow-clip rounded-card bg-surface shadow-card">
        <div className="flex min-h-0 flex-1">
          {/* The list: 280px beside the detail; the whole width on a phone. */}
          <section
            aria-label={t(`listLabel.${tab}`)}
            className="flex min-h-0 w-full shrink-0 flex-col border-rule-soft md:w-[280px] md:border-r"
          >
            {visible.length > 0 && (
              <div className="flex h-6 shrink-0 items-center gap-1 border-b border-rule-soft px-1.5">
                <Checkbox
                  checked={allChecked ? true : checkedItems.length > 0 ? "indeterminate" : false}
                  onCheckedChange={(next) => setChecked(next === true ? new Set(visible.map((item) => item.id)) : new Set())}
                  aria-label={t("checkAll")}
                />
                {checkedItems.length > 0 ? (
                  <>
                    <span className="text-13 font-medium">{t("checked", { count: checkedItems.length })}</span>
                    <Button size="sm" className="ml-auto" onClick={() => setBulkOpen(true)}>
                      <CheckIcon aria-hidden="true" />
                      {t("approveChecked", { count: checkedItems.length })}
                    </Button>
                  </>
                ) : (
                  <span className="text-13 text-ink-muted">{t(`waiting.${tab}`, { count: visible.length })}</span>
                )}
              </div>
            )}

            <div className="relative min-h-0 flex-1 overflow-y-auto">
              {query.isError && !query.data ? (
                <div className="p-1.5">
                  <FormAlert>
                    <p>{errorText(query.error)}</p>
                  </FormAlert>
                </div>
              ) : query.isPending ? (
                <ul aria-hidden="true">
                  {Array.from({ length: 6 }, (_, index) => (
                    <li key={index} className="flex gap-1 border-b border-rule-soft px-1.5 py-1.25">
                      <Skeleton className="size-4 rounded-full" />
                      <div className="grid flex-1 gap-0.5">
                        <Skeleton className="h-2 w-16" />
                        <Skeleton className="h-1.5 w-20" />
                        <Skeleton className="h-1.5 w-12" />
                      </div>
                    </li>
                  ))}
                </ul>
              ) : visible.length === 0 ? (
                <EmptyState
                  title={t("empty.title")}
                  body={t(`empty.${tab}`)}
                  action={
                    <Button variant="outline" size="sm" asChild>
                      <Link
                        href={tab === "leave" ? "/leave/ledger" : tab === "overtime" ? "/overtime/review?view=all" : "/attendance/regularizations?status=all"}
                      >
                        {t("empty.recent")}
                      </Link>
                    </Button>
                  }
                  showAction={
                    tab === "regularization" ||
                    (tab === "leave" && can(Permissions.Scope.Company)) ||
                    (tab === "overtime" && can(Permissions.Overtime.Override))
                  }
                />
              ) : (
                <ul>
                  {items.map((item) => (
                    <InboxRow
                      key={item.id}
                      item={item}
                      leaving={hidden.has(item.id)}
                      active={item.id === current?.id}
                      checked={checked.has(item.id)}
                      onCheck={() => toggleCheck(item.id)}
                      onOpen={() => {
                        select(item.id)
                        if (!desktop) setSheetOpen(true)
                      }}
                      rowRef={(element) => {
                        if (element) rowRefs.current.set(item.id, element)
                        else rowRefs.current.delete(item.id)
                      }}
                    />
                  ))}
                </ul>
              )}
            </div>
          </section>

          {/* The detail: full context and the decision. Desktop only; a phone opens it as a sheet. */}
          <section aria-label={t("detailLabel")} className="hidden min-w-0 flex-1 flex-col md:flex">
            {detail ? (
              <>
                <div className="relative min-h-0 flex-1 overflow-y-auto px-3 py-2">{detail}</div>
                <div className="border-t border-rule-soft px-3 py-1.5">{actions}</div>
              </>
            ) : (
              !query.isPending && (
                <div className="flex flex-1 items-center justify-center p-3 text-14 text-ink-muted">
                  {visible.length === 0 ? t("detailEmpty") : t("detailPick")}
                </div>
              )
            )}
          </section>
        </div>

        {/* §4.4: the shortcuts, shown, in a footer bar. Keyboards live on desktops. */}
        <footer className="hidden shrink-0 flex-wrap items-center gap-x-2 gap-y-0.5 border-t border-rule-soft bg-surface-muted px-2 py-0.75 text-12 text-ink-muted md:flex">
          <Shortcut keys={["J", "K"]} label={t("keys.move")} />
          <Shortcut keys={["A"]} label={t("keys.approve")} />
          <Shortcut keys={["R"]} label={t("keys.reject")} />
          <Shortcut keys={["X"]} label={t("keys.check")} />
          <Shortcut keys={["Enter"]} label={t("keys.open")} />
          <Shortcut keys={["Esc"]} label={t("keys.clear")} />
        </footer>
      </PageBody>

      {/* A phone: the detail as a full-screen sheet with the decision at the bottom. */}
      <Sheet open={!desktop && sheetOpen && !!current} onOpenChange={setSheetOpen}>
        <SheetContent
          className="sm:max-w-none sm:rounded-none"
          closeLabel={t("close")}
          aria-describedby={undefined}
          // Focus the sheet itself, not the comment box: focusing a text field would pop the phone's keyboard.
          onOpenAutoFocus={(event) => {
            event.preventDefault()
            ;(event.currentTarget as HTMLElement).focus()
          }}
        >
          <SheetTitle className="sr-only">{current?.name}</SheetTitle>
          {/* Top padding clears the close button in the corner. */}
          <SheetBody className="pt-6">{detail}</SheetBody>
          <SheetFooter className="block">{actions}</SheetFooter>
        </SheetContent>
      </Sheet>

      {rejecting?.kind === "leave" && (
        <RejectLeaveDialog
          application={rejecting.leave}
          onClose={() => setRejecting(null)}
          onRejected={() => {
            if (current?.id === rejecting.id) select(nextAfter(new Set([rejecting.id])))
          }}
        />
      )}
      {rejecting?.kind === "overtime" && (
        <RejectOvertimeDialog
          record={rejecting.overtime}
          onClose={() => setRejecting(null)}
          onRejected={() => {
            if (current?.id === rejecting.id) select(nextAfter(new Set([rejecting.id])))
          }}
        />
      )}
      {rejecting?.kind === "regularization" && (
        <DecisionDialog
          request={rejecting.regularization}
          decision="reject"
          onClose={() => {
            setRejecting(null)
            void refresh()
          }}
        />
      )}

      {bulkOpen && (
        <BulkApproveDialog
          items={checkedItems}
          onClose={() => setBulkOpen(false)}
          onConfirm={() => {
            setBulkOpen(false)
            approve(checkedItems, null)
          }}
        />
      )}
    </div>
  )
}

/**
 * A row: enough to decide without opening it (§4.4): the person (initials stand in for a photo), the
 * dates, the leave type and what the balance will be after approval. It collapses out when decided.
 */
function InboxRow({
  item,
  leaving,
  active,
  checked,
  onCheck,
  onOpen,
  rowRef,
}: {
  item: Item
  leaving: boolean
  active: boolean
  checked: boolean
  onCheck: () => void
  onOpen: () => void
  rowRef: (element: HTMLElement | null) => void
}) {
  const t = useTranslations("approvals")

  return (
    <li
      ref={rowRef}
      aria-hidden={leaving || undefined}
      inert={leaving}
      className={cn(
        "grid transition-[grid-template-rows,opacity] duration-200 ease-out motion-reduce:transition-none",
        leaving ? "grid-rows-[0fr] opacity-0" : "grid-rows-[1fr] opacity-100",
      )}
    >
      <div className="min-h-0 overflow-hidden">
        <div
          className={cn(
            "relative flex gap-1 border-b border-rule-soft py-1 pr-1.5 pl-1.5",
            active ? "bg-brand-soft" : checked ? "bg-surface-muted" : "hover:bg-surface-muted",
          )}
        >
          {active && <span aria-hidden="true" className="absolute inset-y-0 left-0 w-0.5 bg-brand" />}
          <div className="flex flex-col items-center gap-0.75 pt-0.25">
            <Checkbox checked={checked} onCheckedChange={onCheck} aria-label={t("checkOne", { name: item.name })} />
          </div>
          <button type="button" onClick={onOpen} aria-current={active || undefined} className="flex min-w-0 flex-1 gap-1 text-left outline-none focus-visible:ring-2 focus-visible:ring-brand">
            <Avatar name={item.name} />
            <span className="grid min-w-0 flex-1 gap-0.25">
              <span className="flex items-baseline justify-between gap-0.5">
                <span className="truncate text-14 font-semibold text-ink">{item.name}</span>
                {item.kind === "leave" && (
                  <span className="shrink-0 text-12 font-semibold text-ink tabular">
                    <DayCount days={item.leave.totalDays} />
                  </span>
                )}
              </span>
              {item.kind === "leave" ? (
                <LeaveRowFacts application={item.leave} />
              ) : item.kind === "overtime" ? (
                <OvertimeRowFacts record={item.overtime} />
              ) : (
                <RegularizationRowFacts request={item.regularization} />
              )}
            </span>
          </button>
        </div>
      </div>
    </li>
  )
}

function LeaveRowFacts({ application }: { application: LeaveApplication }) {
  const t = useTranslations("approvals.row")
  const after = application.balances?.at(-1)?.availableAfter
  return (
    <>
      <span className="truncate text-13 text-ink">
        {formatLeaveRange(application.fromDate, application.toDate, { year: false })}
        <span className="text-ink-muted"> · {application.leaveType.name}</span>
      </span>
      <span className="flex flex-wrap items-center gap-x-0.5 text-12 text-ink-muted">
        {!application.leaveType.isPaid ? (
          t("unpaid")
        ) : after === undefined || after === null ? (
          <span className="text-danger">{t("noBalance")}</span>
        ) : (
          <span className={cn(after < 0 && "text-danger")}>{t("leaves", { days: formatDayCount(after) })}</span>
        )}
        {application.awaitingLevel === "Hr" && (
          <span className="rounded-sm bg-surface-muted px-0.5 font-semibold whitespace-nowrap text-ink">{t("hrLevel")}</span>
        )}
      </span>
    </>
  )
}

/** The date and day type, the sum (counted × rate = equivalent) and any cap it is above. */
function OvertimeRowFacts({ record }: { record: OvertimeRecord }) {
  const t = useTranslations("approvals.row")
  return (
    <>
      <span className="truncate text-13 text-ink">
        {format(parseISO(record.attendanceDate), "EEE d MMM")}
        {record.dayType !== "Working" && <span className="text-ink-muted"> · {t(`dayType.${record.dayType}`)}</span>}
      </span>
      <span className="flex flex-wrap items-center gap-x-0.5 gap-y-0.25 text-12 text-ink-muted">
        <OvertimeSum record={record} />
        <CapFlags record={record} />
      </span>
    </>
  )
}

function RegularizationRowFacts({ request }: { request: Regularization }) {
  const t = useTranslations("approvals.row")
  return (
    <>
      <span className="truncate text-13 text-ink">{format(parseISO(request.attendanceDate), "EEE d MMM")}</span>
      <span className="font-mono text-12 text-ink-muted tabular">
        {t("in")} {formatClockOn(request.requestedInLocal, request.attendanceDate) || "—"} · {t("out")}{" "}
        {formatClockOn(request.requestedOutLocal, request.attendanceDate) || "—"}
      </span>
    </>
  )
}

/** Approve (with an optional comment) and Reject (which asks for its reason). */
function DecisionBar({
  comment,
  onComment,
  onApprove,
  onReject,
}: {
  comment: string
  onComment: (value: string) => void
  onApprove: () => void
  onReject: () => void
}) {
  const t = useTranslations("approvals")
  const id = useId()
  return (
    <div className="grid gap-1">
      <div className="grid gap-0.25">
        <label htmlFor={id} className="text-13 font-medium text-ink-muted">
          {t("comment")}
        </label>
        <Textarea
          id={id}
          value={comment}
          onChange={(event) => onComment(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) {
              event.preventDefault()
              onApprove()
            }
          }}
          maxLength={LEAVE_COMMENT_MAX}
          rows={1}
          className="min-h-5"
        />
      </div>
      <div className="flex flex-wrap justify-end gap-1">
        <Button variant="outline" onClick={onReject} className="flex-1 sm:flex-none">
          <XIcon aria-hidden="true" />
          {t("reject")}
          <Kbd className="ml-0.5 hidden md:inline-flex">R</Kbd>
        </Button>
        <Button onClick={onApprove} className="flex-1 sm:flex-none">
          <CheckIcon aria-hidden="true" />
          {t("approve")}
          <Kbd className="ml-0.5 hidden bg-on-band/20 text-on-band md:inline-flex">A</Kbd>
        </Button>
      </div>
    </div>
  )
}

/** One confirm for the whole selection: approving usually needs no reason, so one click decides many. */
function BulkApproveDialog({ items, onClose, onConfirm }: { items: Item[]; onClose: () => void; onConfirm: () => void }) {
  const t = useTranslations("approvals.bulk")
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[520px]">
        <DialogHeader>
          <DialogTitle>{t("title", { count: items.length })}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
        <ul className="grid max-h-[50vh] gap-0.5 overflow-y-auto text-14">
          {items.map((item) => (
            <li key={item.id} className="flex flex-wrap items-baseline justify-between gap-x-1 rounded-md bg-surface-muted px-1 py-0.75">
              <span className="font-medium">{item.name}</span>
              <span className="text-13 text-ink-muted">
                {item.kind === "leave" ? (
                  <>
                    {formatLeaveRange(item.leave.fromDate, item.leave.toDate, { year: false })} · {item.leave.leaveType.code} ·{" "}
                    <DayCount days={item.leave.totalDays} />
                    {item.leave.balances?.at(-1)?.availableAfter != null &&
                      ` · ${t("leaves", { days: formatDayCount(item.leave.balances.at(-1)!.availableAfter!) })}`}
                  </>
                ) : item.kind === "overtime" ? (
                  <>
                    {format(parseISO(item.overtime.attendanceDate), "EEE d MMM")} · <OvertimeSum record={item.overtime} />
                    {(item.overtime.exceedsDailyCap || item.overtime.exceedsMonthlyCap) && ` · ${t("overCap")}`}
                  </>
                ) : (
                  format(parseISO(item.regularization.attendanceDate), "EEE d MMM")
                )}
              </span>
            </li>
          ))}
        </ul>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button onClick={onConfirm} autoFocus>
            <CheckIcon aria-hidden="true" />
            {t("confirm", { count: items.length })}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function EmptyState({ title, body, action, showAction = true }: { title: string; body: string; action?: ReactNode; showAction?: boolean }) {
  return (
    <div className="flex flex-col items-start gap-1 p-2">
      <InboxIcon aria-hidden="true" className="size-3 text-brand" />
      <p className="text-16 font-semibold text-ink">{title}</p>
      <p className="text-14 text-ink-muted">{body}</p>
      {showAction && action}
    </div>
  )
}

function Shortcut({ keys, label }: { keys: string[]; label: string }) {
  return (
    <span className="inline-flex items-center gap-0.5">
      {keys.map((key) => (
        <Kbd key={key} className="bg-surface text-ink shadow-[0_0_0_1px_var(--rule)]">
          {key}
        </Kbd>
      ))}
      {label}
    </span>
  )
}
