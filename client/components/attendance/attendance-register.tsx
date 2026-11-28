"use client"

import { getCoreRowModel, useReactTable, type ColumnDef } from "@tanstack/react-table"
import { differenceInCalendarDays, format, parseISO, subDays } from "date-fns"
import { CircleAlertIcon, PlayIcon, XIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useMemo, useState, type ReactNode } from "react"

import { DataTable } from "@/components/data-table/data-table"
import { DensityToggle } from "@/components/data-table/density-toggle"
import { FilterSelect, SearchBox } from "@/components/data-table/filters"
import { Pagination } from "@/components/data-table/pagination"
import { FormAlert } from "@/components/forms/form-alert"
import { PageHeader, PagePanel, panelToolbarClass } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { StatusPill } from "@/components/status-pill"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Skeleton } from "@/components/ui/skeleton"
import { useAttendanceDaily, useAttendanceSummary } from "@/lib/api/attendance-queries"
import { AttendanceStatusNames, type AttendanceDaily, type AttendanceDailySummary } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { useDepartments } from "@/lib/api/queries"
import { formatClockOn, formatMinutes } from "@/lib/attendance-format"
import { formatDate, todayInBusinessZone } from "@/lib/dates"
import { Permissions } from "@/lib/permissions"
import {
  MAX_RANGE_DAYS,
  REGISTER_PAGE_SIZES,
  registerParamsSchema,
  toDailyListQuery,
  type RegisterParams,
} from "@/lib/schemas/attendance"
import { AttendanceStatuses, statusFromApi, type AttendanceStatus } from "@/lib/status"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { DayDrawer } from "./day-drawer"

type StatusFilter = NonNullable<RegisterParams["status"]>

/** The summary strip's counts, in the order a supervisor scans them: who is missing comes second. */
const SUMMARY: { filter: StatusFilter; status: AttendanceStatus; count: (s: AttendanceDailySummary) => number }[] = [
  { filter: "Present", status: "present", count: (s) => s.present },
  { filter: "Absent", status: "absent", count: (s) => s.absent },
  { filter: "Late", status: "late", count: (s) => s.late },
  { filter: "HalfDay", status: "halfDay", count: (s) => s.halfDay },
  { filter: "OnLeave", status: "leave", count: (s) => s.onLeave },
  { filter: "WeeklyOff", status: "weeklyOff", count: (s) => s.weeklyOff },
  { filter: "Holiday", status: "holiday", count: (s) => s.holiday },
  { filter: "Pending", status: "pending", count: (s) => s.pending },
]

/**
 * Screen 19, the Attendance Register: every processed employee-day in the caller's scope (HR: everyone; a
 * manager: their reporting tree, which makes it screen 13's daily team view too). Every filter is in the URL
 * (§4.5), so "my department, absent today" can be bookmarked and shared. Desktop-first; below `md` each row
 * becomes a card (§4.6). A row opens the day drawer without leaving the list.
 */
export function AttendanceRegister() {
  const t = useTranslations("attendance.register")
  const tStatusNames = useTranslations("attendance.statusNames")
  const errorText = useErrorText()
  const { can, employeeId: ownEmployeeId } = useSession()
  const [params, setParams, defaults] = useUrlState(registerParamsSchema)
  const today = todayInBusinessZone()

  const query = useMemo(() => toDailyListQuery(params), [params])
  const rangeDays = differenceInCalendarDays(parseISO(params.to), parseISO(params.from)) + 1
  const rangeValid = rangeDays >= 1 && rangeDays <= MAX_RANGE_DAYS
  const list = useAttendanceDaily(query, rangeValid)
  const summary = useAttendanceSummary(
    { fromDate: params.from, toDate: params.to, departmentId: params.department, employeeId: params.employee, search: params.q || undefined },
    rangeValid,
  )
  const departments = useDepartments()

  const setFilter = (patch: Partial<RegisterParams>, replace = false) => setParams({ ...patch, page: 1 }, { replace })
  // The open day lives in state, not the URL: it belongs to one page of results.
  const [drawer, setDrawer] = useState<AttendanceDaily | null>(null)

  const singleDay = params.from === params.to
  const filtersActive =
    !!params.q || !!params.department || !!params.status || !!params.anomaly || !!params.employee ||
    params.from !== defaults.from || params.to !== defaults.to

  const columns = useMemo<ColumnDef<AttendanceDaily>[]>(() => {
    const all: (ColumnDef<AttendanceDaily> | false)[] = [
      !singleDay && {
        id: "date",
        header: t("columns.date"),
        meta: { className: "w-[112px]", skeletonWidth: "w-9" },
        cell: ({ row }) => format(parseISO(row.original.attendanceDate), "EEE dd MMM"),
      },
      {
        id: "code",
        header: t("columns.code"),
        meta: { className: "w-[104px]", skeletonWidth: "w-7" },
        cell: ({ row }) => <span className="font-mono">{row.original.employee.employeeCode}</span>,
      },
      {
        id: "name",
        header: t("columns.name"),
        meta: { skeletonWidth: "w-16" },
        cell: ({ row }) => (
          <button
            type="button"
            className="text-left font-medium text-ink hover:text-brand hover:underline"
            onClick={() => setDrawer(row.original)}
          >
            {row.original.employee.fullName}
          </button>
        ),
      },
      {
        id: "department",
        header: t("columns.department"),
        meta: { skeletonWidth: "w-12" },
        cell: ({ row }) => row.original.department.name,
      },
      {
        id: "shift",
        header: t("columns.shift"),
        meta: { className: "w-[80px]", skeletonWidth: "w-5" },
        cell: ({ row }) => <span title={row.original.shift?.name}>{row.original.shift?.code ?? "—"}</span>,
      },
      {
        id: "status",
        header: t("columns.status"),
        meta: { className: "w-[168px] whitespace-nowrap", skeletonWidth: "w-9" },
        cell: ({ row }) => (
          <span className="inline-flex items-center gap-0.5">
            <StatusPill status={statusFromApi[row.original.status]} showLabel />
            {row.original.lateInMinutes > 0 && <StatusPill status="late" />}
          </span>
        ),
      },
      {
        id: "in",
        header: t("columns.in"),
        meta: { className: "w-[72px] font-mono", skeletonWidth: "w-5" },
        cell: ({ row }) => formatClockOn(row.original.firstInLocal, row.original.attendanceDate) || "—",
      },
      {
        id: "out",
        header: t("columns.out"),
        meta: { className: "w-[80px] font-mono", skeletonWidth: "w-5" },
        cell: ({ row }) => formatClockOn(row.original.lastOutLocal, row.original.attendanceDate) || "—",
      },
      {
        id: "worked",
        header: t("columns.worked"),
        meta: { className: "w-[88px] text-right font-mono", skeletonWidth: "w-6" },
        cell: ({ row }) => formatMinutes(row.original.workedMinutes),
      },
      {
        id: "late",
        header: t("columns.late"),
        meta: { className: "w-[72px] text-right font-mono", skeletonWidth: "w-4" },
        cell: ({ row }) => (row.original.lateInMinutes ? formatMinutes(row.original.lateInMinutes) : "—"),
      },
      {
        id: "early",
        header: t("columns.early"),
        meta: { className: "w-[72px] text-right font-mono", skeletonWidth: "w-4" },
        cell: ({ row }) => (row.original.earlyOutMinutes ? formatMinutes(row.original.earlyOutMinutes) : "—"),
      },
      {
        id: "ot",
        header: t("columns.ot"),
        meta: { className: "w-[80px] text-right font-mono", skeletonWidth: "w-4" },
        cell: ({ row }) => (row.original.otMinutes ? formatMinutes(row.original.otMinutes) : "—"),
      },
      {
        id: "note",
        header: t("columns.note"),
        meta: { className: "min-w-[180px]", skeletonWidth: "w-12" },
        cell: ({ row }) =>
          row.original.hasAnomaly ? (
            <span className="inline-flex items-start gap-0.5 whitespace-normal text-danger">
              <CircleAlertIcon aria-hidden="true" className="mt-0.25 size-1.75 shrink-0" />
              {row.original.anomalyNote ?? t("anomaly")}
            </span>
          ) : row.original.isRegularized ? (
            <span className="text-ink-muted">{t("regularized")}</span>
          ) : null,
      },
    ]
    return all.filter((column): column is ColumnDef<AttendanceDaily> => !!column)
  }, [t, singleDay, setDrawer])

  // eslint-disable-next-line react-hooks/incompatible-library -- TanStack Table memoizes its own row models
  const table = useReactTable({
    data: list.data?.items ?? EMPTY,
    columns,
    getCoreRowModel: getCoreRowModel(),
    getRowId: (row) => row.publicId,
    manualPagination: true,
    pageCount: list.data?.totalPages ?? -1,
    state: { pagination: { pageIndex: params.page - 1, pageSize: params.pageSize } },
  })

  const rangeText = singleDay ? formatDate(params.from) : t("range", { from: formatDate(params.from), to: formatDate(params.to) })
  const emptyMessage = filtersActive && (params.status || params.anomaly || params.q || params.department || params.employee)
    ? t("emptyFiltered")
    : t("empty", { range: rangeText })

  // Below `md` the page scrolls as a whole: a fixed-height card would leave the cards a sliver under the filters.
  return (
    <div className="flex min-h-full flex-col md:h-full">
      <PageHeader
        title={t("title")}
        description={
          list.data ? t("count", { count: list.data.totalCount, range: rangeText }) : rangeText
        }
        actions={
          can(Permissions.Attendance.Process) && (
            <Button asChild variant="outline">
              <Link href={`/attendance/processing?from=${params.from}&to=${params.to > today ? today : params.to}`}>
                <PlayIcon aria-hidden="true" />
                {t("process")}
              </Link>
            </Button>
          )
        }
      />

      <PagePanel>
        <div role="search" aria-label={t("filters.label")} className={panelToolbarClass}>
          <div className="flex items-center gap-0.5">
            <label className="sr-only" htmlFor="register-from">{t("filters.from")}</label>
            <Input
              id="register-from"
              type="date"
              value={params.from}
              max={params.to}
              onChange={(event) => event.target.value && setFilter({ from: event.target.value })}
              className="w-[150px]"
            />
            <span aria-hidden="true" className="text-ink-muted">–</span>
            <label className="sr-only" htmlFor="register-to">{t("filters.to")}</label>
            <Input
              id="register-to"
              type="date"
              value={params.to}
              min={params.from}
              onChange={(event) => event.target.value && setFilter({ to: event.target.value })}
              className="w-[150px]"
            />
          </div>
          <Button
            variant={singleDay && params.from === today ? "secondary" : "ghost"}
            size="sm"
            onClick={() => setFilter({ from: today, to: today })}
          >
            {t("filters.today")}
          </Button>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              const yesterday = format(subDays(parseISO(today), 1), "yyyy-MM-dd")
              setFilter({ from: yesterday, to: yesterday })
            }}
          >
            {t("filters.yesterday")}
          </Button>
          <FilterSelect
            label={t("filters.department")}
            allLabel={t("filters.allDepartments")}
            value={params.department}
            onChange={(department) => setFilter({ department })}
            options={(departments.data ?? []).map((d) => ({ value: d.publicId, label: d.name }))}
          />
          <FilterSelect
            label={t("filters.status")}
            allLabel={t("filters.allStatuses")}
            value={params.status}
            onChange={(status) => setFilter({ status: status as StatusFilter | undefined })}
            options={[...AttendanceStatusNames, "Late" as const].map((status) => ({ value: status, label: tStatusNames(status) }))}
          />
          <Button
            variant={params.anomaly ? "secondary" : "outline"}
            aria-pressed={!!params.anomaly}
            onClick={() => setFilter({ anomaly: params.anomaly ? undefined : "1" })}
          >
            <CircleAlertIcon aria-hidden="true" />
            {t("filters.anomalies")}
          </Button>
          <SearchBox
            value={params.q}
            onChange={(q) => setFilter({ q }, true)}
            label={t("filters.search")}
            placeholder={t("filters.searchPlaceholder")}
          />
          {params.employee && (
            <Button variant="secondary" size="sm" onClick={() => setFilter({ employee: undefined })}>
              {t("filters.oneEmployee", { code: list.data?.items[0]?.employee.employeeCode ?? "…" })}
              <XIcon aria-hidden="true" />
            </Button>
          )}
          {filtersActive && (
            <Button
              variant="ghost"
              onClick={() =>
                setParams({ from: defaults.from, to: defaults.to, department: undefined, employee: undefined, status: undefined, anomaly: undefined, q: "", page: 1 })
              }
            >
              <XIcon aria-hidden="true" />
              {t("filters.clear")}
            </Button>
          )}
          <div className="ml-auto hidden md:block">
            <DensityToggle />
          </div>
        </div>

        <SummaryStrip
          summary={summary.data}
          loading={summary.isPending && rangeValid}
          active={params.status}
          anomalyActive={!!params.anomaly}
          onStatus={(status) => setFilter({ status: params.status === status ? undefined : status })}
          onAnomalies={() => setFilter({ anomaly: params.anomaly ? undefined : "1" })}
        />

        {!rangeValid ? (
          <div className="p-3">
            <FormAlert>
              <p>{t("rangeInvalid", { max: MAX_RANGE_DAYS })}</p>
            </FormAlert>
          </div>
        ) : list.isError && !list.data ? (
          <div className="p-3">
            <FormAlert>
              <p>{errorText(list.error)}</p>
              <Button variant="outline" size="sm" className="mt-1" onClick={() => void list.refetch()}>
                {t("retry")}
              </Button>
            </FormAlert>
          </div>
        ) : (
          <>
            <DataTable
              table={table}
              caption={t("caption", { range: rangeText })}
              isLoading={list.isPending}
              isRefreshing={list.isPlaceholderData}
              skeletonRows={Math.min(params.pageSize, 12)}
              className="hidden min-h-0 flex-1 bg-surface md:block"
              empty={<EmptyState message={emptyMessage} canProcess={can(Permissions.Attendance.Process)} from={params.from} to={params.to} today={today} />}
            />
            <CardList
              rows={list.data?.items}
              loading={list.isPending}
              singleDay={singleDay}
              onOpen={setDrawer}
              empty={<EmptyState message={emptyMessage} canProcess={false} from={params.from} to={params.to} today={today} />}
            />
          </>
        )}

        {list.data && rangeValid && (
          <Pagination
            page={list.data.page}
            pageSize={list.data.pageSize}
            totalCount={list.data.totalCount}
            totalPages={list.data.totalPages}
            pageSizes={REGISTER_PAGE_SIZES}
            onPageChange={(page) => setParams({ page })}
            onPageSizeChange={(pageSize) => setParams({ pageSize, page: 1 })}
          />
        )}
      </PagePanel>

      <DayDrawer
        employeeId={drawer?.employee.publicId}
        date={drawer?.attendanceDate}
        onClose={() => setDrawer(null)}
        ownRecord={!!drawer && drawer.employee.publicId === ownEmployeeId}
        today={today}
      />
    </div>
  )
}

const EMPTY: AttendanceDaily[] = []

function SummaryStrip({
  summary,
  loading,
  active,
  anomalyActive,
  onStatus,
  onAnomalies,
}: {
  summary: AttendanceDailySummary | undefined
  loading: boolean
  active: StatusFilter | undefined
  anomalyActive: boolean
  onStatus: (status: StatusFilter) => void
  onAnomalies: () => void
}) {
  const t = useTranslations("attendance.register.summary")
  const tStatus = useTranslations("status")

  return (
    <div className="flex flex-wrap items-center gap-0.5 border-b border-rule-soft px-2 py-1" aria-label={t("label")} role="group">
      {SUMMARY.map((item) => {
        const style = AttendanceStatuses[item.status]
        const value = summary ? item.count(summary) : null
        return (
          <button
            key={item.filter}
            type="button"
            aria-pressed={active === item.filter}
            onClick={() => onStatus(item.filter)}
            className={cn(
              "inline-flex h-4 items-center gap-0.5 rounded-md border px-0.75 text-13 transition-colors",
              active === item.filter ? cn(style.tint, style.border, "font-semibold text-ink") : "border-transparent hover:bg-surface-muted",
            )}
          >
            <span className={cn("rounded-pill border px-0.25 text-12 font-semibold", style.text, style.tint, style.border)} aria-hidden="true">
              {style.code}
            </span>
            <span className="text-ink-muted">{tStatus(item.status)}</span>
            {loading || value === null ? (
              <Skeleton className="h-1.5 w-2" />
            ) : (
              <span className="font-mono font-semibold text-ink tabular">{value}</span>
            )}
          </button>
        )
      })}
      <button
        type="button"
        aria-pressed={anomalyActive}
        onClick={onAnomalies}
        className={cn(
          "inline-flex h-4 items-center gap-0.5 rounded-md border px-0.75 text-13 transition-colors",
          anomalyActive ? "border-danger/30 bg-danger/5 font-semibold" : "border-transparent hover:bg-surface-muted",
        )}
      >
        <CircleAlertIcon aria-hidden="true" className="size-1.75 text-danger" />
        <span className="text-ink-muted">{t("anomalies")}</span>
        {summary ? <span className="font-mono font-semibold text-ink tabular">{summary.anomalies}</span> : <Skeleton className="h-1.5 w-2" />}
      </button>
      {summary && summary.otMinutes > 0 && (
        <span className="ml-auto text-13 text-ink-muted">
          {t("overtime")} <span className="font-mono font-semibold text-ink tabular">{formatMinutes(summary.otMinutes)}</span>
        </span>
      )}
    </div>
  )
}

/** Below `md`: a card per employee-day instead of a table that can't fit (§4.6). */
function CardList({
  rows,
  loading,
  singleDay,
  onOpen,
  empty,
}: {
  rows: AttendanceDaily[] | undefined
  loading: boolean
  singleDay: boolean
  onOpen: (row: AttendanceDaily) => void
  empty: ReactNode
}) {
  const t = useTranslations("attendance.register")
  if (loading) {
    return (
      <div className="grid gap-1 p-1.5 md:hidden" aria-hidden="true">
        {Array.from({ length: 6 }, (_, index) => (
          <Skeleton key={index} className="h-8 rounded-md" />
        ))}
      </div>
    )
  }
  if (!rows?.length) return <div className="px-2 py-6 text-center md:hidden">{empty}</div>
  return (
    <ul className="grid content-start gap-1 p-1.5 md:hidden">
      {rows.map((row) => (
        <li key={row.publicId}>
          <button
            type="button"
            onClick={() => onOpen(row)}
            className="w-full rounded-md border border-rule-soft bg-surface px-1.5 py-1 text-left hover:border-brand"
          >
            <div className="flex items-center justify-between gap-1">
              <span className="min-w-0 truncate text-14 font-medium">
                {row.employee.fullName} <span className="font-mono text-12 text-ink-muted">{row.employee.employeeCode}</span>
              </span>
              <span className="flex shrink-0 items-center gap-0.5">
                <StatusPill status={statusFromApi[row.status]} />
                {row.lateInMinutes > 0 && <StatusPill status="late" />}
              </span>
            </div>
            <div className="mt-0.5 flex flex-wrap gap-x-1.5 font-mono text-12 text-ink-muted tabular">
              {!singleDay && <span>{format(parseISO(row.attendanceDate), "EEE dd MMM")}</span>}
              <span>
                {formatClockOn(row.firstInLocal, row.attendanceDate) || "—"}–{formatClockOn(row.lastOutLocal, row.attendanceDate) || "—"}
              </span>
              <span>{formatMinutes(row.workedMinutes)}</span>
              {row.otMinutes > 0 && <span>{t("columns.ot")} {formatMinutes(row.otMinutes)}</span>}
            </div>
            {row.hasAnomaly && <p className="mt-0.5 text-12 text-danger">{row.anomalyNote ?? t("anomaly")}</p>}
          </button>
        </li>
      ))}
    </ul>
  )
}

function EmptyState({
  message,
  canProcess,
  from,
  to,
  today,
}: {
  message: string
  canProcess: boolean
  from: string
  to: string
  today: string
}) {
  const t = useTranslations("attendance.register")
  return (
    <div className="flex flex-col items-center gap-1">
      <p className="text-14 text-ink-muted">{message}</p>
      {canProcess && from <= today && (
        <Button asChild variant="outline">
          <Link href={`/attendance/processing?from=${from}&to=${to > today ? today : to}`}>{t("processThese")}</Link>
        </Button>
      )}
    </div>
  )
}
