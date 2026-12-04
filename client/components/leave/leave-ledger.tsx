"use client"

import { zodResolver } from "@hookform/resolvers/zod"
import { format, parseISO } from "date-fns"
import { ChevronLeftIcon, ChevronRightIcon, PencilIcon, PlusIcon, SquareStackIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useMemo, useState } from "react"
import { useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import { FilterSelect } from "@/components/data-table/filters"
import { Pagination } from "@/components/data-table/pagination"
import { EmployeePicker } from "@/components/employees/employee-picker"
import { applyApiErrors } from "@/components/forms/api-errors"
import { SelectField, TextField } from "@/components/forms/fields"
import { FormAlert, FormNotice } from "@/components/forms/form-alert"
import { CardTitle, PageHeader, PagePanel, panelToolbarClass } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Skeleton } from "@/components/ui/skeleton"
import { useErrorText } from "@/lib/api/errors"
import { useLeaveApplications, useLeaveBalanceMutations, useLeaveBalances, useLeaveTypes } from "@/lib/api/leave-queries"
import type { LeaveApplication, LeaveBalance, LeaveType, LeaveTypeRef } from "@/lib/api/leave-types"
import type { EmployeeRef } from "@/lib/api/types"
import { formatInstant } from "@/lib/attendance-format"
import { todayInBusinessZone } from "@/lib/dates"
import { formatDayCount, formatLeaveRange } from "@/lib/leave-format"
import { Permissions } from "@/lib/permissions"
import {
  LEAVE_EARLIEST_YEAR,
  LEAVE_LATEST_YEAR,
  LEAVE_MAX_PAGE_SIZE,
  setLeaveBalanceSchema,
  type SetLeaveBalanceInput,
  type SetLeaveBalanceOutput,
} from "@/lib/schemas/leave"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { LeaveStatusBadge } from "./leave-bits"
import { CancelLeaveDialog } from "./leave-dialogs"

const PAGE_SIZES = [25, 50, 100] as const
const currentYear = () => Number(todayInBusinessZone().slice(0, 4))

const paramsSchema = z.object({
  employee: z.guid().optional().catch(undefined),
  year: z.coerce.number().int().min(LEAVE_EARLIEST_YEAR).max(LEAVE_LATEST_YEAR).default(currentYear).catch(currentYear),
  type: z.guid().optional().catch(undefined),
  page: z.coerce.number().int().min(1).default(1).catch(1),
  pageSize: z.coerce
    .number()
    .refine((size) => (PAGE_SIZES as readonly number[]).includes(size))
    .default(50)
    .catch(50),
})

/**
 * Screen 24, the Leave Ledger (FR-9.5): per employee and year, how each balance came to be: what was
 * granted (opening, carried forward, accrued, adjustments), then every application in order with what it
 * took, reserved or gave back, and the running figure, which ends at the balance's AvailableDays. Without an
 * employee it lists every balance of the year in scope. HR with `leave.configure` sets granted days and
 * opens a year's balances here.
 */
export function LeaveLedger() {
  const t = useTranslations("leave.ledger")
  const errorText = useErrorText()
  const { can } = useSession()
  const canConfigure = can(Permissions.Leave.Configure)
  const [params, setParams] = useUrlState(paramsSchema)
  const [initializing, setInitializing] = useState(false)
  const types = useLeaveTypes()

  // The picked employee's balances (the ledger below reads the same cached query) name them in the picker.
  const picked = useLeaveBalances({ year: params.year, employeeId: params.employee, pageSize: 50 }, !!params.employee)
  const pickedRef = params.employee ? picked.data?.items[0]?.employee : undefined

  const overview = useLeaveBalances(
    { year: params.year, leaveTypeId: params.type, page: params.page, pageSize: params.pageSize },
    !params.employee,
  )

  return (
    <div className="flex h-full flex-col">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          canConfigure && (
            <Button onClick={() => setInitializing(true)}>
              <SquareStackIcon aria-hidden="true" />
              {t("openYear", { year: params.year })}
            </Button>
          )
        }
      />

      <PagePanel>
        <div role="search" aria-label={t("filtersLabel")} className={panelToolbarClass}>
          <div className="w-full max-w-[360px]">
            <EmployeePicker
              // Remounts once the picked employee's name is known, so a bookmarked ledger shows who it is.
              key={pickedRef?.publicId ?? "none"}
              initial={pickedRef}
              value={params.employee ?? ""}
              onChange={(employee) => setParams({ employee: employee || undefined, page: 1 })}
              placeholder={t("employeePlaceholder")}
              aria-describedby={undefined}
            />
          </div>
          <YearStepper year={params.year} onChange={(year) => setParams({ year, page: 1 })} />
          {!params.employee && (
            <FilterSelect
              label={t("typeFilter")}
              allLabel={t("allTypes")}
              value={params.type}
              onChange={(type) => setParams({ type, page: 1 })}
              options={(types.data ?? []).map((type) => ({ value: type.publicId, label: type.name }))}
              className="w-[200px]"
            />
          )}
        </div>

        {params.employee ? (
          <EmployeeLedger employeeId={params.employee} year={params.year} types={types.data ?? []} canConfigure={canConfigure} />
        ) : (
          <>
            <div className="relative min-h-0 flex-1 overflow-auto">
              {overview.isError && !overview.data ? (
                <div className="p-2">
                  <FormAlert>
                    <p>{errorText(overview.error)}</p>
                  </FormAlert>
                </div>
              ) : (
                <table className="w-full min-w-[760px] text-13">
                  <thead className="sticky top-0 z-10 bg-surface-muted text-left text-12 text-ink-muted">
                    <tr>
                      <th scope="col" className="px-2 py-1 font-medium">{t("columns.employee")}</th>
                      <th scope="col" className="px-1 py-1 font-medium">{t("columns.type")}</th>
                      <th scope="col" className="px-1 py-1 text-right font-medium">{t("columns.granted")}</th>
                      <th scope="col" className="px-1 py-1 text-right font-medium">{t("columns.taken")}</th>
                      <th scope="col" className="px-1 py-1 text-right font-medium">{t("columns.pending")}</th>
                      <th scope="col" className="px-2 py-1 text-right font-medium">{t("columns.available")}</th>
                    </tr>
                  </thead>
                  <tbody className={cn("divide-y divide-rule-soft", overview.isPlaceholderData && "opacity-60")}>
                    {overview.isPending
                      ? Array.from({ length: 8 }, (_, index) => (
                          <tr key={index} aria-hidden="true" className="h-(--row-height)">
                            <td colSpan={6} className="px-2">
                              <Skeleton className="h-2 w-full" />
                            </td>
                          </tr>
                        ))
                      : overview.data.items.map((balance) => (
                          <tr
                            key={balance.publicId}
                            className="h-(--row-height) cursor-pointer hover:bg-surface-muted"
                            onClick={() => setParams({ employee: balance.employee.publicId, page: 1 })}
                          >
                            <td className="px-2">
                              <button
                                type="button"
                                className="text-left font-medium text-ink hover:text-brand hover:underline"
                                onClick={(event) => {
                                  event.stopPropagation()
                                  setParams({ employee: balance.employee.publicId, page: 1 })
                                }}
                              >
                                <span className="font-mono text-12 text-ink-muted">{balance.employee.employeeCode}</span> {balance.employee.fullName}
                              </button>
                            </td>
                            <td className="px-1">{balance.leaveType.name}</td>
                            <td className="px-1 text-right">{formatDayCount(granted(balance))}</td>
                            <td className="px-1 text-right">{formatDayCount(balance.takenDays)}</td>
                            <td className="px-1 text-right">{formatDayCount(balance.pendingDays)}</td>
                            <td className={cn("px-2 text-right font-semibold", balance.availableDays < 0 && "text-danger")}>
                              {formatDayCount(balance.availableDays)}
                            </td>
                          </tr>
                        ))}
                  </tbody>
                </table>
              )}
              {overview.data && overview.data.items.length === 0 && (
                <p className="px-2 py-3 text-14 text-ink-muted">{canConfigure ? t("emptyYearConfigure", { year: params.year }) : t("emptyYear", { year: params.year })}</p>
              )}
            </div>
            {overview.data && (
              <Pagination
                page={overview.data.page}
                pageSize={overview.data.pageSize}
                totalCount={overview.data.totalCount}
                totalPages={overview.data.totalPages}
                pageSizes={PAGE_SIZES}
                onPageChange={(page) => setParams({ page })}
                onPageSizeChange={(pageSize) => setParams({ pageSize, page: 1 })}
              />
            )}
          </>
        )}
      </PagePanel>

      {initializing && <InitializeDialog year={params.year} types={types.data ?? []} onClose={() => setInitializing(false)} />}
    </div>
  )
}

const granted = (balance: LeaveBalance) => balance.openingDays + balance.carriedForwardDays + balance.accruedDays + balance.adjustmentDays

function YearStepper({ year, onChange }: { year: number; onChange: (year: number) => void }) {
  const t = useTranslations("leave.ledger")
  return (
    <div className="flex items-center gap-0.25" role="group" aria-label={t("yearLabel")}>
      <Button variant="ghost" size="icon-sm" aria-label={t("previousYear")} disabled={year <= LEAVE_EARLIEST_YEAR} onClick={() => onChange(year - 1)}>
        <ChevronLeftIcon aria-hidden="true" />
      </Button>
      <span className="min-w-5 text-center text-14 font-semibold tabular" aria-live="polite">
        {year}
      </span>
      <Button variant="ghost" size="icon-sm" aria-label={t("nextYear")} disabled={year >= LEAVE_LATEST_YEAR} onClick={() => onChange(year + 1)}>
        <ChevronRightIcon aria-hidden="true" />
      </Button>
    </div>
  )
}

/** Days of an application that fall in the year (an application across 31 December splits). */
function daysInYear(application: LeaveApplication, year: number): number {
  return application.days
    .filter((day) => day.leaveDate.startsWith(`${year}-`))
    .reduce((sum, day) => sum + (day.dayPortion === "Full" ? 1 : 0.5), 0)
}

type LedgerEntry = {
  key: string
  date: string | null
  label: string
  application?: LeaveApplication
  change: number
  effect: "granted" | "taken" | "reserved" | "released"
}

function EmployeeLedger({
  employeeId,
  year,
  types,
  canConfigure,
}: {
  employeeId: string
  year: number
  types: LeaveType[]
  canConfigure: boolean
}) {
  const t = useTranslations("leave.ledger")
  const errorText = useErrorText()
  // Nobody sets their own granted days (the API refuses with leave_balance.self_change), so HR sees their own
  // ledger read-only.
  const { employeeId: ownEmployeeId } = useSession()
  const isOwn = ownEmployeeId === employeeId
  const canSetBalances = canConfigure && !isOwn
  const balances = useLeaveBalances({ year, employeeId, pageSize: 50 })
  const applications = useLeaveApplications({
    employeeId,
    fromDate: `${year}-01-01`,
    toDate: `${year}-12-31`,
    pageSize: LEAVE_MAX_PAGE_SIZE,
  })
  const [editing, setEditing] = useState<{ type: LeaveTypeRef; balance?: LeaveBalance } | null>(null)
  const [cancelling, setCancelling] = useState<LeaveApplication | null>(null)

  // One section per leave type that has a balance or an application this year.
  const sections = useMemo(() => {
    const byType = new Map<string, { type: LeaveTypeRef; balance?: LeaveBalance; applications: LeaveApplication[] }>()
    for (const balance of balances.data?.items ?? []) byType.set(balance.leaveType.publicId, { type: balance.leaveType, balance, applications: [] })
    for (const application of applications.data?.items ?? []) {
      const entry = byType.get(application.leaveType.publicId) ?? { type: application.leaveType, applications: [] }
      entry.applications.push(application)
      byType.set(application.leaveType.publicId, entry)
    }
    return [...byType.values()].sort((a, b) => a.type.name.localeCompare(b.type.name))
  }, [balances.data, applications.data])

  const employee: EmployeeRef | undefined = balances.data?.items[0]?.employee ?? applications.data?.items[0]?.employee
  const missingTypes = types.filter((type) => type.isActive && type.isPaid && !sections.some((section) => section.type.publicId === type.publicId))

  if (balances.isError || applications.isError) {
    return (
      <div className="p-2">
        <FormAlert>
          <p>{errorText(balances.error ?? applications.error)}</p>
        </FormAlert>
      </div>
    )
  }

  if (balances.isPending || applications.isPending) {
    return (
      <div className="grid gap-2 p-2" aria-hidden="true">
        <Skeleton className="h-6 w-32" />
        <Skeleton className="h-20 w-full" />
      </div>
    )
  }

  return (
    <div className="relative min-h-0 flex-1 overflow-auto px-2 py-2">
      {employee && (
        <p className="mb-1.5 text-14 text-ink-muted">
          {t("employeeYear", { name: employee.fullName, code: employee.employeeCode, year })}
        </p>
      )}

      {canConfigure && isOwn && <FormNotice className="mb-1.5">{t("ownBalanceReadOnly")}</FormNotice>}

      {sections.length === 0 && <p className="text-14 text-ink-muted">{t("nothingThisYear", { year })}</p>}

      <div className="grid gap-3">
        {sections.map((section) => (
          <TypeLedger
            key={section.type.publicId}
            year={year}
            type={section.type}
            balance={section.balance}
            applications={section.applications}
            canConfigure={canSetBalances}
            onEdit={() => setEditing({ type: section.type, balance: section.balance })}
            onCancel={setCancelling}
          />
        ))}
      </div>

      {canSetBalances && missingTypes.length > 0 && (
        <div className="mt-3 flex flex-wrap items-center gap-1 border-t border-rule-soft pt-2">
          <span className="text-13 text-ink-muted">{t("noBalanceFor")}</span>
          {missingTypes.map((type) => (
            <Button key={type.publicId} variant="outline" size="sm" onClick={() => setEditing({ type })}>
              <PlusIcon aria-hidden="true" />
              {type.name}
            </Button>
          ))}
        </div>
      )}

      {editing && (
        <SetBalanceDialog
          employeeId={employeeId}
          year={year}
          type={editing.type}
          balance={editing.balance}
          annual={types.find((type) => type.publicId === editing.type.publicId)?.annualEntitlementDays}
          onClose={() => setEditing(null)}
        />
      )}
      {cancelling && <CancelLeaveDialog application={cancelling} onClose={() => setCancelling(null)} />}
    </div>
  )
}

function TypeLedger({
  year,
  type,
  balance,
  applications,
  canConfigure,
  onEdit,
  onCancel,
}: {
  year: number
  type: LeaveTypeRef
  balance: LeaveBalance | undefined
  applications: LeaveApplication[]
  canConfigure: boolean
  onEdit: () => void
  onCancel: (application: LeaveApplication) => void
}) {
  const t = useTranslations("leave.ledger")
  const { can } = useSession()
  const canCancel = can(Permissions.Leave.Approve)

  const entries: LedgerEntry[] = []
  if (balance) {
    entries.push({ key: "opening", date: `${year}-01-01`, label: t("entry.opening"), change: balance.openingDays, effect: "granted" })
    if (balance.carriedForwardDays !== 0) {
      entries.push({ key: "carried", date: `${year}-01-01`, label: t("entry.carried", { year: year - 1 }), change: balance.carriedForwardDays, effect: "granted" })
    }
    if (balance.accruedDays !== 0) entries.push({ key: "accrued", date: null, label: t("entry.accrued"), change: balance.accruedDays, effect: "granted" })
    if (balance.adjustmentDays !== 0) entries.push({ key: "adjustment", date: null, label: t("entry.adjustment"), change: balance.adjustmentDays, effect: "granted" })
  }
  for (const application of [...applications].sort((a, b) => a.appliedAtUtc.localeCompare(b.appliedAtUtc))) {
    const days = daysInYear(application, year)
    const effect: LedgerEntry["effect"] =
      application.status === "Approved"
        ? "taken"
        : application.status === "Pending" || application.status === "ManagerApproved"
          ? "reserved"
          : "released"
    entries.push({
      key: application.publicId,
      date: application.appliedAtUtc,
      label: t("entry.application", { range: formatLeaveRange(application.fromDate, application.toDate), days: formatDayCount(days) }),
      application,
      change: effect === "released" || !type.isPaid ? 0 : -days,
      effect,
    })
  }

  let running = 0
  return (
    <section aria-labelledby={`ledger-${type.publicId}`} className="rounded-md border border-rule-soft">
      <div className="flex flex-wrap items-center justify-between gap-1 border-b border-rule-soft px-2 py-1">
        <CardTitle id={`ledger-${type.publicId}`} className="text-16">
          {type.name} <span className="font-mono text-12 font-normal text-ink-muted">{type.code}</span>
        </CardTitle>
        {canConfigure && type.isPaid && (
          <Button variant="outline" size="sm" onClick={onEdit}>
            <PencilIcon aria-hidden="true" />
            {balance ? t("editBalance") : t("addBalance")}
          </Button>
        )}
      </div>

      {balance ? (
        <dl className="grid grid-cols-3 gap-1 border-b border-rule-soft px-2 py-1 text-13 sm:grid-cols-7">
          {(
            [
              ["opening", balance.openingDays],
              ["carried", balance.carriedForwardDays],
              ["accrued", balance.accruedDays],
              ["adjustment", balance.adjustmentDays],
              ["taken", balance.takenDays],
              ["pending", balance.pendingDays],
              ["available", balance.availableDays],
            ] as const
          ).map(([key, value]) => (
            <div key={key}>
              <dt className="text-12 text-ink-muted">{t(`figures.${key}`)}</dt>
              <dd className={cn("font-semibold tabular", key === "available" && "text-16")}>{formatDayCount(value)}</dd>
            </div>
          ))}
        </dl>
      ) : (
        <p className="border-b border-rule-soft px-2 py-1 text-13 text-ink-muted">{type.isPaid ? t("noBalance", { year }) : t("unpaid")}</p>
      )}

      <div className="overflow-x-auto">
        <table className="w-full min-w-[640px] text-13">
          <thead className="bg-surface-muted text-left text-12 text-ink-muted">
            <tr>
              <th scope="col" className="px-2 py-0.75 font-medium">{t("columns.date")}</th>
              <th scope="col" className="px-1 py-0.75 font-medium">{t("columns.entry")}</th>
              <th scope="col" className="px-1 py-0.75 font-medium">{t("columns.status")}</th>
              <th scope="col" className="px-1 py-0.75 text-right font-medium">{t("columns.change")}</th>
              {type.isPaid && <th scope="col" className="px-1 py-0.75 text-right font-medium">{t("columns.running")}</th>}
              <th scope="col" className="w-0 px-2 py-0.75"><span className="sr-only">{t("columns.actions")}</span></th>
            </tr>
          </thead>
          <tbody className="divide-y divide-rule-soft">
            {entries.map((entry) => {
              running += entry.change
              return (
                <tr key={entry.key} className="h-(--row-height)">
                  <td className="px-2 whitespace-nowrap text-ink-muted tabular">
                    {entry.date ? (entry.date.length > 10 ? formatInstant(entry.date) : format(parseISO(entry.date), "dd MMM yyyy")) : "—"}
                  </td>
                  <td className="px-1">
                    {entry.label}
                    {entry.application?.status === "Cancelled" && entry.application.cancelReason && (
                      <span className="block text-12 text-ink-muted">“{entry.application.cancelReason}”</span>
                    )}
                  </td>
                  <td className="px-1">{entry.application ? <LeaveStatusBadge application={entry.application} /> : <span className="text-ink-muted">{t("effect.granted")}</span>}</td>
                  <td className={cn("px-1 text-right font-medium tabular", entry.change < 0 && "text-ink", entry.change === 0 && "text-ink-muted")}>
                    {entry.change > 0 ? "+" : ""}
                    {formatDayCount(entry.change)}
                    {entry.application && entry.change !== 0 && <span className="block text-12 font-normal text-ink-muted">{t(`effect.${entry.effect}`)}</span>}
                  </td>
                  {type.isPaid && <td className="px-1 text-right font-semibold tabular">{formatDayCount(running)}</td>}
                  <td className="px-2 text-right">
                    {canCancel && entry.application && ["Pending", "ManagerApproved", "Approved"].includes(entry.application.status) && (
                      <Button variant="ghost" size="sm" onClick={() => onCancel(entry.application!)}>
                        {t("cancel")}
                      </Button>
                    )}
                  </td>
                </tr>
              )
            })}
            {entries.length === 0 && (
              <tr>
                <td colSpan={6} className="px-2 py-1.5 text-ink-muted">
                  {t("noEntries")}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </section>
  )
}

/** Sets the granted days of one balance; taken and pending only ever move with applications (BR-13). */
function SetBalanceDialog({
  employeeId,
  year,
  type,
  balance,
  annual,
  onClose,
}: {
  employeeId: string
  year: number
  type: LeaveTypeRef
  balance: LeaveBalance | undefined
  annual: number | undefined
  onClose: () => void
}) {
  const t = useTranslations("leave.ledger.edit")
  const errorText = useErrorText()
  const { set } = useLeaveBalanceMutations()
  const [formError, setFormError] = useState<string | null>(null)
  const form = useForm<SetLeaveBalanceInput, unknown, SetLeaveBalanceOutput>({
    resolver: zodResolver(setLeaveBalanceSchema),
    defaultValues: {
      employeeId,
      leaveTypeId: type.publicId,
      year,
      openingDays: String(balance?.openingDays ?? annual ?? 0),
      accruedDays: String(balance?.accruedDays ?? 0),
      carriedForwardDays: String(balance?.carriedForwardDays ?? 0),
      adjustmentDays: String(balance?.adjustmentDays ?? 0),
    },
  })

  const submit = form.handleSubmit(async (values) => {
    setFormError(null)
    try {
      await set.mutateAsync(values)
      toast.success(t("saved", { type: type.name, year }))
      onClose()
    } catch (error) {
      if (!applyApiErrors(error, form.setError, ["openingDays", "accruedDays", "carriedForwardDays", "adjustmentDays"])) setFormError(errorText(error))
    }
  })

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[480px]">
        <DialogHeader>
          <DialogTitle>{t("title", { type: type.name, year })}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
        <form id="set-balance" onSubmit={submit} noValidate className="grid gap-2 sm:grid-cols-2">
          <TextField control={form.control} name="openingDays" label={t("opening")} inputMode="decimal" suffix={t("days")} required />
          <TextField control={form.control} name="carriedForwardDays" label={t("carried")} inputMode="decimal" suffix={t("days")} required />
          <TextField control={form.control} name="accruedDays" label={t("accrued")} inputMode="decimal" suffix={t("days")} required />
          <TextField
            control={form.control}
            name="adjustmentDays"
            label={t("adjustment")}
            inputMode="decimal"
            suffix={t("days")}
            description={t("adjustmentHint")}
            required
          />
        </form>
        {balance && (
          <p className="text-13 text-ink-muted">
            {t("movedByApplications", { taken: formatDayCount(balance.takenDays), pending: formatDayCount(balance.pendingDays) })}
          </p>
        )}
        <FormAlert>{formError}</FormAlert>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button type="submit" form="set-balance" disabled={set.isPending}>
            {t("save")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Opens a year's balances for everyone in scope: the entitlement plus allowed carry-forward. Re-running fills gaps only. */
function InitializeDialog({ year, types, onClose }: { year: number; types: LeaveType[]; onClose: () => void }) {
  const t = useTranslations("leave.ledger.initialize")
  const errorText = useErrorText()
  const { initialize } = useLeaveBalanceMutations()
  const form = useForm<{ leaveTypeId: string }>({ defaultValues: { leaveTypeId: "" } })

  const submit = form.handleSubmit(async ({ leaveTypeId }) => {
    try {
      const result = await initialize.mutateAsync({ year, leaveTypeId: leaveTypeId || null })
      toast.success(t("done", { created: result.created, existing: result.existing, year }))
      onClose()
    } catch {
      // Shown below.
    }
  })

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[460px]">
        <DialogHeader>
          <DialogTitle>{t("title", { year })}</DialogTitle>
          <DialogDescription>{t("description", { previous: year - 1 })}</DialogDescription>
        </DialogHeader>
        <form id="initialize-balances" onSubmit={submit} noValidate>
          <SelectField
            control={form.control}
            name="leaveTypeId"
            label={t("type")}
            options={types.filter((type) => type.isActive).map((type) => ({ value: type.publicId, label: type.name }))}
            noneLabel={t("allTypes")}
          />
        </form>
        {initialize.isError && (
          <FormAlert>
            <p>{errorText(initialize.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button type="submit" form="initialize-balances" disabled={initialize.isPending}>
            {t("confirm", { year })}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
