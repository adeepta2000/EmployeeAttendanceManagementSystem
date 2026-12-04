"use client"

import { CheckCircle2Icon, FileUpIcon, PlayIcon, RotateCcwIcon, UploadIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useId, useRef, useState, type DragEvent } from "react"

import { FormAlert, FormNotice } from "@/components/forms/form-alert"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { usePunchImport } from "@/lib/api/admin-queries"
import type { PunchImportResult } from "@/lib/api/admin-types"
import { useErrorText } from "@/lib/api/errors"
import { formatClock } from "@/lib/attendance-format"
import { formatDate } from "@/lib/dates"
import { Permissions } from "@/lib/permissions"
import { PUNCH_IMPORT_MAX_BYTES, PUNCH_IMPORT_TYPES } from "@/lib/schemas/admin"
import { cn } from "@/lib/utils"

type Step = "choose" | "preview" | "done"

/** PunchImportResult.PreviewRows: the dry run lists at most this many rows. */
const PREVIEW_ROWS = 100

const cardClass = "rounded-card bg-surface p-3 shadow-card"

/** The browser leaves the type blank for some files; the BFF checks it, so name the obvious one. */
function withType(file: File): File {
  if (file.type) return file
  const extension = file.name.slice(file.name.lastIndexOf(".")).toLowerCase()
  const type = extension === ".json" ? "application/json" : extension === ".csv" ? "text/csv" : ""
  return type ? new File([file], file.name, { type }) : file
}

/** Checks the file in the browser first, with the BFF's own rule, so a wrong file is refused before it uploads. */
function fileProblem(file: File): "type" | "size" | "empty" | null {
  const extension = file.name.includes(".") ? file.name.slice(file.name.lastIndexOf(".")).toLowerCase() : ""
  if (!PUNCH_IMPORT_TYPES[extension]) return "type"
  if (file.size === 0) return "empty"
  if (file.size > PUNCH_IMPORT_MAX_BYTES) return "size"
  return null
}

/**
 * Screen 34, Punch Import (FR-3.3): the same preview-before-commit pattern as processing (§4.4). 1) choose a
 * device export (.csv or .json), 2) the API reads it without saving anything and shows what would import, what is
 * already there and every row it refuses, 3) importing sends the same file again and saves it, 4) the result
 * links on to processing for the dates it covered. Raw punches are never changed afterwards (BR-10), which is
 * why nothing is saved until the preview has been seen.
 */
export function PunchImport() {
  const t = useTranslations("punchImport")
  const errorText = useErrorText()
  const { can } = useSession()
  const run = usePunchImport()
  const inputRef = useRef<HTMLInputElement>(null)
  const inputId = useId()
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const [preview, setPreview] = useState<PunchImportResult | null>(null)
  const [result, setResult] = useState<PunchImportResult | null>(null)
  const [dragging, setDragging] = useState(false)
  const step: Step = result ? "done" : preview ? "preview" : "choose"

  const choose = (chosen: File | undefined) => {
    run.reset()
    setPreview(null)
    setResult(null)
    if (!chosen) return
    const issue = fileProblem(chosen)
    setProblem(issue ? t(`problems.${issue}`) : null)
    setFile(issue ? null : withType(chosen))
  }

  const check = async () => {
    if (!file) return
    try {
      setPreview(await run.mutateAsync({ file, dryRun: true }))
    } catch {
      // Shown below.
    }
  }

  const commit = async () => {
    if (!file) return
    try {
      setResult(await run.mutateAsync({ file, dryRun: false }))
    } catch {
      // Shown below.
    }
  }

  const restart = () => {
    run.reset()
    setFile(null)
    setPreview(null)
    setResult(null)
    setProblem(null)
    if (inputRef.current) inputRef.current.value = ""
  }

  const onDrop = (event: DragEvent) => {
    event.preventDefault()
    setDragging(false)
    choose(event.dataTransfer.files[0])
  }

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader title={t("title")} description={t("description")} />
      <PageBody className="grid max-w-[1200px] gap-2">
        <ol className="flex flex-wrap gap-1 text-13" aria-label={t("steps.label")}>
          {(["choose", "preview", "done"] as const).map((s, i) => (
            <li
              key={s}
              aria-current={step === s ? "step" : undefined}
              className={cn(
                "flex items-center gap-0.5 rounded-full px-1.25 py-0.5 shadow-card",
                step === s ? "bg-brand font-semibold text-on-band" : "bg-surface text-ink-muted",
              )}
            >
              <span className="tabular-nums">{i + 1}.</span> {t(`steps.${s}`)}
            </li>
          ))}
        </ol>

        {step === "choose" && (
          <section className={cardClass} aria-labelledby="import-choose">
            <CardTitle id="import-choose">{t("choose.title")}</CardTitle>
            <p className="mt-0.5 text-13 text-ink-muted">{t("choose.intro")}</p>
            <label
              htmlFor={inputId}
              onDragOver={(event) => {
                event.preventDefault()
                setDragging(true)
              }}
              onDragLeave={() => setDragging(false)}
              onDrop={onDrop}
              className={cn(
                "mt-2 flex cursor-pointer flex-col items-center gap-1 rounded-lg border-2 border-dashed px-2 py-4 text-center transition-colors",
                dragging ? "border-brand bg-brand-soft" : "border-rule hover:border-brand hover:bg-surface-muted",
              )}
            >
              <FileUpIcon aria-hidden="true" className="size-4 text-brand" />
              <span className="text-14 font-medium text-ink">{file ? file.name : t("choose.drop")}</span>
              <span className="text-12 text-ink-muted">
                {file ? t("choose.size", { size: (file.size / 1024).toFixed(1) }) : t("choose.limits")}
              </span>
              <input
                ref={inputRef}
                id={inputId}
                type="file"
                accept=".csv,.json,text/csv,application/json"
                className="sr-only"
                onChange={(event) => choose(event.target.files?.[0])}
              />
            </label>
            {problem && (
              <FormAlert className="mt-1.5">
                <p>{problem}</p>
              </FormAlert>
            )}
            {run.isError && (
              <FormAlert className="mt-1.5">
                <p>{errorText(run.error)}</p>
              </FormAlert>
            )}
            <div className="mt-2 flex flex-wrap items-center gap-1">
              <Button onClick={check} disabled={!file || run.isPending}>
                <UploadIcon aria-hidden="true" />
                {run.isPending ? t("choose.checking") : t("choose.check")}
              </Button>
              <p className="text-13 text-ink-muted">{t("choose.nothingSaved")}</p>
            </div>
            <details className="mt-2 text-13">
              <summary className="cursor-pointer font-medium text-ink">{t("format.title")}</summary>
              <div className="mt-1 grid gap-1 text-ink-muted">
                <p>{t("format.columns")}</p>
                <pre className="overflow-x-auto rounded-md bg-surface-muted p-1 font-mono text-12 text-ink">
                  {"EmployeeCode,PunchTime,PunchType,DeviceId,ExternalRef\nNW-0042,2026-11-25 08:52,In,GATE-1,100231\nNW-0042,2026-11-25 18:07,Out,GATE-1,100298"}
                </pre>
                <p>{t("format.time")}</p>
              </div>
            </details>
          </section>
        )}

        {step === "preview" && preview && file && (
          <PreviewStep
            fileName={file.name}
            preview={preview}
            pending={run.isPending}
            error={run.isError ? errorText(run.error) : null}
            onCommit={commit}
            onRestart={restart}
          />
        )}

        {step === "done" && result && (
          <section className={cardClass} aria-labelledby="import-done" role="status">
            <div className="flex items-start gap-1">
              <CheckCircle2Icon aria-hidden="true" className="mt-0.5 size-3 shrink-0 text-brand" />
              <div>
                <CardTitle id="import-done">{t("done.title", { count: result.imported })}</CardTitle>
                <p className="mt-0.5 text-14 text-ink-muted">
                  {result.fromDate && result.toDate
                    ? t("done.summary", {
                        employees: result.employees,
                        from: formatDate(result.fromDate),
                        to: formatDate(result.toDate),
                        duplicates: result.duplicates,
                        failed: result.failed,
                      })
                    : t("done.nothing", { duplicates: result.duplicates, failed: result.failed })}
                </p>
                {result.imported > 0 && <p className="mt-1 text-13 text-ink-muted">{t("done.recalculation")}</p>}
              </div>
            </div>
            {result.errors.length > 0 && <ErrorTable errors={result.errors} className="mt-2" />}
            <div className="mt-2 flex flex-wrap gap-1">
              {result.fromDate && result.toDate && can(Permissions.Attendance.Process) && (
                <Button asChild>
                  <Link href={`/attendance/processing?from=${result.fromDate}&to=${result.toDate}`}>
                    <PlayIcon aria-hidden="true" />
                    {t("done.process")}
                  </Link>
                </Button>
              )}
              {result.fromDate && result.toDate && can(Permissions.Report.View) && (
                <Button variant="outline" asChild>
                  <Link href={`/attendance/register?from=${result.fromDate}&to=${result.toDate}`}>{t("done.register")}</Link>
                </Button>
              )}
              <Button variant="outline" onClick={restart}>
                <RotateCcwIcon aria-hidden="true" />
                {t("done.another")}
              </Button>
            </div>
          </section>
        )}
      </PageBody>
    </div>
  )
}

function PreviewStep({
  fileName,
  preview,
  pending,
  error,
  onCommit,
  onRestart,
}: {
  fileName: string
  preview: PunchImportResult
  pending: boolean
  error: string | null
  onCommit: () => void
  onRestart: () => void
}) {
  const t = useTranslations("punchImport.preview")
  const importable = preview.imported
  const rows = preview.preview ?? []

  return (
    <section className="grid gap-2 rounded-card bg-surface p-3 shadow-card" aria-labelledby="import-preview">
      <div>
        <CardTitle id="import-preview">{t("title", { file: fileName })}</CardTitle>
        <p className="mt-0.5 text-14 text-ink-muted">
          {importable > 0 && preview.fromDate && preview.toDate
            ? t("summary", { count: importable, employees: preview.employees, from: formatDate(preview.fromDate), to: formatDate(preview.toDate) })
            : t("nothingToImport")}
        </p>
      </div>

      <dl className="grid grid-cols-2 gap-1 sm:grid-cols-4">
        {(
          [
            ["rows", preview.totalRows],
            ["importable", preview.imported],
            ["duplicates", preview.duplicates],
            ["failed", preview.failed],
          ] as const
        ).map(([key, value]) => (
          <div key={key} className={cn("rounded-lg bg-surface-muted px-1.5 py-1", key === "failed" && value > 0 && "bg-danger/10")}>
            <dt className="text-12 text-ink-muted">{t(`tiles.${key}`)}</dt>
            <dd className={cn("font-heading text-24 font-semibold tabular-nums", key === "failed" && value > 0 ? "text-danger" : "text-ink")}>{value}</dd>
          </div>
        ))}
      </dl>

      {preview.duplicates > 0 && <FormNotice>{t("duplicatesNote", { count: preview.duplicates })}</FormNotice>}

      {preview.errors.length > 0 && <ErrorTable errors={preview.errors} />}

      {rows.length > 0 && (
        <div>
          <h3 className="mb-0.5 text-14 font-semibold text-ink">
            {rows.length >= PREVIEW_ROWS ? t("firstRows", { count: rows.length }) : t("rows")}
          </h3>
          <div className="max-h-[320px] overflow-auto rounded-md border border-rule-soft">
            <table className="w-full text-13">
              <caption className="sr-only">{t("rowsCaption")}</caption>
              <thead className="sticky top-0 bg-surface-muted">
                <tr className="text-left text-12 text-ink-muted">
                  <th scope="col" className="px-1 py-0.5 font-medium">{t("columns.row")}</th>
                  <th scope="col" className="px-1 py-0.5 font-medium">{t("columns.employee")}</th>
                  <th scope="col" className="px-1 py-0.5 font-medium">{t("columns.date")}</th>
                  <th scope="col" className="px-1 py-0.5 font-medium">{t("columns.time")}</th>
                  <th scope="col" className="px-1 py-0.5 font-medium">{t("columns.type")}</th>
                  <th scope="col" className="px-1 py-0.5 font-medium">{t("columns.device")}</th>
                  <th scope="col" className="px-1 py-0.5 font-medium">{t("columns.outcome")}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <tr key={row.rowNumber} className={cn("border-t border-rule-soft", row.isDuplicate && "text-ink-muted")}>
                    <td className="px-1 py-0.5 tabular-nums">{row.rowNumber}</td>
                    <th scope="row" className="px-1 py-0.5 text-left font-normal">
                      {row.employeeName} <span className="font-mono text-12 text-ink-muted">{row.employeeCode}</span>
                    </th>
                    <td className="px-1 py-0.5 tabular-nums">{formatDate(row.punchTimeLocal.slice(0, 10))}</td>
                    <td className="px-1 py-0.5 font-mono">{formatClock(row.punchTimeLocal)}</td>
                    <td className="px-1 py-0.5">{t(`types.${row.punchType}`)}</td>
                    <td className="px-1 py-0.5 font-mono text-12">{row.deviceId ?? "—"}</td>
                    <td className="px-1 py-0.5">{row.isDuplicate ? t("skip") : t("import")}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {error && (
        <FormAlert>
          <p>{error}</p>
        </FormAlert>
      )}

      <div className="flex flex-wrap items-center gap-1">
        <Button onClick={onCommit} disabled={importable === 0 || pending}>
          <UploadIcon aria-hidden="true" />
          {pending ? t("importing") : t("commit", { count: importable })}
        </Button>
        <Button variant="outline" onClick={onRestart} disabled={pending}>
          {t("another")}
        </Button>
        <p className="text-13 text-ink-muted">{t("permanent")}</p>
      </div>
    </section>
  )
}

function ErrorTable({ errors, className }: { errors: PunchImportResult["errors"]; className?: string }) {
  const t = useTranslations("punchImport.errors")
  return (
    <div className={className}>
      <h3 className="mb-0.5 text-14 font-semibold text-danger">{t("title", { count: errors.length })}</h3>
      <div className="max-h-[240px] overflow-auto rounded-md border border-danger/30">
        <table className="w-full text-13">
          <caption className="sr-only">{t("caption")}</caption>
          <thead className="sticky top-0 bg-surface-muted">
            <tr className="text-left text-12 text-ink-muted">
              <th scope="col" className="px-1 py-0.5 font-medium">{t("row")}</th>
              <th scope="col" className="px-1 py-0.5 font-medium">{t("employee")}</th>
              <th scope="col" className="px-1 py-0.5 font-medium">{t("column")}</th>
              <th scope="col" className="px-1 py-0.5 font-medium">{t("message")}</th>
            </tr>
          </thead>
          <tbody>
            {errors.map((error, i) => (
              <tr key={`${error.rowNumber}-${i}`} className="border-t border-rule-soft align-top">
                <th scope="row" className="px-1 py-0.5 text-left font-normal tabular-nums">
                  {error.rowNumber}
                </th>
                <td className="px-1 py-0.5 font-mono text-12">{error.employeeCode ?? "—"}</td>
                <td className="px-1 py-0.5">{error.column ?? "—"}</td>
                <td className="px-1 py-0.5">{error.message}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}
