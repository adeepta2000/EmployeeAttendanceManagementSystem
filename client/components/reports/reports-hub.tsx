"use client"

import { addMonths, differenceInCalendarDays, format, parseISO } from "date-fns"
import {
  CalendarClockIcon,
  CalendarRangeIcon,
  ChevronLeftIcon,
  ChevronRightIcon,
  ClockAlertIcon,
  DownloadIcon,
  Grid3x3Icon,
  HourglassIcon,
  NotebookTabsIcon,
  TrendingDownIcon,
  XIcon,
  type LucideIcon,
} from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useId, useMemo, useState, type ReactNode } from "react"

import { EmployeePicker } from "@/components/employees/employee-picker"
import { FilterSelect } from "@/components/data-table/filters"
import { FormAlert } from "@/components/forms/form-alert"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { StatusPill } from "@/components/status-pill"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Skeleton } from "@/components/ui/skeleton"
import { Spinner } from "@/components/ui/spinner"
import { AttendanceStatusNames } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { useDepartments } from "@/lib/api/queries"
import { exportDownloadHref, useReport, useReportExports } from "@/lib/api/report-queries"
import {
  LateEarlyKinds,
  type AbsenteeismPoint,
  type AbsenteeismReport,
  type DailyRegisterReport,
  type LateEarlyReport,
  type LeaveLedgerReport,
  type MusterRollReport,
  type OvertimeSummaryLine,
  type OvertimeSummaryReport,
  type ReportExport,
  type ReportPageInfo,
} from "@/lib/api/report-types"
import { formatClockOn, formatInstant, formatMinutes, formatTimeOfDay } from "@/lib/attendance-format"
import { formatMultiplier } from "@/lib/overtime-format"
import { Permissions } from "@/lib/permissions"
import { ReportIds, ReportLimits, reportsParamsSchema, type ReportId, type ReportsParams } from "@/lib/schemas/reports"
import { statusFromApi } from "@/lib/status"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { ExportButtons, reportIdOf } from "./export-controls"

const PREVIEW_PAGE_SIZE = 50

/** Each report: its icon, the parameters it takes and the longest date range the API accepts. */
const CATALOG: Record<ReportId, { icon: LucideIcon; period: "range" | "month" | "year"; maxDays?: number; status?: boolean; kind?: boolean; employee?: boolean }> = {
  "daily-register": { icon: CalendarRangeIcon, period: "range", maxDays: ReportLimits.registerMaxDays, status: true },
  "muster-roll": { icon: Grid3x3Icon, period: "month" },
  "overtime-summary": { icon: HourglassIcon, period: "month" },
  "late-early": { icon: ClockAlertIcon, period: "range", maxDays: ReportLimits.lateEarlyMaxDays, kind: true },
  "leave-ledger": { icon: NotebookTabsIcon, period: "year", employee: true },
  absenteeism: { icon: TrendingDownIcon, period: "range", maxDays: ReportLimits.absenteeismMaxDays },
}

type Filters = Record<string, string | number | undefined>

/** The API's filters for a report from the screen's parameters, without paging (the export takes these). */
function filtersFor(params: ReportsParams): Filters {
  const [year, month] = params.month.split("-").map(Number)
  const departmentId = params.department
  switch (params.report) {
    case "daily-register":
      return { fromDate: params.from, toDate: params.to, departmentId, status: params.status }
    case "muster-roll":
    case "overtime-summary":
      return { year, month, departmentId }
    case "late-early":
      return { fromDate: params.from, toDate: params.to, departmentId, kind: params.kind }
    case "leave-ledger":
      return { year: params.year, employeeId: params.employee, departmentId }
    case "absenteeism":
      return { fromDate: params.from, toDate: params.to, departmentId }
  }
}

/**
 * Screen 37, the Reports Hub (FR-9): pick one of the six reports, set its parameters, read the preview (the
 * API's report itself, a page at a time), then export it to Excel or PDF with the same filters. A small
 * export downloads at once; a large one is queued, shown as such here and announced when it is ready,
 * wherever the user is by then. Every parameter is in the URL (§4.5).
 */
export function ReportsHub() {
  const t = useTranslations("reports.hub")
  const tNames = useTranslations("reports.names")
  const tAbout = useTranslations("reports.about")
  const { can } = useSession()
  const [params, setParams] = useUrlState(reportsParamsSchema)
  const entry = CATALOG[params.report]

  const filters = useMemo(() => filtersFor(params), [params])
  const rangeDays = differenceInCalendarDays(parseISO(params.to), parseISO(params.from)) + 1
  const rangeProblem =
    entry.period !== "range" ? null : rangeDays < 1 ? t("rangeOrder") : rangeDays > entry.maxDays! ? t("rangeTooLong", { max: entry.maxDays! }) : null

  const [queued, setQueued] = useState<ReportExport | null>(null)
  const set = (patch: Partial<ReportsParams>) => {
    setQueued(null)
    setParams({ ...patch, page: 1 })
  }

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader title={t("title")} description={t("description")} />
      <PageBody className="grid flex-1 items-start gap-2 lg:grid-cols-[280px_minmax(0,1fr)]">
        <nav aria-label={t("pick")} className="rounded-card bg-surface p-1 shadow-card lg:sticky lg:top-2">
          <ul className="grid gap-0.25">
            {ReportIds.map((id) => {
              const Icon = CATALOG[id].icon
              const current = id === params.report
              return (
                <li key={id}>
                  <button
                    type="button"
                    aria-current={current ? "page" : undefined}
                    onClick={() => set({ report: id })}
                    className={cn(
                      "flex w-full items-start gap-1 rounded-md px-1 py-1 text-left transition-colors",
                      current ? "bg-brand-soft text-brand" : "text-ink not-aria-[current]:hover:bg-surface-muted",
                    )}
                  >
                    <Icon aria-hidden="true" className={cn("mt-0.25 size-2 shrink-0", current ? "text-brand" : "text-ink-muted")} />
                    <span className="min-w-0">
                      <span className="block text-14 font-semibold">{tNames(id)}</span>
                      <span className="block text-12 text-ink-muted">{tAbout(id)}</span>
                    </span>
                  </button>
                </li>
              )
            })}
          </ul>
        </nav>

        <div className="grid min-w-0 gap-2">
          <section aria-labelledby="report-parameters" className="rounded-card bg-surface p-2 shadow-card">
            <div className="flex flex-wrap items-start justify-between gap-1.5">
              <div className="min-w-0">
                <CardTitle id="report-parameters">{tNames(params.report)}</CardTitle>
                <p className="mt-0.25 text-13 text-ink-muted">{t(`details.${params.report}`)}</p>
              </div>
              <ExportButtons
                report={params.report}
                body={filters}
                disabled={!!rangeProblem}
                onQueued={setQueued}
                variant="default"
              />
            </div>
            <Parameters params={params} onChange={set} problem={rangeProblem} />
            {queued && <QueuedNotice item={queued} onDismiss={() => setQueued(null)} />}
          </section>

          <section aria-labelledby="report-preview" className="min-w-0 overflow-clip rounded-card bg-surface shadow-card">
            <h2 id="report-preview" className="sr-only">{t("preview")}</h2>
            {rangeProblem ? (
              <p className="px-2 py-4 text-14 text-ink-muted">{t("fixParameters")}</p>
            ) : (
              <Preview params={params} filters={filters} onPage={(page) => setParams({ page })} />
            )}
          </section>

          {can(Permissions.Report.Export) && <RecentExports />}
        </div>
      </PageBody>
    </div>
  )
}

// --- Parameters ---------------------------------------------------------------------------------------------

function Parameters({ params, onChange, problem }: { params: ReportsParams; onChange: (patch: Partial<ReportsParams>) => void; problem: string | null }) {
  const t = useTranslations("reports.hub.parameters")
  const tStatusNames = useTranslations("attendance.statusNames")
  const departments = useDepartments()
  const entry = CATALOG[params.report]
  const id = useId()
  const monthDate = parseISO(`${params.month}-01`)

  return (
    <div className="mt-2 grid gap-1">
      <div role="group" aria-label={t("label")} className="flex flex-wrap items-end gap-1.5">
        {entry.period === "range" && (
          <Field label={t("from")} htmlFor={`${id}-from`}>
            <div className="flex items-center gap-0.5">
              <Input
                id={`${id}-from`}
                type="date"
                value={params.from}
                onChange={(event) => event.target.value && onChange({ from: event.target.value })}
                aria-invalid={!!problem || undefined}
                className="w-[150px]"
              />
              <span aria-hidden="true" className="text-ink-muted">–</span>
              <label className="sr-only" htmlFor={`${id}-to`}>{t("to")}</label>
              <Input
                id={`${id}-to`}
                type="date"
                value={params.to}
                onChange={(event) => event.target.value && onChange({ to: event.target.value })}
                aria-invalid={!!problem || undefined}
                aria-describedby={problem ? `${id}-problem` : undefined}
                className="w-[150px]"
              />
            </div>
          </Field>
        )}
        {entry.period === "month" && (
          <Field label={t("month")} htmlFor={`${id}-month`}>
            <div className="flex items-center gap-0.5">
              <Button variant="ghost" size="icon" aria-label={t("previousMonth")} onClick={() => onChange({ month: format(addMonths(monthDate, -1), "yyyy-MM") })}>
                <ChevronLeftIcon aria-hidden="true" />
              </Button>
              <input
                id={`${id}-month`}
                type="month"
                value={params.month}
                onChange={(event) => event.target.value && onChange({ month: event.target.value })}
                className="h-5 w-[168px] rounded-md border border-rule bg-surface px-1 text-14 text-ink focus-visible:outline-2 focus-visible:outline-offset-0 focus-visible:outline-focus"
              />
              <Button variant="ghost" size="icon" aria-label={t("nextMonth")} onClick={() => onChange({ month: format(addMonths(monthDate, 1), "yyyy-MM") })}>
                <ChevronRightIcon aria-hidden="true" />
              </Button>
            </div>
          </Field>
        )}
        {entry.period === "year" && (
          <Field label={t("year")} htmlFor={`${id}-year`}>
            <Input
              id={`${id}-year`}
              type="number"
              min={2000}
              max={2099}
              value={params.year}
              onChange={(event) => {
                const year = Number(event.target.value)
                if (year >= 2000 && year <= 2099) onChange({ year })
              }}
              className="w-[112px] font-mono"
            />
          </Field>
        )}
        <Field label={t("department")}>
          <FilterSelect
            label={t("department")}
            allLabel={t("allDepartments")}
            value={params.department}
            onChange={(department) => onChange({ department })}
            options={(departments.data ?? []).map((d) => ({ value: d.publicId, label: d.name }))}
          />
        </Field>
        {entry.status && (
          <Field label={t("status")}>
            <FilterSelect
              label={t("status")}
              allLabel={t("allStatuses")}
              value={params.status}
              onChange={(status) => onChange({ status: status as ReportsParams["status"] })}
              options={AttendanceStatusNames.map((status) => ({ value: status, label: tStatusNames(status) }))}
            />
          </Field>
        )}
        {entry.kind && (
          <Field label={t("kind")}>
            <div role="radiogroup" aria-label={t("kind")} className="flex h-5 items-center rounded-md border border-rule p-0.25">
              {LateEarlyKinds.map((kind) => (
                <button
                  key={kind}
                  type="button"
                  role="radio"
                  aria-checked={params.kind === kind}
                  onClick={() => onChange({ kind })}
                  className={cn(
                    "h-full rounded-sm px-1 text-13 font-medium transition-colors",
                    params.kind === kind ? "bg-brand text-white" : "text-ink-muted hover:text-ink",
                  )}
                >
                  {t(`kinds.${kind}`)}
                </button>
              ))}
            </div>
          </Field>
        )}
        {entry.employee && (
          <Field label={t("employee")} htmlFor={`${id}-employee`}>
            <div className="flex w-[280px] items-center gap-0.5">
              <EmployeePicker
                id={`${id}-employee`}
                value={params.employee ?? ""}
                onChange={(employee) => onChange({ employee: employee || undefined })}
                placeholder={t("everyone")}
              />
            </div>
          </Field>
        )}
        {params.report === "muster-roll" && (
          <Button asChild variant="ghost" className="self-end">
            <Link href={`/attendance/muster?month=${params.month}${params.department ? `&department=${params.department}` : ""}`}>
              <Grid3x3Icon aria-hidden="true" />
              {t("openGrid")}
            </Link>
          </Button>
        )}
      </div>
      {problem && (
        <p id={`${id}-problem`} role="alert" className="text-13 text-danger">
          {problem}
        </p>
      )}
    </div>
  )
}

function Field({ label, htmlFor, children }: { label: string; htmlFor?: string; children: ReactNode }) {
  return (
    <div className="grid gap-0.5">
      {htmlFor ? (
        <label htmlFor={htmlFor} className="text-12 font-medium text-ink-muted">
          {label}
        </label>
      ) : (
        <span aria-hidden="true" className="text-12 font-medium text-ink-muted">
          {label}
        </span>
      )}
      {children}
    </div>
  )
}

/** Where a large export stands, right where it was asked for; the watcher in the shell announces the end. */
function QueuedNotice({ item, onDismiss }: { item: ReportExport; onDismiss: () => void }) {
  const t = useTranslations("reports.exports")
  const exports = useReportExports()
  const current = exports.data?.items.find((e) => e.id === item.id) ?? item
  const done = current.status === "Succeeded" || current.status === "Failed"
  return (
    <div
      role="status"
      className={cn(
        "mt-2 flex flex-wrap items-center gap-1 rounded-md border px-1.5 py-1 text-14",
        current.status === "Failed" ? "border-danger/30 bg-danger/5" : "border-brand/20 bg-brand-soft",
      )}
    >
      {!done && <Spinner className="text-brand" />}
      <p className="min-w-0 flex-1">
        {current.status === "Succeeded"
          ? t("readyInline", { rows: current.rowCount })
          : current.status === "Failed"
            ? (current.failure ?? t("failedBody"))
            : t("queuedInline", { rows: current.rowCount, format: current.format === "Pdf" ? "PDF" : "Excel" })}
      </p>
      {current.status === "Succeeded" && (
        <Button asChild size="sm">
          <a href={exportDownloadHref(current.id)}>
            <DownloadIcon aria-hidden="true" />
            {t("download")}
          </a>
        </Button>
      )}
      <Button variant="ghost" size="icon-sm" aria-label={t("dismiss")} onClick={onDismiss}>
        <XIcon aria-hidden="true" />
      </Button>
    </div>
  )
}

// --- Preview ------------------------------------------------------------------------------------------------

function Preview({ params, filters, onPage }: { params: ReportsParams; filters: Filters; onPage: (page: number) => void }) {
  const query = useMemo(
    () => (params.report === "absenteeism" ? filters : { ...filters, page: params.page, pageSize: PREVIEW_PAGE_SIZE }),
    [filters, params.page, params.report],
  )
  switch (params.report) {
    case "daily-register":
      return <PreviewFrame<DailyRegisterReport> id="daily-register" query={query} onPage={onPage} render={(r) => <DailyRegisterPreview report={r} />} />
    case "muster-roll":
      return <PreviewFrame<MusterRollReport> id="muster-roll" query={query} onPage={onPage} render={(r) => <MusterPreview report={r} />} />
    case "overtime-summary":
      return <PreviewFrame<OvertimeSummaryReport> id="overtime-summary" query={query} onPage={onPage} render={(r) => <OvertimePreview report={r} />} />
    case "late-early":
      return <PreviewFrame<LateEarlyReport> id="late-early" query={query} onPage={onPage} render={(r) => <LateEarlyPreview report={r} />} />
    case "leave-ledger":
      return <PreviewFrame<LeaveLedgerReport> id="leave-ledger" query={query} onPage={onPage} render={(r) => <LeaveLedgerPreview report={r} />} />
    case "absenteeism":
      return <PreviewFrame<AbsenteeismReport> id="absenteeism" query={query} onPage={onPage} render={(r) => <AbsenteeismPreview report={r} />} />
  }
}

function PreviewFrame<T extends object>({
  id,
  query,
  onPage,
  render,
}: {
  id: ReportId
  query: Filters
  onPage: (page: number) => void
  render: (report: T) => ReactNode
}) {
  const t = useTranslations("reports.hub")
  const errorText = useErrorText()
  const report = useReport<T>(id, query)

  if (report.isPending) {
    return (
      <div className="grid gap-1 p-2" aria-busy="true" aria-label={t("loading")}>
        <Skeleton className="h-4 w-24" />
        {Array.from({ length: 8 }, (_, i) => (
          <Skeleton key={i} className="h-3" />
        ))}
      </div>
    )
  }
  if (report.isError && !report.data) {
    return (
      <div className="p-2">
        <FormAlert>
          <p>{errorText(report.error)}</p>
        </FormAlert>
      </div>
    )
  }

  if (!report.data) return null
  const paging = "paging" in report.data ? (report.data.paging as ReportPageInfo) : undefined
  const totalPages = paging ? Math.max(1, Math.ceil(paging.totalRows / paging.pageSize)) : 1
  return (
    <div className={cn(report.isPlaceholderData && "opacity-60 transition-opacity")} aria-busy={report.isPlaceholderData || undefined}>
      <div className="flex flex-wrap items-center justify-between gap-1 border-b border-rule-soft px-2 py-1">
        <p aria-hidden="true" className="text-13 font-semibold text-ink">{t("preview")}</p>
        {paging && (
          <p className="text-13 text-ink-muted tabular-nums" aria-live="polite">
            {paging.totalRows === 0
              ? t("noRows")
              : t("showing", {
                  from: (paging.page - 1) * paging.pageSize + 1,
                  to: Math.min(paging.page * paging.pageSize, paging.totalRows),
                  total: paging.totalRows,
                })}
          </p>
        )}
      </div>
      {render(report.data)}
      {paging && totalPages > 1 && (
        <div className="flex items-center justify-end gap-1 border-t border-rule-soft px-2 py-1">
          <Button variant="outline" size="sm" disabled={paging.page <= 1} onClick={() => onPage(paging.page - 1)}>
            <ChevronLeftIcon aria-hidden="true" />
            {t("previousPage")}
          </Button>
          <span className="text-13 text-ink-muted tabular-nums">{t("pageOf", { page: paging.page, pages: totalPages })}</span>
          <Button variant="outline" size="sm" disabled={paging.page >= totalPages} onClick={() => onPage(paging.page + 1)}>
            {t("nextPage")}
            <ChevronRightIcon aria-hidden="true" />
          </Button>
        </div>
      )}
    </div>
  )
}

/** A preview table: a plain table with numeric columns right-aligned in tabular figures (§4.2). */
function PreviewTable({ caption, head, children, foot }: { caption: string; head: ReactNode; children: ReactNode; foot?: ReactNode }) {
  return (
    <div className="max-h-[560px] overflow-auto">
      <table className="w-full border-separate border-spacing-0 text-13">
        <caption className="sr-only">{caption}</caption>
        <thead className="sticky top-0 z-10 bg-surface-muted text-left text-12 text-ink-muted [&_th]:border-b [&_th]:border-rule [&_th]:px-1 [&_th]:py-0.75 [&_th]:font-semibold [&_th]:whitespace-nowrap">
          {head}
        </thead>
        <tbody className="[&_td]:border-b [&_td]:border-rule-soft [&_td]:px-1 [&_td]:py-0.75 [&_th]:border-b [&_th]:border-rule-soft [&_th]:px-1 [&_th]:py-0.75 [&_th]:text-left [&_th]:font-medium">
          {children}
        </tbody>
        {foot && (
          <tfoot className="sticky bottom-0 bg-surface-muted font-semibold [&_td]:border-t [&_td]:border-rule [&_td]:px-1 [&_td]:py-0.75 [&_th]:border-t [&_th]:border-rule [&_th]:px-1 [&_th]:py-0.75 [&_th]:text-left">
            {foot}
          </tfoot>
        )}
      </table>
    </div>
  )
}

const num = "text-right font-mono tabular-nums whitespace-nowrap"

function Empty({ colSpan }: { colSpan: number }) {
  const t = useTranslations("reports.hub")
  return (
    <tr>
      <td colSpan={colSpan} className="py-4 text-center text-14 text-ink-muted">
        {t("empty")}
      </td>
    </tr>
  )
}

function EmployeeCells({ employee }: { employee: { employeeCode: string; name: string; department: string } }) {
  return (
    <>
      <td className="font-mono text-12 whitespace-nowrap text-ink-muted">{employee.employeeCode}</td>
      <th scope="row" className="min-w-[160px]">
        <span className="block">{employee.name}</span>
        <span className="block text-12 font-normal text-ink-muted">{employee.department}</span>
      </th>
    </>
  )
}

function Strip({ items }: { items: { label: string; value: string; tone?: "danger" }[] }) {
  return (
    <dl className="flex flex-wrap gap-1 border-b border-rule-soft px-2 py-1">
      {items.map((item) => (
        <div key={item.label} className="min-w-10 rounded-md bg-surface-muted px-1 py-0.5">
          <dt className="text-12 text-ink-muted">{item.label}</dt>
          <dd className={cn("font-mono text-16 font-semibold tabular-nums", item.tone === "danger" && "text-danger")}>{item.value}</dd>
        </div>
      ))}
    </dl>
  )
}

function DailyRegisterPreview({ report }: { report: DailyRegisterReport }) {
  const t = useTranslations("reports.columns")
  const tHub = useTranslations("reports.hub")
  const tNames = useTranslations("reports.names")
  const totals = report.totals
  return (
    <>
      <Strip
        items={[
          { label: t("present"), value: String(totals.present) },
          { label: t("absent"), value: String(totals.absent) },
          { label: t("halfDay"), value: String(totals.halfDay) },
          { label: t("onLeave"), value: String(totals.onLeave) },
          { label: t("lateDays"), value: String(totals.lateDays) },
          { label: t("anomalies"), value: String(totals.anomalies), tone: totals.anomalies ? "danger" : undefined },
          { label: t("worked"), value: formatMinutes(totals.workedMinutes) },
          { label: t("ot"), value: formatMinutes(totals.otMinutes) },
        ]}
      />
      <PreviewTable
        caption={tHub("caption", { name: tNames("daily-register") })}
        head={
          <tr>
            <th scope="col">{t("date")}</th>
            <th scope="col">{t("code")}</th>
            <th scope="col">{t("employee")}</th>
            <th scope="col">{t("shift")}</th>
            <th scope="col">{t("status")}</th>
            <th scope="col">{t("in")}</th>
            <th scope="col">{t("out")}</th>
            <th scope="col" className="text-right">{t("worked")}</th>
            <th scope="col" className="text-right">{t("late")}</th>
            <th scope="col" className="text-right">{t("early")}</th>
            <th scope="col" className="text-right">{t("ot")}</th>
          </tr>
        }
      >
        {report.rows.length === 0 ? (
          <Empty colSpan={11} />
        ) : (
          report.rows.map((row) => (
            <tr key={`${row.date}-${row.employee.employeeId}`}>
              <td className="whitespace-nowrap">{format(parseISO(row.date), "EEE dd MMM")}</td>
              <EmployeeCells employee={row.employee} />
              <td>{row.shiftCode ?? "—"}</td>
              <td>
                <span className="inline-flex items-center gap-0.5">
                  <StatusPill status={statusFromApi[row.status]} showLabel />
                  {row.lateInMinutes > 0 && <StatusPill status="late" />}
                </span>
              </td>
              <td className="font-mono tabular-nums">{formatClockOn(row.firstInLocal, row.date) || "—"}</td>
              <td className="font-mono tabular-nums">{formatClockOn(row.lastOutLocal, row.date) || "—"}</td>
              <td className={num}>{formatMinutes(row.workedMinutes)}</td>
              <td className={num}>{row.lateInMinutes ? formatMinutes(row.lateInMinutes) : "—"}</td>
              <td className={num}>{row.earlyOutMinutes ? formatMinutes(row.earlyOutMinutes) : "—"}</td>
              <td className={num}>{row.otMinutes ? formatMinutes(row.otMinutes) : "—"}</td>
            </tr>
          ))
        )}
      </PreviewTable>
    </>
  )
}

function MusterPreview({ report }: { report: MusterRollReport }) {
  const t = useTranslations("reports.columns")
  const tHub = useTranslations("reports.hub")
  const tNames = useTranslations("reports.names")
  return (
    <PreviewTable
      caption={tHub("caption", { name: tNames("muster-roll") })}
      head={
        <tr>
          <th scope="col">{t("code")}</th>
          <th scope="col">{t("employee")}</th>
          <th scope="col" className="text-right"><abbr title={t("present")} className="no-underline">P</abbr></th>
          <th scope="col" className="text-right"><abbr title={t("lateDays")} className="no-underline">L</abbr></th>
          <th scope="col" className="text-right"><abbr title={t("halfDay")} className="no-underline">HD</abbr></th>
          <th scope="col" className="text-right"><abbr title={t("absent")} className="no-underline">A</abbr></th>
          <th scope="col" className="text-right"><abbr title={t("onLeave")} className="no-underline">LV</abbr></th>
          <th scope="col" className="text-right"><abbr title={t("weeklyOff")} className="no-underline">WO</abbr></th>
          <th scope="col" className="text-right"><abbr title={t("holiday")} className="no-underline">H</abbr></th>
          <th scope="col" className="text-right">{t("notProcessed")}</th>
          <th scope="col" className="text-right">{t("paid")}</th>
          <th scope="col" className="text-right">{t("worked")}</th>
          <th scope="col" className="text-right">{t("ot")}</th>
        </tr>
      }
    >
      {report.rows.length === 0 ? (
        <Empty colSpan={13} />
      ) : (
        report.rows.map((row) => (
          <tr key={row.employee.employeeId}>
            <EmployeeCells employee={row.employee} />
            <td className={num}>{row.totals.present}</td>
            <td className={num}>{row.totals.late}</td>
            <td className={num}>{row.totals.halfDay}</td>
            <td className={cn(num, row.totals.absent > 0 && "font-semibold")}>{row.totals.absent}</td>
            <td className={num}>{row.totals.leave}</td>
            <td className={num}>{row.totals.weeklyOff}</td>
            <td className={num}>{row.totals.holiday}</td>
            <td className={num}>{row.totals.notProcessed}</td>
            <td className={num}>{row.totals.paid}</td>
            <td className={num}>{formatMinutes(row.totals.workedMinutes)}</td>
            <td className={num}>{row.totals.otMinutes ? formatMinutes(row.totals.otMinutes) : "—"}</td>
          </tr>
        ))
      )}
    </PreviewTable>
  )
}

function OvertimePreview({ report }: { report: OvertimeSummaryReport }) {
  const t = useTranslations("reports.columns")
  const tHub = useTranslations("reports.hub")
  const tNames = useTranslations("reports.names")
  const tDay = useTranslations("attendance.day.dayTypes")
  const lineText = (line: OvertimeSummaryLine) =>
    `${tDay(line.dayType)} ${formatMultiplier(line.multiplier)}: ${formatMinutes(line.rawMinutes)} → ${formatMinutes(line.equivalentMinutes)}`
  return (
    <>
      {report.totals.length > 0 && (
        <Strip
          items={report.totals.map((line) => ({
            label: `${tDay(line.dayType)} · ${formatMultiplier(line.multiplier)} · ${t("daysCount", { count: line.days })}`,
            value: `${formatMinutes(line.rawMinutes)} → ${formatMinutes(line.equivalentMinutes)}`,
          }))}
        />
      )}
      <PreviewTable
        caption={tHub("caption", { name: tNames("overtime-summary") })}
        head={
          <tr>
            <th scope="col">{t("code")}</th>
            <th scope="col">{t("employee")}</th>
            <th scope="col">{t("byDayType")}</th>
            <th scope="col" className="text-right">{t("days")}</th>
            <th scope="col" className="text-right">{t("counted")}</th>
            <th scope="col" className="text-right">{t("equivalent")}</th>
            <th scope="col" className="text-right">{t("approved")}</th>
            <th scope="col" className="text-right">{t("payrollReady")}</th>
            <th scope="col" className="text-right">{t("pendingDays")}</th>
            <th scope="col" className="text-right">{t("capHeld")}</th>
          </tr>
        }
      >
        {report.rows.length === 0 ? (
          <Empty colSpan={10} />
        ) : (
          report.rows.map((row) => (
            <tr key={row.employee.employeeId}>
              <EmployeeCells employee={row.employee} />
              <td className="text-12 text-ink-muted">
                {row.lines.map((line) => (
                  <span key={`${line.dayType}-${line.multiplier}`} className="block whitespace-nowrap">
                    {lineText(line)}
                  </span>
                ))}
              </td>
              <td className={num}>{row.days}</td>
              <td className={num}>{formatMinutes(row.rawMinutes)}</td>
              <td className={num}>{formatMinutes(row.equivalentMinutes)}</td>
              <td className={num}>{formatMinutes(row.approvedEquivalentMinutes)}</td>
              <td className={num}>{formatMinutes(row.payrollReadyEquivalentMinutes)}</td>
              <td className={num}>{row.pendingDays}</td>
              <td className={cn(num, row.capHeldDays > 0 && "font-semibold text-danger")}>{row.capHeldDays}</td>
            </tr>
          ))
        )}
      </PreviewTable>
    </>
  )
}

function LateEarlyPreview({ report }: { report: LateEarlyReport }) {
  const t = useTranslations("reports.columns")
  const tHub = useTranslations("reports.hub")
  const tNames = useTranslations("reports.names")
  const totals = report.totals
  return (
    <>
      <Strip
        items={[
          { label: t("employees"), value: String(totals.employees) },
          { label: t("lateDays"), value: String(totals.lateDays) },
          { label: t("lateTime"), value: formatMinutes(totals.lateMinutes) },
          { label: t("earlyDays"), value: String(totals.earlyDays) },
          { label: t("earlyTime"), value: formatMinutes(totals.earlyMinutes) },
        ]}
      />
      <PreviewTable
        caption={tHub("caption", { name: tNames("late-early") })}
        head={
          <tr>
            <th scope="col">{t("date")}</th>
            <th scope="col">{t("code")}</th>
            <th scope="col">{t("employee")}</th>
            <th scope="col">{t("shift")}</th>
            <th scope="col">{t("in")}</th>
            <th scope="col">{t("out")}</th>
            <th scope="col" className="text-right">{t("late")}</th>
            <th scope="col" className="text-right">{t("early")}</th>
          </tr>
        }
      >
        {report.rows.length === 0 ? (
          <Empty colSpan={8} />
        ) : (
          report.rows.map((row) => (
            <tr key={`${row.date}-${row.employee.employeeId}`}>
              <td className="whitespace-nowrap">{format(parseISO(row.date), "EEE dd MMM")}</td>
              <EmployeeCells employee={row.employee} />
              <td className="whitespace-nowrap">
                {row.shiftCode ?? "—"}
                {row.shiftStart && (
                  <span className="ml-0.5 font-mono text-12 text-ink-muted">
                    {formatTimeOfDay(row.shiftStart)}–{formatTimeOfDay(row.shiftEnd)}
                  </span>
                )}
              </td>
              <td className="font-mono tabular-nums">{formatClockOn(row.firstInLocal, row.date) || "—"}</td>
              <td className="font-mono tabular-nums">{formatClockOn(row.lastOutLocal, row.date) || "—"}</td>
              <td className={cn(num, row.lateInMinutes > 0 && "font-semibold text-late")}>{row.lateInMinutes ? formatMinutes(row.lateInMinutes) : "—"}</td>
              <td className={num}>{row.earlyOutMinutes ? formatMinutes(row.earlyOutMinutes) : "—"}</td>
            </tr>
          ))
        )}
      </PreviewTable>
    </>
  )
}

function LeaveLedgerPreview({ report }: { report: LeaveLedgerReport }) {
  const t = useTranslations("reports.columns")
  const tHub = useTranslations("reports.hub")
  const tNames = useTranslations("reports.names")
  const days = (value: number) => value.toLocaleString("en", { maximumFractionDigits: 2 })
  return (
    <PreviewTable
      caption={tHub("caption", { name: tNames("leave-ledger") })}
      head={
        <tr>
          <th scope="col">{t("code")}</th>
          <th scope="col">{t("employee")}</th>
          <th scope="col">{t("leaveType")}</th>
          <th scope="col" className="text-right">{t("granted")}</th>
          <th scope="col" className="text-right">{t("taken")}</th>
          <th scope="col" className="text-right">{t("reserved")}</th>
          <th scope="col" className="text-right">{t("available")}</th>
          <th scope="col" className="text-right">{t("applications")}</th>
        </tr>
      }
    >
      {report.employees.length === 0 ? (
        <Empty colSpan={8} />
      ) : (
        report.employees.flatMap(({ employee, types }) =>
          types.map((type, i) => (
            <tr key={`${employee.employeeId}-${type.leaveTypeId}`}>
              {i === 0 ? (
                <>
                  <td rowSpan={types.length} className="align-top font-mono text-12 text-ink-muted">{employee.employeeCode}</td>
                  <th rowSpan={types.length} scope="rowgroup" className="align-top">
                    <span className="block">{employee.name}</span>
                    <span className="block text-12 font-normal text-ink-muted">{employee.department}</span>
                  </th>
                </>
              ) : null}
              <td>
                <span className="font-mono text-12">{type.code}</span> {type.name}
                {!type.isPaid && <span className="ml-0.5 text-12 text-ink-muted">· {t("unpaid")}</span>}
              </td>
              <td className={num}>{days(type.granted)}</td>
              <td className={num}>{days(type.taken)}</td>
              <td className={num}>{days(type.pending)}</td>
              <td className={cn(num, "font-semibold")}>{days(type.available)}</td>
              <td className={num}>{type.entries.length}</td>
            </tr>
          )),
        )
      )}
    </PreviewTable>
  )
}

function AbsenteeismPreview({ report }: { report: AbsenteeismReport }) {
  const t = useTranslations("reports.columns")
  const tHub = useTranslations("reports.hub")
  const tNames = useTranslations("reports.names")
  const months = report.company
  const worst = Math.max(0.0001, ...report.departments.flatMap((d) => d.months.map((m) => m.rate)))
  return (
    <PreviewTable
      caption={tHub("caption", { name: tNames("absenteeism") })}
      head={
        <tr>
          <th scope="col">{t("department")}</th>
          {months.map((point) => (
            <th key={`${point.year}-${point.month}`} scope="col" className="text-right">
              {format(parseISO(`${point.year}-${String(point.month).padStart(2, "0")}-01`), "MMM yy")}
            </th>
          ))}
          <th scope="col" className="text-right">{t("total")}</th>
        </tr>
      }
      foot={
        months.length > 0 && (
          <tr>
            <th scope="row">{t("company")}</th>
            {months.map((point) => (
              <td key={`${point.year}-${point.month}`} className={num}>{formatRate(point)}</td>
            ))}
            <td className={num} />
          </tr>
        )
      }
    >
      {report.departments.length === 0 ? (
        <Empty colSpan={months.length + 2} />
      ) : (
        report.departments.map((department) => (
          <tr key={department.departmentId}>
            <th scope="row">{department.name}</th>
            {department.months.map((point) => (
              <RateCell key={`${point.year}-${point.month}`} point={point} worst={worst} />
            ))}
            <RateCell point={department.total} worst={worst} />
          </tr>
        ))
      )}
    </PreviewTable>
  )
}

function formatRate(point: AbsenteeismPoint) {
  return point.scheduledDays === 0 ? "—" : `${(point.rate * 100).toFixed(1)}%`
}

/** A department-month's rate, with a small bar scaled to the worst month shown so the eye finds it. */
function RateCell({ point, worst }: { point: AbsenteeismPoint; worst: number }) {
  const t = useTranslations("reports.columns")
  return (
    <td className={num} title={t("absenteeismTitle", { absent: point.absentDays, half: point.halfDays, scheduled: point.scheduledDays })}>
      <span className="inline-flex items-center justify-end gap-0.5">
        {point.scheduledDays > 0 && (
          <span aria-hidden="true" className="h-0.75 rounded-full bg-ink-muted/40" style={{ width: `${Math.round((Math.min(point.rate, worst) / worst) * 32)}px` }} />
        )}
        {formatRate(point)}
      </span>
    </td>
  )
}

// --- Recent exports -----------------------------------------------------------------------------------------

function RecentExports() {
  const t = useTranslations("reports.exports")
  const tNames = useTranslations("reports.names")
  const exports = useReportExports()
  const items = exports.data?.items ?? []
  if (exports.isPending || items.length === 0) return null

  return (
    <section aria-labelledby="recent-exports" className="rounded-card bg-surface p-2 shadow-card">
      <CardTitle id="recent-exports" className="text-16">{t("recent")}</CardTitle>
      <p className="mt-0.25 text-13 text-ink-muted">{t("recentHint")}</p>
      <ul className="mt-1 divide-y divide-rule-soft">
        {items.map((item) => (
          <li key={item.id} className="flex flex-wrap items-center gap-1 py-1 text-14">
            <CalendarClockIcon aria-hidden="true" className="size-2 shrink-0 text-ink-muted" />
            <span className="min-w-0 flex-1">
              <span className="font-medium">{tNames(reportIdOf(item))}</span>
              <span className="text-ink-muted">
                {" · "}
                {item.format === "Pdf" ? "PDF" : "Excel"} · {t("rows", { rows: item.rowCount })} · {formatInstant(item.requestedAtUtc)}
              </span>
              {item.status === "Failed" && <span className="block text-13 text-danger">{item.failure ?? t("failedBody")}</span>}
            </span>
            <ExportStatus item={item} />
          </li>
        ))}
      </ul>
    </section>
  )
}

function ExportStatus({ item }: { item: ReportExport }) {
  const t = useTranslations("reports.exports")
  if (item.status === "Succeeded") {
    return (
      <Button asChild variant="outline" size="sm">
        <a href={exportDownloadHref(item.id)} aria-label={t("downloadFile", { fileName: item.fileName ?? "" })}>
          <DownloadIcon aria-hidden="true" />
          {t("download")}
          {item.fileSizeBytes != null && <span className="text-12 text-ink-muted">{formatSize(item.fileSizeBytes)}</span>}
        </a>
      </Button>
    )
  }
  return (
    <span
      className={cn(
        "inline-flex items-center gap-0.5 rounded-pill border px-0.75 py-0.25 text-12 font-medium",
        item.status === "Failed" ? "border-danger/30 text-danger" : "border-rule text-ink-muted",
      )}
    >
      {item.status !== "Failed" && <Spinner className="size-1.5" />}
      {t(`statuses.${item.status}`)}
    </span>
  )
}

function formatSize(bytes: number) {
  return bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`
}

