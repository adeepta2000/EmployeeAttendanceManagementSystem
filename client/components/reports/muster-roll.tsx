"use client"

import { getCoreRowModel, useReactTable, type Column, type ColumnDef } from "@tanstack/react-table"
import { useVirtualizer } from "@tanstack/react-virtual"
import { addMonths, eachDayOfInterval, endOfMonth, format, getDay, parseISO } from "date-fns"
import { ChevronLeftIcon, ChevronRightIcon, CircleAlertIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { memo, useCallback, useMemo, useRef, useState, type KeyboardEvent } from "react"

import { DayDrawer } from "@/components/attendance/day-drawer"
import { RegularizationFormDialog } from "@/components/attendance/regularization-dialogs"
import { FilterSelect, SearchBox } from "@/components/data-table/filters"
import { FormAlert } from "@/components/forms/form-alert"
import { PageHeader, PagePanel, panelToolbarClass } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { useErrorText } from "@/lib/api/errors"
import { useDepartments } from "@/lib/api/queries"
import { useMusterRoll } from "@/lib/api/report-queries"
import type { MusterCode, MusterRollRow, MusterRollTotals } from "@/lib/api/report-types"
import { useHolidays } from "@/lib/api/scheduling-queries"
import { todayInBusinessZone } from "@/lib/dates"
import { Permissions } from "@/lib/permissions"
import { ReportLimits, musterParamsSchema } from "@/lib/schemas/reports"
import { AttendanceStatuses, type AttendanceStatus } from "@/lib/status"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { ExportButtons } from "./export-controls"

/** The muster roll's letter codes to the display statuses that colour them (§4.2). */
const CODE_STATUS: Record<MusterCode, AttendanceStatus> = {
  P: "present",
  L: "late",
  HD: "halfDay",
  A: "absent",
  LV: "leave",
  WO: "weeklyOff",
  H: "holiday",
  PN: "pending",
}

/** The totals frozen on the right (§4.4: P A L OT), widened with half days, leave and paid days for payroll. */
const TOTALS = [
  { id: "present", width: 40, value: (t: MusterRollTotals) => String(t.present) },
  { id: "late", width: 40, value: (t: MusterRollTotals) => String(t.late) },
  { id: "halfDay", width: 40, value: (t: MusterRollTotals) => String(t.halfDay) },
  { id: "absent", width: 40, value: (t: MusterRollTotals) => String(t.absent) },
  { id: "leave", width: 40, value: (t: MusterRollTotals) => String(t.leave) },
  { id: "paid", width: 52, value: (t: MusterRollTotals) => formatDays(t.paid) },
  { id: "ot", width: 64, value: (t: MusterRollTotals) => formatHours(t.otMinutes) },
] as const

type TotalId = (typeof TOTALS)[number]["id"]

const EMPLOYEE_WIDTH = 232
const DAY_WIDTH = 36
const ROW_HEIGHT = 41 // 40px row + its 1px rule
const HEADER_HEIGHT = 49

/** What kind of day a whole column is, for its background (§4.4: the week structure at a glance). */
type ColumnKind = "weeklyOff" | "holiday" | null

type CellPoint = { r: number; c: number }

/**
 * Screen 20, the Monthly Muster Roll (FR-9.2, §4.4): employees down the rows, the month's days across, the
 * letter code of each day on its status tint, totals on the right. The employee column and the totals are
 * frozen; the days scroll between them. Rows are virtualized (TanStack Table for the model, TanStack
 * Virtual for the window), so 500 employees × 31 days render only what is on screen.
 *
 * A cell opens the day drawer over the grid, never a new page: the scroll position is the user's place in
 * the work. Arrow keys move between cells (one tab stop for the whole grid), Enter opens the day.
 * Desktop-first; on a phone it is a card per employee with the month's totals (§4.6).
 */
export function MusterRoll() {
  const t = useTranslations("reports.muster")
  const errorText = useErrorText()
  const { can, employeeId: ownEmployeeId } = useSession()
  const [params, setParams] = useUrlState(musterParamsSchema)
  const today = todayInBusinessZone()

  const [year, month] = params.month.split("-").map(Number)
  const report = useMusterRoll({
    year,
    month,
    departmentId: params.department,
    page: params.page,
    pageSize: ReportLimits.maxPageSize,
  })
  const departments = useDepartments()
  const holidays = useHolidays(year)

  const monthDate = parseISO(`${params.month}-01`)
  const monthLabel = format(monthDate, "MMMM yyyy")
  const setMonth = (offset: number) => setParams({ month: format(addMonths(monthDate, offset), "yyyy-MM"), page: 1 })

  const allRows = report.data?.rows ?? EMPTY_ROWS
  const rows = useMemo(() => {
    const term = params.q.trim().toLowerCase()
    if (!term) return allRows
    return allRows.filter(
      (row) => row.employee.employeeCode.toLowerCase().includes(term) || row.employee.name.toLowerCase().includes(term),
    )
  }, [allRows, params.q])

  const dates = useMemo(() => report.data?.dates ?? datesOf(params.month), [report.data?.dates, params.month])
  const columnKinds = useColumnKinds(allRows, dates, holidays.data)

  // The day drawer and the correction form open over the grid; neither touches the URL or the scroll.
  const [drawer, setDrawer] = useState<{ employeeId: string; date: string } | null>(null)
  const [correction, setCorrection] = useState<string | null>(null)
  // The cell the drawer was opened from: focus goes back to it on close, so the keyboard keeps its place.
  const openedFrom = useRef<string | null>(null)
  const openDay = useCallback((row: MusterRollRow, point: CellPoint) => {
    openedFrom.current = `${point.r}:${point.c}`
    setDrawer({ employeeId: row.employee.employeeId, date: dates[point.c] })
  }, [dates, setDrawer])
  const returnFocus = useCallback((event: Event) => {
    const cell = openedFrom.current && document.querySelector<HTMLElement>(`[data-cell="${openedFrom.current}"]`)
    if (!cell) return
    event.preventDefault()
    cell.focus({ preventScroll: true })
  }, [])

  const totalRows = report.data?.paging.totalRows ?? 0
  const description = report.data
    ? t("description", { count: totalRows, month: monthLabel, department: report.data.department ?? t("allDepartments") })
    : monthLabel

  return (
    <div className="flex min-h-full flex-col md:h-full">
      <PageHeader
        title={t("title")}
        description={description}
        actions={
          <ExportButtons
            report="muster-roll"
            body={{ year, month, departmentId: params.department }}
            disabled={!report.data || totalRows === 0}
          />
        }
      />

      <PagePanel>
        <div role="search" aria-label={t("filters.label")} className={panelToolbarClass}>
          <div className="flex items-center gap-0.5">
            <Button variant="ghost" size="icon" aria-label={t("filters.previous")} onClick={() => setMonth(-1)}>
              <ChevronLeftIcon aria-hidden="true" />
            </Button>
            <label className="sr-only" htmlFor="muster-month">{t("filters.month")}</label>
            <input
              id="muster-month"
              type="month"
              value={params.month}
              onChange={(event) => event.target.value && setParams({ month: event.target.value, page: 1 })}
              className="h-5 w-[168px] rounded-md border border-rule bg-surface px-1 text-14 text-ink focus-visible:outline-2 focus-visible:outline-offset-0 focus-visible:outline-focus"
            />
            <Button variant="ghost" size="icon" aria-label={t("filters.next")} onClick={() => setMonth(1)}>
              <ChevronRightIcon aria-hidden="true" />
            </Button>
          </div>
          <FilterSelect
            label={t("filters.department")}
            allLabel={t("filters.allDepartments")}
            value={params.department}
            onChange={(department) => setParams({ department, page: 1 })}
            options={(departments.data ?? []).map((d) => ({ value: d.publicId, label: d.name }))}
          />
          <SearchBox
            value={params.q}
            onChange={(q) => setParams({ q }, { replace: true })}
            label={t("filters.search")}
            placeholder={t("filters.searchPlaceholder")}
          />
          {can(Permissions.Attendance.Process) && (
            <Button asChild variant="ghost" className="ml-auto">
              <Link href={`/attendance/register?from=${dates[0]}&to=${dates.at(-1)! > today ? today : dates.at(-1)}&anomaly=1${params.department ? `&department=${params.department}` : ""}`}>
                <CircleAlertIcon aria-hidden="true" />
                {t("anomalies")}
              </Link>
            </Button>
          )}
        </div>

        {report.isError && !report.data ? (
          <div className="p-3">
            <FormAlert>
              <p>{errorText(report.error)}</p>
              <Button variant="outline" size="sm" className="mt-1" onClick={() => void report.refetch()}>
                {t("retry")}
              </Button>
            </FormAlert>
          </div>
        ) : (
          <>
            <MusterGrid
              rows={rows}
              dates={dates}
              columnKinds={columnKinds}
              holidayNames={holidayNames(holidays.data)}
              today={today}
              loading={report.isPending}
              refreshing={report.isPlaceholderData}
              caption={t("caption", { month: monthLabel })}
              empty={params.q ? t("emptySearch", { q: params.q }) : t("empty", { month: monthLabel })}
              onOpen={openDay}
            />
            <MusterCards
              rows={rows}
              loading={report.isPending}
              empty={params.q ? t("emptySearch", { q: params.q }) : t("empty", { month: monthLabel })}
            />
          </>
        )}

        <div className="flex flex-wrap items-center gap-x-2 gap-y-1 border-t border-rule-soft px-2 py-1.25">
          <Legend />
          {report.data && totalRows > ReportLimits.maxPageSize && (
            <PageSwitcher
              page={report.data.paging.page}
              pageSize={report.data.paging.pageSize}
              total={totalRows}
              onPage={(page) => setParams({ page })}
            />
          )}
        </div>
      </PagePanel>

      <DayDrawer
        employeeId={correction ? undefined : drawer?.employeeId}
        date={correction ? undefined : drawer?.date}
        onClose={() => setDrawer(null)}
        ownRecord={!!drawer && drawer.employeeId === ownEmployeeId}
        today={today}
        onRequestCorrection={setCorrection}
        explainOthers
        onCloseAutoFocus={returnFocus}
      />
      {correction && ownEmployeeId && (
        <RegularizationFormDialog employeeId={ownEmployeeId} date={correction} onClose={() => setCorrection(null)} />
      )}
    </div>
  )
}

const EMPTY_ROWS: MusterRollRow[] = []

/**
 * The API pages the muster roll by at most 500 employees, and the grid takes a whole page at once; past
 * 500 (a large company with no department chosen) the next 500 are a page away.
 */
function PageSwitcher({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (page: number) => void }) {
  const t = useTranslations("reports.muster")
  const pages = Math.ceil(total / pageSize)
  return (
    <nav aria-label={t("pages")} className="ml-auto flex items-center gap-1 text-13 text-ink-muted">
      <span className="tabular-nums" aria-live="polite">
        {t("pageRange", { from: (page - 1) * pageSize + 1, to: Math.min(page * pageSize, total), total })}
      </span>
      <Button variant="outline" size="icon-sm" aria-label={t("previousPage")} disabled={page <= 1} onClick={() => onPage(page - 1)}>
        <ChevronLeftIcon aria-hidden="true" />
      </Button>
      <Button variant="outline" size="icon-sm" aria-label={t("nextPage")} disabled={page >= pages} onClick={() => onPage(page + 1)}>
        <ChevronRightIcon aria-hidden="true" />
      </Button>
    </nav>
  )
}

/** The month's dates, for the header while the report loads. */
function datesOf(month: string): string[] {
  const first = parseISO(`${month}-01`)
  return eachDayOfInterval({ start: first, end: endOfMonth(first) }).map((day) => format(day, "yyyy-MM-dd"))
}

function holidayNames(holidays: { holidayDate: string; name: string; isOptional: boolean }[] | undefined) {
  const names = new Map<string, string>()
  for (const holiday of holidays ?? []) if (!holiday.isOptional) names.set(holiday.holidayDate, holiday.name)
  return names
}

/**
 * Which columns are a weekly off or a holiday for the people shown. Weekly-off patterns and holiday
 * locations differ per employee, so the grid reads it from the cells: a date most of whose processed
 * cells are WO (or H) is that kind. A date with nothing processed yet (later in the month) borrows its
 * weekday's verdict, and a company-wide holiday from the calendar.
 */
function useColumnKinds(
  rows: MusterRollRow[],
  dates: string[],
  holidays: { holidayDate: string; isOptional: boolean; workLocations: unknown[] }[] | undefined,
): ColumnKind[] {
  return useMemo(() => {
    const companyHolidays = new Set(
      (holidays ?? []).filter((h) => !h.isOptional && h.workLocations.length === 0).map((h) => h.holidayDate),
    )
    const weekdayOff = Array.from({ length: 7 }, () => ({ off: 0, coded: 0 }))
    const perDate = dates.map((date, c) => {
      let off = 0
      let holiday = 0
      let coded = 0
      for (const row of rows) {
        const code = row.days[c]
        if (!code || code === "PN") continue
        coded++
        if (code === "WO") off++
        if (code === "H") holiday++
      }
      const weekday = getDay(parseISO(date))
      weekdayOff[weekday].off += off
      weekdayOff[weekday].coded += coded - holiday
      return { off, holiday, coded }
    })
    return dates.map((date, c) => {
      const { off, holiday, coded } = perDate[c]
      if (coded > 0) return holiday * 2 > coded ? "holiday" : off * 2 > coded ? "weeklyOff" : null
      if (companyHolidays.has(date)) return "holiday"
      const weekday = weekdayOff[getDay(parseISO(date))]
      return weekday.coded > 0 && weekday.off * 2 > weekday.coded ? "weeklyOff" : null
    })
  }, [rows, dates, holidays])
}

const KIND_TINT: Record<Exclude<ColumnKind, null>, string> = {
  weeklyOff: "bg-weekly-off/8",
  holiday: "bg-holiday/8",
}

/**
 * The column under the pointer (header) or the keyboard (cell) is highlighted by CSS keyed on a data
 * attribute of the scroll area, so hovering never re-renders a row. One rule per possible day column.
 */
const COLUMN_HIGHLIGHT_CSS = Array.from(
  { length: 31 },
  (_, c) => `[data-hover-col="${c}"] [data-col="${c}"]{box-shadow:inset 0 0 0 999px color-mix(in oklab, var(--brand) 9%, transparent)}`,
).join("")

function MusterGrid({
  rows,
  dates,
  columnKinds,
  holidayNames,
  today,
  loading,
  refreshing,
  caption,
  empty,
  onOpen,
}: {
  rows: MusterRollRow[]
  dates: string[]
  columnKinds: ColumnKind[]
  holidayNames: Map<string, string>
  today: string
  loading: boolean
  refreshing: boolean
  caption: string
  empty: string
  onOpen: (row: MusterRollRow, point: CellPoint) => void
}) {
  const t = useTranslations("reports.muster")
  const tStatus = useTranslations("status")
  const scrollRef = useRef<HTMLDivElement>(null)

  // TanStack Table holds the model: the columns (pinned left and right, with their sizes) and the rows.
  const columns = useMemo<ColumnDef<MusterRollRow>[]>(
    () => [
      { id: "employee", size: EMPLOYEE_WIDTH },
      ...dates.map((_, index): ColumnDef<MusterRollRow> => ({ id: `d${index}`, size: DAY_WIDTH })),
      ...TOTALS.map((total): ColumnDef<MusterRollRow> => ({ id: total.id, size: total.width })),
    ],
    [dates],
  )
  const columnPinning = useMemo(() => ({ left: ["employee"], right: TOTALS.map((total) => total.id as string) }), [])
  // eslint-disable-next-line react-hooks/incompatible-library -- TanStack Table memoizes its own row models
  const table = useReactTable({
    data: rows,
    columns,
    getCoreRowModel: getCoreRowModel(),
    getRowId: (row) => row.employee.employeeId,
    state: { columnPinning },
    enableColumnPinning: true,
  })
  const leafColumns = table.getAllLeafColumns()
  const totalColumns = leafColumns.filter((column) => column.getIsPinned() === "right")
  const totalsWidth = totalColumns.reduce((sum, column) => sum + column.getSize(), 0)
  const tableRows = table.getRowModel().rows

  // TanStack Virtual renders the rows in view (plus overscan); spacer rows keep the scroll height true.
  const virtualizer = useVirtualizer({
    count: tableRows.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => ROW_HEIGHT,
    overscan: 12,
    scrollPaddingStart: HEADER_HEIGHT,
  })
  const items = virtualizer.getVirtualItems()
  const paddingTop = items.length ? items[0].start : 0
  const paddingBottom = items.length ? virtualizer.getTotalSize() - items[items.length - 1].end : 0

  // One tab stop for the whole grid (roving tabindex); arrows move it, scrolling the row into the window.
  const [cursor, setCursor] = useState<CellPoint>({ r: 0, c: 0 })
  const active = { r: Math.min(cursor.r, Math.max(0, tableRows.length - 1)), c: Math.min(cursor.c, dates.length - 1) }

  const focusCell = useCallback(
    (point: CellPoint) => {
      setCursor(point)
      virtualizer.scrollToIndex(point.r, { align: "auto" })
      // The row may only exist after the virtualizer's next render.
      requestAnimationFrame(() =>
        requestAnimationFrame(() => scrollRef.current?.querySelector<HTMLElement>(`[data-cell="${point.r}:${point.c}"]`)?.focus()),
      )
    },
    [virtualizer],
  )

  const onKeyDown = (event: KeyboardEvent<HTMLTableElement>) => {
    const target = event.target as HTMLElement
    if (!target.dataset.cell) return
    const last = { r: tableRows.length - 1, c: dates.length - 1 }
    const page = Math.max(1, Math.floor((scrollRef.current?.clientHeight ?? 400) / ROW_HEIGHT) - 2)
    const moves: Record<string, () => CellPoint> = {
      ArrowRight: () => ({ ...active, c: Math.min(last.c, active.c + 1) }),
      ArrowLeft: () => ({ ...active, c: Math.max(0, active.c - 1) }),
      ArrowDown: () => ({ ...active, r: Math.min(last.r, active.r + 1) }),
      ArrowUp: () => ({ ...active, r: Math.max(0, active.r - 1) }),
      PageDown: () => ({ ...active, r: Math.min(last.r, active.r + page) }),
      PageUp: () => ({ ...active, r: Math.max(0, active.r - page) }),
      Home: () => (event.ctrlKey ? { r: 0, c: 0 } : { ...active, c: 0 }),
      End: () => (event.ctrlKey ? last : { ...active, c: last.c }),
    }
    const move = moves[event.key]
    if (!move) return
    event.preventDefault()
    focusCell(move())
  }

  const highlight = (c: number | null) => {
    const element = scrollRef.current
    if (!element) return
    if (c === null) delete element.dataset.hoverCol
    else element.dataset.hoverCol = String(c)
  }

  const onCellClick = useCallback(
    (row: MusterRollRow, point: CellPoint) => {
      setCursor(point)
      onOpen(row, point)
    },
    [onOpen],
  )

  const totalRightOffset = (column: Column<MusterRollRow>) => column.getAfter("right")
  const dayNames = useMemo(
    () =>
      dates.map((date) => {
        const parsed = parseISO(date)
        return { day: format(parsed, "d"), initial: format(parsed, "EEEEE"), long: format(parsed, "EEEE d MMMM") }
      }),
    [dates],
  )

  return (
    <div
      ref={scrollRef}
      className="relative hidden min-h-0 flex-1 overflow-auto bg-surface md:block"
      style={{ scrollPaddingLeft: EMPLOYEE_WIDTH, scrollPaddingRight: totalsWidth, scrollPaddingTop: HEADER_HEIGHT }}
      onPointerLeave={() => highlight(null)}
    >
      <style>{COLUMN_HIGHLIGHT_CSS}</style>
      <table
        role="grid"
        aria-rowcount={tableRows.length + 1}
        aria-busy={loading || refreshing || undefined}
        onKeyDown={onKeyDown}
        onFocus={(event) => {
          const c = (event.target as HTMLElement).dataset.cell?.split(":")[1]
          if (c !== undefined) highlight(Number(c))
        }}
        className={cn(
          "table-fixed border-separate border-spacing-0 text-13",
          refreshing && "opacity-60 transition-opacity",
        )}
        style={{ width: table.getTotalSize() }}
      >
        <caption className="sr-only">{caption}</caption>
        <colgroup>
          {leafColumns.map((column) => (
            <col key={column.id} style={{ width: column.getSize() }} />
          ))}
        </colgroup>
        <thead className="sticky top-0 z-20">
          <tr aria-rowindex={1}>
            <th
              scope="col"
              className="sticky left-0 z-30 border-r border-b border-rule bg-surface-muted px-1.5 text-left text-12 font-semibold text-ink-muted"
              style={{ height: HEADER_HEIGHT }}
            >
              {t("employee")}
            </th>
            {dayNames.map((name, c) => {
              const kind = columnKinds[c]
              const holiday = holidayNames.get(dates[c])
              const isToday = dates[c] === today
              return (
                <th
                  key={dates[c]}
                  scope="col"
                  data-col={c}
                  onPointerEnter={() => highlight(c)}
                  aria-label={[name.long, kind === "holiday" ? (holiday ?? tStatus("holiday")) : kind === "weeklyOff" ? tStatus("weeklyOff") : null]
                    .filter(Boolean)
                    .join(", ")}
                  title={holiday}
                  className={cn(
                    "border-b border-rule bg-surface-muted p-0 text-center font-normal",
                    isToday && "bg-brand-soft",
                  )}
                >
                  <span aria-hidden="true" className={cn("flex h-full flex-col items-center justify-center leading-tight", kind && KIND_TINT[kind])}>
                    <span className={cn("font-mono text-13 font-semibold", isToday ? "text-brand" : "text-ink")}>{name.day}</span>
                    <span className={cn("text-12", kind ? "font-semibold text-ink" : "text-ink-muted")}>{name.initial}</span>
                  </span>
                </th>
              )
            })}
            {totalColumns.map((column, i) => {
              const id = column.id as TotalId
              return (
                <th
                  key={column.id}
                  scope="col"
                  className={cn(
                    "sticky z-30 border-b border-rule bg-surface-muted px-0.5 text-right text-12 font-semibold text-ink-muted",
                    i === 0 && "border-l",
                  )}
                  style={{ right: totalRightOffset(column) }}
                >
                  <abbr title={t(`totals.${id}`)} className="no-underline">
                    {t(`totalCodes.${id}`)}
                  </abbr>
                </th>
              )
            })}
          </tr>
        </thead>
        <tbody>
          {loading ? (
            <SkeletonRows columns={dates.length} />
          ) : tableRows.length === 0 ? (
            <tr>
              <td colSpan={leafColumns.length} className="px-3 py-6 text-14 text-ink-muted">
                <span className="sticky left-3">{empty}</span>
              </td>
            </tr>
          ) : (
            <>
              {paddingTop > 0 && (
                <tr aria-hidden="true">
                  <td colSpan={leafColumns.length} style={{ height: paddingTop, padding: 0 }} />
                </tr>
              )}
              {items.map((item) => {
                const row = tableRows[item.index].original
                return (
                  <MusterRowView
                    key={row.employee.employeeId}
                    measureRef={virtualizer.measureElement}
                    index={item.index}
                    row={row}
                    dates={dates}
                    columnKinds={columnKinds}
                    totalOffsets={totalColumns.map(totalRightOffset)}
                    activeColumn={active.r === item.index ? active.c : -1}
                    today={today}
                    onCellClick={onCellClick}
                  />
                )
              })}
              {paddingBottom > 0 && (
                <tr aria-hidden="true">
                  <td colSpan={leafColumns.length} style={{ height: paddingBottom, padding: 0 }} />
                </tr>
              )}
            </>
          )}
        </tbody>
      </table>
    </div>
  )
}

const MusterRowView = memo(
  function MusterRowView({
    measureRef,
    index,
    row,
    dates,
    columnKinds,
    totalOffsets,
    activeColumn,
    today,
    onCellClick,
  }: {
    measureRef: (element: HTMLTableRowElement | null) => void
    index: number
    row: MusterRollRow
    dates: string[]
    columnKinds: ColumnKind[]
    totalOffsets: number[]
    activeColumn: number
    today: string
    onCellClick: (row: MusterRollRow, point: CellPoint) => void
  }) {
    const t = useTranslations("reports.muster")
    const tStatus = useTranslations("status")
    const name = row.employee.name

    return (
      <tr ref={measureRef} data-index={index} aria-rowindex={index + 2} className="group/row">
        <th
          scope="row"
          className="sticky left-0 z-10 h-5 border-r border-b border-rule bg-surface px-1.5 text-left font-normal group-hover/row:bg-canvas"
        >
          <span className="flex min-w-0 items-center gap-1">
            <span className="w-7 shrink-0 truncate font-mono text-12 text-ink-muted">{row.employee.employeeCode}</span>
            <span className="min-w-0">
              <span className="block truncate text-13 font-medium text-ink">{name}</span>
              <span className="block truncate text-12 text-ink-muted">{row.employee.department}</span>
            </span>
          </span>
        </th>
        {row.days.map((code, c) => {
          const kind = columnKinds[c]
          const style = code ? AttendanceStatuses[CODE_STATUS[code]] : null
          const label = code ? (code === "L" ? t("presentLate") : tStatus(CODE_STATUS[code])) : t("notProcessed")
          return (
            <td
              key={dates[c]}
              data-col={c}
              className={cn(
                "h-5 border-b border-rule-soft p-0 text-center",
                kind && KIND_TINT[kind],
                dates[c] === today && "bg-brand-soft/50",
              )}
            >
              <button
                type="button"
                data-cell={`${index}:${c}`}
                tabIndex={activeColumn === c ? 0 : -1}
                aria-label={`${name}, ${format(parseISO(dates[c]), "d MMMM")}, ${label}`}
                onClick={() => onCellClick(row, { r: index, c })}
                className="mx-auto flex size-4 items-center justify-center rounded-sm outline-none focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-brand"
              >
                {style ? (
                  <span
                    aria-hidden="true"
                    className={cn(
                      "flex size-4 items-center justify-center rounded-sm border text-12 font-semibold transition-transform hover:scale-110 motion-reduce:transition-none motion-reduce:hover:scale-100",
                      style.tint,
                      style.border,
                      style.text,
                    )}
                  >
                    {code}
                  </span>
                ) : (
                  <span aria-hidden="true" className="text-ink-muted/60 hover:text-ink">
                    ·
                  </span>
                )}
              </button>
            </td>
          )
        })}
        {TOTALS.map((total, i) => (
          <td
            key={total.id}
            className={cn(
              "sticky z-10 h-5 border-b border-rule-soft bg-surface px-0.5 text-right font-mono text-13 text-ink tabular-nums group-hover/row:bg-canvas",
              i === 0 && "border-l border-l-rule",
              (total.id === "absent" && row.totals.absent > 0) && "font-semibold",
            )}
            style={{ right: totalOffsets[i] }}
          >
            {total.value(row.totals)}
          </td>
        ))}
      </tr>
    )
  },
  (a, b) =>
    a.row === b.row &&
    a.index === b.index &&
    a.activeColumn === b.activeColumn &&
    a.dates === b.dates &&
    a.columnKinds === b.columnKinds &&
    a.today === b.today &&
    a.onCellClick === b.onCellClick &&
    a.measureRef === b.measureRef &&
    a.totalOffsets.join() === b.totalOffsets.join(),
)

function SkeletonRows({ columns }: { columns: number }) {
  return Array.from({ length: 12 }, (_, r) => (
    <tr key={r} aria-hidden="true">
      <th className="sticky left-0 z-10 h-5 border-r border-b border-rule bg-surface px-1.5">
        <Skeleton className="h-1.5 w-18" />
      </th>
      {Array.from({ length: columns }, (_, c) => (
        <td key={c} className="h-5 border-b border-rule-soft p-0.25">
          <Skeleton className="mx-auto size-4" />
        </td>
      ))}
      {TOTALS.map((total, i) => (
        <td key={total.id} className={cn("h-5 border-b border-rule-soft px-0.5", i === 0 && "border-l border-l-rule")}>
          <Skeleton className="ml-auto h-1.5 w-2" />
        </td>
      ))}
    </tr>
  ))
}

/** Below `md`: a card per employee with the month's totals; 31 columns don't fit a phone (§4.6). */
function MusterCards({ rows, loading, empty }: { rows: MusterRollRow[]; loading: boolean; empty: string }) {
  const t = useTranslations("reports.muster")
  if (loading) {
    return (
      <div className="grid gap-1 p-2 md:hidden" aria-hidden="true">
        {Array.from({ length: 6 }, (_, i) => (
          <Skeleton key={i} className="h-10" />
        ))}
      </div>
    )
  }
  return (
    <div className="md:hidden">
      <p className="border-b border-rule-soft px-2 py-1 text-13 text-ink-muted">{t("phoneNote")}</p>
      {rows.length === 0 ? (
        <p className="px-2 py-4 text-14 text-ink-muted">{empty}</p>
      ) : (
        <ul className="divide-y divide-rule-soft">
          {rows.map((row) => (
            <li key={row.employee.employeeId} className="px-2 py-1.5">
              <p className="text-14 font-medium text-ink">{row.employee.name}</p>
              <p className="text-12 text-ink-muted">
                <span className="font-mono">{row.employee.employeeCode}</span> · {row.employee.department}
              </p>
              <dl className="mt-1 grid grid-cols-4 gap-0.5 text-center">
                {TOTALS.map((total) => (
                  <div key={total.id} className={cn("rounded-sm bg-surface-muted px-0.5 py-0.5", (total.id === "paid" || total.id === "ot") && "col-span-2")}>
                    <dt className="text-12 text-ink-muted">{t(`totals.${total.id}`)}</dt>
                    <dd className="font-mono text-14 font-semibold tabular-nums">{total.value(row.totals)}</dd>
                  </div>
                ))}
              </dl>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

/** The key to the letter codes, so the grid reads without knowing them by heart (§4.7). */
function Legend() {
  const t = useTranslations("reports.muster")
  const tStatus = useTranslations("status")
  const codes: MusterCode[] = ["P", "L", "HD", "A", "LV", "WO", "H", "PN"]
  return (
    <ul className="flex flex-wrap items-center gap-x-1.5 gap-y-0.5 text-12 text-ink-muted" aria-label={t("legend")}>
      {codes.map((code) => {
        const style = AttendanceStatuses[CODE_STATUS[code]]
        return (
          <li key={code} className="inline-flex items-center gap-0.5">
            <span aria-hidden="true" className={cn("flex h-2.5 min-w-3 items-center justify-center rounded-sm border px-0.25 font-semibold", style.tint, style.border, style.text)}>
              {code}
            </span>
            {code === "L" ? t("presentLate") : tStatus(CODE_STATUS[code])}
          </li>
        )
      })}
      <li className="inline-flex items-center gap-0.5">
        <span aria-hidden="true" className="flex h-2.5 min-w-3 items-center justify-center">·</span>
        {t("notProcessed")}
      </li>
    </ul>
  )
}

/** Paid days with a half shown as ½: 21.5 → 21½. */
function formatDays(days: number): string {
  const whole = Math.floor(days)
  const half = days - whole >= 0.5
  return half ? (whole === 0 ? "½" : `${whole}½`) : String(whole)
}

/** OT as h:mm, the muster roll's compact form (§4.4 shows 6:30). */
function formatHours(minutes: number): string {
  if (minutes <= 0) return "—"
  return `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, "0")}`
}
