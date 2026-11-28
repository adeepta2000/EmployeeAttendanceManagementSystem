"use client"

import { zodResolver } from "@hookform/resolvers/zod"
import { format, parseISO, subDays } from "date-fns"
import { ArrowLeftIcon, CheckCircle2Icon, CircleAlertIcon, LockIcon, PlayIcon, RotateCcwIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useState, type ReactNode } from "react"
import { useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import { EmployeePicker } from "@/components/employees/employee-picker"
import { applyApiErrors } from "@/components/forms/api-errors"
import { CustomField, SelectField, TextField } from "@/components/forms/fields"
import { FormAlert } from "@/components/forms/form-alert"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { useProcessingPreview, useProcessingRun, useProcessingRuns, useStartProcessing } from "@/lib/api/attendance-queries"
import type { ProcessingPreview, ProcessingRun } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { useDepartments } from "@/lib/api/queries"
import { formatInstant } from "@/lib/attendance-format"
import { formatDate, todayInBusinessZone } from "@/lib/dates"
import { Permissions } from "@/lib/permissions"
import { processingFormSchema, toProcessingBody, type ProcessingBody, type ProcessingForm } from "@/lib/schemas/attendance"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

const urlSchema = z.object({
  from: z.iso.date().optional().catch(undefined),
  to: z.iso.date().optional().catch(undefined),
  run: z.guid().optional().catch(undefined),
})

type Step = "select" | "preview" | "run" | "result"

/**
 * Screen 21, Attendance Processing: the four steps of §4.4, because this rewrites payroll data and must build
 * confidence rather than surprise. 1) choose the range and who it covers, 2) a preview that states how many
 * employee-days will be processed and how many skipped, 3) the run with a live progress bar (polling), 4) the
 * result, with a click-through to its anomalies in the register. The running or finished run is in the URL
 * (`?run=`), so a reload picks it up again.
 */
export function AttendanceProcessing() {
  const t = useTranslations("attendance.processing")
  const [params, setParams] = useUrlState(urlSchema)
  const [preview, setPreview] = useState<{ body: ProcessingBody; form: ProcessingForm; result: ProcessingPreview } | null>(null)
  const run = useProcessingRun(params.run)

  const step: Step = params.run
    ? run.data && (run.data.status === "Succeeded" || run.data.status === "Failed")
      ? "result"
      : "run"
    : preview
      ? "preview"
      : "select"

  const restart = () => {
    setPreview(null)
    setParams({ run: undefined })
  }

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader title={t("title")} description={t("description")}>
        <Steps current={step} />
      </PageHeader>
      <PageBody className="grid items-start gap-2 xl:grid-cols-[minmax(0,880px)_minmax(0,1fr)]">
        <div className="rounded-card bg-surface p-3 shadow-card">
          {step === "select" && (
            <SelectStep
              initialFrom={params.from}
              initialTo={params.to}
              lastForm={preview?.form}
              onPreview={(form, body, result) => setPreview({ form, body, result })}
            />
          )}
          {step === "preview" && preview && (
            <PreviewStep
              preview={preview.result}
              form={preview.form}
              body={preview.body}
              onEdit={() => setPreview(null)}
              onStarted={(runId) => setParams({ run: runId })}
            />
          )}
          {step === "run" && <RunStep run={run.data} error={run.error} />}
          {step === "result" && run.data && <ResultStep run={run.data} onAgain={restart} />}
        </div>
        <RecentRuns current={params.run} onOpen={(id) => setParams({ run: id })} />
      </PageBody>
    </div>
  )
}

function Steps({ current }: { current: Step }) {
  const t = useTranslations("attendance.processing.steps")
  const order: Step[] = ["select", "preview", "run", "result"]
  const index = order.indexOf(current)
  return (
    <ol className="flex flex-wrap gap-0.5" aria-label={t("label")}>
      {order.map((step, i) => (
        <li
          key={step}
          aria-current={i === index ? "step" : undefined}
          className={cn(
            "flex h-4 items-center gap-0.75 rounded-pill px-1.25 text-13 font-medium",
            i === index ? "bg-surface text-ink" : i < index ? "text-on-band" : "text-on-band-muted",
          )}
        >
          <span
            className={cn(
              "flex size-2.25 items-center justify-center rounded-full text-12 font-semibold",
              i === index ? "bg-brand text-white" : i < index ? "bg-lime text-lime-ink" : "border border-band-line",
            )}
          >
            {i + 1}
          </span>
          {t(step)}
        </li>
      ))}
    </ol>
  )
}

// --- Step 1 -----------------------------------------------------------------------------------------

function SelectStep({
  initialFrom,
  initialTo,
  lastForm,
  onPreview,
}: {
  initialFrom?: string
  initialTo?: string
  lastForm?: ProcessingForm
  onPreview: (form: ProcessingForm, body: ProcessingBody, result: ProcessingPreview) => void
}) {
  const t = useTranslations("attendance.processing.select")
  const errorText = useErrorText()
  const { can } = useSession()
  const departments = useDepartments()
  const preview = useProcessingPreview()
  const today = todayInBusinessZone()
  const yesterday = format(subDays(parseISO(today), 1), "yyyy-MM-dd")
  const companyWide = can(Permissions.Scope.Company)

  const form = useForm<ProcessingForm>({
    resolver: zodResolver(processingFormSchema),
    defaultValues: lastForm ?? {
      fromDate: initialFrom ?? yesterday,
      toDate: initialTo ?? initialFrom ?? yesterday,
      scope: "everyone",
      departmentId: "",
      employeeId: "",
    },
  })
  const scope = useWatch({ control: form.control, name: "scope" })

  const submit = form.handleSubmit(async (values) => {
    const body = toProcessingBody(values)
    try {
      onPreview(values, body, await preview.mutateAsync(body))
    } catch (error) {
      applyApiErrors(error, form.setError, ["fromDate", "toDate", "departmentId", "employeeId"], {
        "processing.future_dates": "toDate",
        "processing.department_not_found": "departmentId",
        "processing.employee_not_found": "employeeId",
      })
    }
  })

  return (
    <form onSubmit={submit} noValidate className="grid max-w-[640px] gap-2">
      <CardTitle>{t("title")}</CardTitle>
      <p className="-mt-1 text-14 text-ink-muted">{t("body")}</p>
      <div className="grid gap-2 sm:grid-cols-2">
        <TextField control={form.control} name="fromDate" label={t("from")} type="date" required />
        <TextField control={form.control} name="toDate" label={t("to")} type="date" required description={t("rangeHint")} />
      </div>
      <SelectField
        control={form.control}
        name="scope"
        label={t("scope")}
        options={[
          { value: "everyone", label: companyWide ? t("scopes.company") : t("scopes.team") },
          { value: "department", label: t("scopes.department") },
          { value: "employee", label: t("scopes.employee") },
        ]}
      />
      {scope === "department" && (
        <SelectField
          control={form.control}
          name="departmentId"
          label={t("department")}
          required
          placeholder={t("chooseDepartment")}
          options={(departments.data ?? []).map((d) => ({ value: d.publicId, label: d.name }))}
        />
      )}
      {scope === "employee" && (
        <CustomField
          control={form.control}
          name="employeeId"
          label={t("employee")}
          required
          render={(field, control) => (
            <EmployeePicker
              {...control}
              value={String(field.value ?? "")}
              onChange={field.onChange}
              onBlur={field.onBlur}
              placeholder={t("chooseEmployee")}
            />
          )}
        />
      )}
      {preview.isError && !Object.keys(form.formState.errors).length && (
        <FormAlert>
          <p>{errorText(preview.error)}</p>
        </FormAlert>
      )}
      <div>
        <Button type="submit" disabled={preview.isPending}>
          {preview.isPending ? t("previewing") : t("preview")}
        </Button>
      </div>
    </form>
  )
}

// --- Step 2 -----------------------------------------------------------------------------------------

function PreviewStep({
  preview,
  form,
  body,
  onEdit,
  onStarted,
}: {
  preview: ProcessingPreview
  form: ProcessingForm
  body: ProcessingBody
  onEdit: () => void
  onStarted: (runId: string) => void
}) {
  const t = useTranslations("attendance.processing.preview")
  const errorText = useErrorText()
  const start = useStartProcessing()
  const locked = preview.lockedDates.length
  const nothing = preview.employeeDays === 0

  const range =
    preview.fromDate === preview.toDate
      ? formatDate(preview.fromDate)
      : t("range", { from: formatDate(preview.fromDate), to: formatDate(preview.toDate), dates: preview.dateCount })

  return (
    <div className="grid max-w-[720px] gap-2">
      <CardTitle>{t("title")}</CardTitle>
      <p className="font-heading text-24 leading-tight font-semibold text-ink">
        {nothing ? t("nothing") : t("headline", { days: preview.employeeDays, employees: preview.employeeCount })}
      </p>
      <p className="text-14 text-ink-muted">
        {range} · {t(`scope.${form.scope}`)}
      </p>

      <ul className="grid gap-1 text-14">
        <Fact icon={<LockIcon aria-hidden="true" className="size-2" />}>
          {locked === 0 ? t("noLocked") : t("locked", { count: locked })}
        </Fact>
        {preview.outsideEmploymentDays > 0 && <Fact>{t("outsideEmployment", { count: preview.outsideEmploymentDays })}</Fact>}
        <Fact>
          {preview.alreadyProcessed === 0
            ? t("noneProcessed")
            : t("alreadyProcessed", { count: preview.alreadyProcessed })}
        </Fact>
        {preview.includesToday && <Fact>{t("includesToday")}</Fact>}
        <Fact>{t("safe")}</Fact>
      </ul>

      {start.isError && (
        <FormAlert>
          <p>{errorText(start.error)}</p>
        </FormAlert>
      )}

      <div className="flex flex-wrap gap-1">
        <Button variant="outline" onClick={onEdit} disabled={start.isPending}>
          <ArrowLeftIcon aria-hidden="true" />
          {t("back")}
        </Button>
        <Button
          disabled={nothing || start.isPending}
          onClick={async () => {
            const queued = await start.mutateAsync(body).catch(() => null)
            if (queued) onStarted(queued.runId)
          }}
        >
          <PlayIcon aria-hidden="true" />
          {start.isPending ? t("starting") : t("run", { days: preview.employeeDays })}
        </Button>
      </div>
    </div>
  )
}

function Fact({ icon, children }: { icon?: ReactNode; children: ReactNode }) {
  return (
    <li className="flex items-start gap-1 rounded-md bg-surface-muted px-1.5 py-1">
      <span className="mt-0.25 text-ink-muted">{icon ?? <CheckCircle2Icon aria-hidden="true" className="size-2" />}</span>
      <span>{children}</span>
    </li>
  )
}

// --- Step 3 -----------------------------------------------------------------------------------------

function RunStep({ run, error }: { run: ProcessingRun | undefined; error: unknown }) {
  const t = useTranslations("attendance.processing.run")
  const errorText = useErrorText()

  if (error && !run) {
    return (
      <FormAlert>
        <p>{errorText(error)}</p>
      </FormAlert>
    )
  }

  const total = run?.totalDays ?? null
  const done = run?.daysDone ?? 0
  const percent = total ? Math.min(100, Math.round((done / Math.max(total, 1)) * 100)) : 0
  const queued = !run || run.status === "Queued"

  return (
    <div className="grid max-w-[720px] gap-2">
      <CardTitle>{queued ? t("queuedTitle") : t("runningTitle")}</CardTitle>
      <div
        role="progressbar"
        aria-label={t("label")}
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={queued ? undefined : percent}
        aria-valuetext={queued ? t("queued") : t("progress", { done, total: total ?? 0 })}
        className="h-2 overflow-hidden rounded-pill bg-surface-muted"
      >
        <div
          className={cn(
            "h-full rounded-pill bg-brand transition-[width] duration-500 motion-reduce:transition-none",
            queued && "w-1/4 animate-pulse motion-reduce:animate-none",
          )}
          style={queued ? undefined : { width: `${Math.max(percent, 2)}%` }}
        />
      </div>
      <p className="font-mono text-14 tabular" aria-live="polite">
        {queued ? t("queued") : t("progress", { done, total: total ?? 0 })}
        {run && !queued && run.totalEmployees !== null && (
          <span className="text-ink-muted"> · {t("employees", { done: run.employeesDone, total: run.totalEmployees })}</span>
        )}
      </p>
      {run && run.attempts > 1 && <p className="text-13 text-ink-muted">{t("retrying", { attempt: run.attempts })}</p>}
      <p className="text-13 text-ink-muted">{t("leaveOpen")}</p>
    </div>
  )
}

// --- Step 4 -----------------------------------------------------------------------------------------

function ResultStep({ run, onAgain }: { run: ProcessingRun; onAgain: () => void }) {
  const t = useTranslations("attendance.processing.result")

  if (run.status === "Failed") {
    return (
      <div className="grid max-w-[720px] gap-2">
        <CardTitle>{t("failedTitle")}</CardTitle>
        <FormAlert>
          <p>{t("failedBody", { attempts: run.attempts })}</p>
        </FormAlert>
        <div>
          <Button variant="outline" onClick={onAgain}>
            <RotateCcwIcon aria-hidden="true" />
            {t("again")}
          </Button>
        </div>
      </div>
    )
  }

  const changed = run.created + run.updated
  const anomalyHref = registerHref(run, { anomaly: "1" })

  return (
    <div className="grid max-w-[720px] gap-2">
      <CardTitle className="flex items-center gap-1">
        <CheckCircle2Icon aria-hidden="true" className="size-2.5 text-brand" />
        {t("title")}
      </CardTitle>
      <p className="text-14 text-ink-muted">
        {runRange(run, t)} · {t("finished", { time: formatInstant(run.finishedAtUtc) })}
      </p>
      <dl className="grid grid-cols-2 gap-1 sm:grid-cols-4">
        <Tile label={t("processed")} value={run.daysDone} />
        <Tile label={t("changed")} value={changed} hint={t("changedHint", { created: run.created, updated: run.updated })} />
        <Tile label={t("unchanged")} value={run.unchanged} />
        <Tile label={t("anomalies")} value={run.anomalies} warn={run.anomalies > 0} />
      </dl>
      <ul className="grid gap-0.5 text-13 text-ink-muted">
        {run.pending > 0 && <li>{t("pending", { count: run.pending })}</li>}
        {run.removed > 0 && <li>{t("removed", { count: run.removed })}</li>}
      </ul>
      <div className="flex flex-wrap gap-1">
        {run.anomalies > 0 && (
          <Button asChild>
            <Link href={anomalyHref}>
              <CircleAlertIcon aria-hidden="true" />
              {t("viewAnomalies", { count: run.anomalies })}
            </Link>
          </Button>
        )}
        <Button asChild variant="outline">
          <Link href={registerHref(run, {})}>{t("openRegister")}</Link>
        </Button>
        <Button variant="ghost" onClick={onAgain}>
          <RotateCcwIcon aria-hidden="true" />
          {t("again")}
        </Button>
      </div>
    </div>
  )
}

function Tile({ label, value, hint, warn }: { label: string; value: number; hint?: string; warn?: boolean }) {
  return (
    <div className={cn("rounded-md px-1.5 py-1", warn ? "bg-danger/5 ring-1 ring-danger/20" : "bg-surface-muted")}>
      <dt className="text-12 font-medium text-ink-muted">{label}</dt>
      <dd className={cn("font-mono text-24 font-semibold tabular", warn ? "text-danger" : "text-ink")}>{value.toLocaleString("en")}</dd>
      {hint && <dd className="text-12 text-ink-muted">{hint}</dd>}
    </div>
  )
}

/** The register filtered to what the run covered: its dates and its department or single employee. */
function registerHref(run: ProcessingRun, extra: Record<string, string>) {
  const query = new URLSearchParams({ from: run.fromDate, to: run.toDate, ...extra })
  if (run.department) query.set("department", run.department.publicId)
  if (run.employee) query.set("employee", run.employee.publicId)
  return `/attendance/register?${query.toString()}`
}

function runRange(run: ProcessingRun, t: ReturnType<typeof useTranslations>) {
  const dates = run.fromDate === run.toDate ? formatDate(run.fromDate) : `${formatDate(run.fromDate)} – ${formatDate(run.toDate)}`
  const who = run.department
    ? run.department.name
    : run.employee
      ? `${run.employee.fullName} (${run.employee.employeeCode})`
      : run.scope === "Employees"
        ? t("employeesScope", { count: run.requestedEmployeeCount ?? 0 })
        : t("everyoneScope")
  return `${dates} · ${who}`
}

// --- The run log ------------------------------------------------------------------------------------

function RecentRuns({ current, onOpen }: { current?: string; onOpen: (id: string) => void }) {
  const t = useTranslations("attendance.processing.recent")
  const tResult = useTranslations("attendance.processing.result")
  const runs = useProcessingRuns()

  return (
    <section className="rounded-card bg-surface p-2 shadow-card" aria-labelledby="recent-runs">
      <CardTitle id="recent-runs" className="text-16">
        {t("title")}
      </CardTitle>
      {runs.isPending ? (
        <div className="mt-1 grid gap-0.5" aria-hidden="true">
          {Array.from({ length: 3 }, (_, index) => (
            <Skeleton key={index} className="h-6" />
          ))}
        </div>
      ) : !runs.data?.items.length ? (
        <p className="mt-1 text-14 text-ink-muted">{t("empty")}</p>
      ) : (
        <ul className="mt-1 grid gap-0.5">
          {runs.data.items.map((run) => (
            <li key={run.publicId}>
              <button
                type="button"
                onClick={() => onOpen(run.publicId)}
                aria-current={run.publicId === current ? "true" : undefined}
                className={cn(
                  "w-full rounded-md px-1 py-0.75 text-left text-13 hover:bg-surface-muted",
                  run.publicId === current && "bg-brand-soft",
                )}
              >
                <span className="flex items-center justify-between gap-1">
                  <span className="font-medium text-ink">{runRange(run, tResult)}</span>
                  <span className={cn("shrink-0 text-12 font-semibold", run.status === "Failed" ? "text-danger" : "text-ink-muted")}>
                    {t(`status.${run.status}`)}
                  </span>
                </span>
                <span className="mt-0.25 block text-12 text-ink-muted">
                  {formatInstant(run.queuedAtUtc)} · {run.isMine ? t("byYou") : (run.requestedBy?.fullName ?? t("bySystemAccount"))}
                  {run.status === "Succeeded" && ` · ${t("counts", { days: run.daysDone, anomalies: run.anomalies })}`}
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
