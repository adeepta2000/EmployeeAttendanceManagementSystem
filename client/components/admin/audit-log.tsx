"use client"

import { getCoreRowModel, useReactTable, type ColumnDef } from "@tanstack/react-table"
import { addDays, format, parseISO, subMilliseconds } from "date-fns"
import { formatInTimeZone, fromZonedTime } from "date-fns-tz"
import { FilterXIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useId, useMemo, useState } from "react"

import { DataTable } from "@/components/data-table/data-table"
import { FilterSelect, SearchBox } from "@/components/data-table/filters"
import { Pagination } from "@/components/data-table/pagination"
import { FormAlert } from "@/components/forms/form-alert"
import { PageHeader, PagePanel, panelToolbarClass } from "@/components/page-header"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import { useAuditLog } from "@/lib/api/admin-queries"
import type { AuditLogEntry } from "@/lib/api/admin-types"
import { useErrorText } from "@/lib/api/errors"
import { BUSINESS_TIME_ZONE } from "@/lib/dates"
import { auditParamsSchema, type AuditParams } from "@/lib/schemas/admin"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

const PAGE_SIZES = [25, 50, 100, 200] as const
const EMPTY: AuditLogEntry[] = []

/** The entity types the trail records (AuditPolicy leaves out logs, tokens, raw punches and derived rows). */
const ENTITIES = [
  "AppSetting",
  "AttendancePeriod",
  "AttendanceRegularization",
  "Department",
  "Designation",
  "Employee",
  "EmployeeShiftRoster",
  "Holiday",
  "HolidayLocation",
  "LeaveApplication",
  "LeaveApplicationDay",
  "LeaveApproval",
  "LeaveBalance",
  "LeaveType",
  "OvertimeAuthorization",
  "OvertimeRecord",
  "OvertimeRule",
  "Role",
  "RolePermission",
  "Shift",
  "User",
  "UserRole",
  "WeeklyOffPattern",
  "WorkLocation",
] as const

const ACTIONS = ["Create", "Update", "Delete", "Restore", "Lock", "Unlock", "Deactivate", "Permissions"] as const

/** A calendar day in Asia/Dhaka as the UTC instant it starts at. */
function dayStartUtc(date: string): string {
  return fromZonedTime(`${date}T00:00:00`, BUSINESS_TIME_ZONE).toISOString()
}

/** The last instant of a calendar day in Asia/Dhaka: the next day's start, less a millisecond. */
function dayEndUtc(date: string): string {
  const next = format(addDays(parseISO(date), 1), "yyyy-MM-dd")
  return subMilliseconds(fromZonedTime(`${next}T00:00:00`, BUSINESS_TIME_ZONE), 1).toISOString()
}

function formatTimestamp(utc: string): string {
  return formatInTimeZone(parseISO(utc), BUSINESS_TIME_ZONE, "dd MMM yyyy, HH:mm:ss")
}

/**
 * Screen 35, the Audit Log (FR-12.2): every recorded change, newest first, filtered by record, person, action and
 * dates (all in the URL, §4.5). A row opens its old and new values side by side. Masked values (`[redacted]`,
 * partial emails) stay masked: the trail never held them in full.
 */
export function AuditLog() {
  const t = useTranslations("admin.audit")
  const errorText = useErrorText()
  const [params, setParams] = useUrlState(auditParamsSchema)
  const [pageSize, setPageSize] = useState(50)
  const [open, setOpen] = useState<AuditLogEntry | null>(null)
  const fromId = useId()
  const toId = useId()

  const query = {
    entityName: params.entity || undefined,
    entityId: params.id || undefined,
    userId: params.user || undefined,
    action: params.action || undefined,
    fromUtc: params.from ? dayStartUtc(params.from) : undefined,
    // Up to the end of the chosen day: the start of the next, less a millisecond.
    toUtc: params.to ? dayEndUtc(params.to) : undefined,
    page: params.page,
    pageSize,
  }
  const log = useAuditLog(query)
  const filtered = !!(params.entity || params.id || params.user || params.action || params.from || params.to)
  const rangeInvalid = !!params.from && !!params.to && params.to < params.from

  const filterBy = (patch: Partial<AuditParams>) => setParams({ ...patch, page: 1 })

  const columns = useMemo<ColumnDef<AuditLogEntry>[]>(
    () => [
      {
        id: "time",
        header: t("columns.time"),
        meta: { className: "w-[190px]", skeletonWidth: "80%" },
        cell: ({ row }) => (
          <button type="button" onClick={() => setOpen(row.original)} className="text-left font-mono text-12 text-ink hover:underline">
            {formatTimestamp(row.original.timestampUtc)}
          </button>
        ),
      },
      {
        id: "record",
        header: t("columns.record"),
        meta: { className: "w-[30%]", skeletonWidth: "70%" },
        cell: ({ row }) => (
          <span className="block min-w-0">
            <button type="button" className="font-medium text-ink hover:underline" onClick={() => filterBy({ entity: row.original.entityName, id: "" })}>
              {row.original.entityName}
            </button>
            <button
              type="button"
              className="block max-w-full truncate font-mono text-12 text-ink-muted hover:underline"
              title={t("filterRecord")}
              onClick={() => filterBy({ entity: row.original.entityName, id: row.original.entityId })}
            >
              {row.original.entityId}
            </button>
          </span>
        ),
      },
      {
        id: "action",
        header: t("columns.action"),
        meta: { className: "w-[130px]", skeletonWidth: "60%" },
        cell: ({ row }) => <ActionBadge action={row.original.action} />,
      },
      {
        id: "user",
        header: t("columns.user"),
        meta: { className: "w-[22%]", skeletonWidth: "70%" },
        cell: ({ row }) =>
          row.original.userId === "system" ? (
            <span className="text-ink-muted">{t("system")}</span>
          ) : (
            <button type="button" className="truncate text-left text-ink hover:underline" onClick={() => filterBy({ user: row.original.userId })}>
              {row.original.userName ?? row.original.userId}
            </button>
          ),
      },
      {
        id: "changes",
        header: t("columns.changes"),
        // Cells don't wrap by default; this one does (two lines at most), so a long field list can't widen the table.
        meta: { className: "whitespace-normal", skeletonWidth: "60%" },
        cell: ({ row }) => (
          <button type="button" onClick={() => setOpen(row.original)} className="line-clamp-2 break-words text-left text-12 text-ink-muted hover:text-ink">
            {changedFields(row.original).join(", ") || "—"}
          </button>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps -- filterBy only patches the URL
    [t],
  )

  // eslint-disable-next-line react-hooks/incompatible-library -- TanStack Table memoizes its own row models
  const table = useReactTable({
    data: log.data?.items ?? EMPTY,
    columns,
    getCoreRowModel: getCoreRowModel(),
    manualPagination: true,
    pageCount: log.data?.totalPages ?? -1,
    state: { pagination: { pageIndex: params.page - 1, pageSize } },
  })

  return (
    <div className="flex h-full flex-col">
      <PageHeader title={t("title")} description={t("description")} />
      <PagePanel>
        <div className={panelToolbarClass}>
          <FilterSelect
            label={t("entity")}
            allLabel={t("allEntities")}
            value={params.entity || undefined}
            onChange={(entity) => filterBy({ entity: entity ?? "", id: "" })}
            options={ENTITIES.map((name) => ({ value: name, label: name }))}
            className="max-w-28 min-w-16"
          />
          <SearchBox value={params.id} onChange={(id) => filterBy({ id })} label={t("recordId")} placeholder={t("recordIdPlaceholder")} />
          <FilterSelect
            label={t("action")}
            allLabel={t("allActions")}
            value={params.action || undefined}
            onChange={(action) => filterBy({ action: action ?? "" })}
            options={ACTIONS.map((action) => ({ value: action, label: t(`actions.${action}`) }))}
          />
          <label htmlFor={fromId} className="sr-only">
            {t("from")}
          </label>
          <Input
            id={fromId}
            type="date"
            value={params.from ?? ""}
            onChange={(event) => filterBy({ from: event.target.value || undefined })}
            className="w-auto"
            aria-label={t("from")}
          />
          <span aria-hidden="true" className="text-ink-muted">
            –
          </span>
          <label htmlFor={toId} className="sr-only">
            {t("to")}
          </label>
          <Input
            id={toId}
            type="date"
            value={params.to ?? ""}
            onChange={(event) => filterBy({ to: event.target.value || undefined })}
            className="w-auto"
            aria-invalid={rangeInvalid}
            aria-label={t("to")}
          />
          {params.user && (
            <span className="flex items-center gap-0.5 rounded-pill border border-rule bg-surface-muted px-0.75 py-0.25 text-12">
              {t("byUser", { user: log.data?.items.find((e) => e.userId === params.user)?.userName ?? params.user })}
            </span>
          )}
          {filtered && (
            <Button
              variant="ghost"
              size="sm"
              className="ml-auto"
              onClick={() => setParams({ entity: "", id: "", user: "", action: "", from: undefined, to: undefined, page: 1 })}
            >
              <FilterXIcon aria-hidden="true" />
              {t("clear")}
            </Button>
          )}
        </div>
        {rangeInvalid ? (
          <div className="p-2">
            <FormAlert>
              <p>{t("rangeInvalid")}</p>
            </FormAlert>
          </div>
        ) : log.isError && !log.data ? (
          <div className="p-2">
            <FormAlert>
              <p>{errorText(log.error)}</p>
            </FormAlert>
          </div>
        ) : (
          <DataTable
            table={table}
            caption={t("caption")}
            isLoading={log.isPending}
            isRefreshing={log.isPlaceholderData}
            skeletonRows={12}
            className="min-h-0 flex-1"
            empty={<p className="py-4 text-center text-14 text-ink-muted">{filtered ? t("emptyFiltered") : t("empty")}</p>}
          />
        )}
        {log.data && log.data.totalCount > 0 && !rangeInvalid && (
          <Pagination
            page={log.data.page}
            pageSize={log.data.pageSize}
            totalCount={log.data.totalCount}
            totalPages={log.data.totalPages}
            pageSizes={PAGE_SIZES}
            onPageChange={(page) => setParams({ page })}
            onPageSizeChange={(size) => {
              setPageSize(size)
              setParams({ page: 1 })
            }}
          />
        )}
      </PagePanel>
      <AuditEntrySheet entry={open} onClose={() => setOpen(null)} onFilterRecord={(entity, id) => filterBy({ entity, id })} />
    </div>
  )
}

function ActionBadge({ action }: { action: string }) {
  const t = useTranslations("admin.audit.actions")
  const known = (ACTIONS as readonly string[]).includes(action)
  return (
    <span
      className={cn(
        "inline-flex h-2.75 items-center rounded-pill border px-0.75 text-12 font-medium",
        action === "Delete" || action === "Deactivate" || action === "Unlock"
          ? "border-danger/30 bg-danger/10 text-danger"
          : action === "Create" || action === "Restore"
            ? "border-brand/30 bg-brand-soft text-brand"
            : "border-rule bg-surface-muted text-ink",
      )}
    >
      {known ? t(action) : action}
    </span>
  )
}

function changedFields(entry: AuditLogEntry): string[] {
  return [...new Set([...Object.keys(entry.newValues ?? {}), ...Object.keys(entry.oldValues ?? {})])]
}

function show(value: unknown): string {
  if (value === undefined) return ""
  if (value === null) return "null"
  if (typeof value === "string") return value
  return JSON.stringify(value)
}

/** One entry: who, when, from where, and every field's old and new value side by side. */
function AuditEntrySheet({
  entry,
  onClose,
  onFilterRecord,
}: {
  entry: AuditLogEntry | null
  onClose: () => void
  onFilterRecord: (entity: string, id: string) => void
}) {
  const t = useTranslations("admin.audit.detail")
  const fields = entry ? changedFields(entry) : []

  return (
    <Sheet open={!!entry} onOpenChange={(next) => !next && onClose()}>
      <SheetContent closeLabel={t("close")} className="sm:max-w-[640px]">
        {entry && (
          <>
            <SheetHeader>
              <SheetTitle>
                {entry.entityName} · <ActionBadge action={entry.action} />
              </SheetTitle>
              <SheetDescription className="font-mono">{entry.entityId}</SheetDescription>
            </SheetHeader>
            <SheetBody className="grid content-start gap-2">
              <dl className="grid grid-cols-[auto_1fr] gap-x-2 gap-y-0.5 text-13">
                <dt className="text-ink-muted">{t("when")}</dt>
                <dd className="font-mono">{formatTimestamp(entry.timestampUtc)}</dd>
                <dt className="text-ink-muted">{t("who")}</dt>
                <dd>{entry.userId === "system" ? t("system") : (entry.userName ?? entry.userId)}</dd>
                {entry.ipAddress && (
                  <>
                    <dt className="text-ink-muted">{t("ip")}</dt>
                    <dd className="font-mono">{entry.ipAddress}</dd>
                  </>
                )}
                {entry.correlationId && (
                  <>
                    <dt className="text-ink-muted">{t("correlation")}</dt>
                    <dd className="font-mono break-all">{entry.correlationId}</dd>
                  </>
                )}
              </dl>
              {fields.length === 0 ? (
                <p className="rounded-lg bg-surface-muted p-2 text-14 text-ink-muted">{t("noValues")}</p>
              ) : (
                <table className="w-full table-fixed border-separate border-spacing-0 text-13">
                  <caption className="sr-only">{t("caption")}</caption>
                  <thead>
                    <tr className="text-left text-12 text-ink-muted">
                      <th scope="col" className="w-[28%] border-b border-rule py-0.5 pr-1 font-medium">
                        {t("field")}
                      </th>
                      <th scope="col" className="border-b border-rule px-1 py-0.5 font-medium">
                        {t("old")}
                      </th>
                      <th scope="col" className="border-b border-rule px-1 py-0.5 font-medium">
                        {t("new")}
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {fields.map((field) => {
                      const before = entry.oldValues?.[field]
                      const after = entry.newValues?.[field]
                      const hasBefore = entry.oldValues !== null && field in (entry.oldValues ?? {})
                      const hasAfter = entry.newValues !== null && field in (entry.newValues ?? {})
                      return (
                        <tr key={field} className="align-top">
                          <th scope="row" className="border-b border-rule-soft py-0.75 pr-1 text-left font-mono text-12 font-normal break-words text-ink">
                            {field}
                          </th>
                          <td className={cn("border-b border-rule-soft px-1 py-0.75 font-mono text-12 break-words", hasBefore && "bg-danger/5 text-ink")}>
                            {hasBefore ? (
                              <>
                                <span className="sr-only">{t("was")} </span>
                                {show(before)}
                              </>
                            ) : (
                              <span className="text-ink-muted">—</span>
                            )}
                          </td>
                          <td className={cn("border-b border-rule-soft px-1 py-0.75 font-mono text-12 break-words", hasAfter && "bg-brand-soft text-ink")}>
                            {hasAfter ? (
                              <>
                                <span className="sr-only">{t("now")} </span>
                                {show(after)}
                              </>
                            ) : (
                              <span className="text-ink-muted">—</span>
                            )}
                          </td>
                        </tr>
                      )
                    })}
                  </tbody>
                </table>
              )}
              <Button variant="outline" size="sm" className="justify-self-start" onClick={() => onFilterRecord(entry.entityName, entry.entityId)}>
                {t("history")}
              </Button>
            </SheetBody>
          </>
        )}
      </SheetContent>
    </Sheet>
  )
}
