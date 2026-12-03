"use client"

import { FileSpreadsheetIcon, FileTextIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useEffect, useRef, useSyncExternalStore } from "react"
import { toast } from "sonner"

import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { useErrorText } from "@/lib/api/errors"
import { exportDownloadHref, useExportReport, useReportExport } from "@/lib/api/report-queries"
import type { ReportExport, ReportFormat } from "@/lib/api/report-types"
import { Permissions } from "@/lib/permissions"
import type { ReportId } from "@/lib/schemas/reports"

// Exports (FR-9.7). A report small enough to build in the request downloads at once. A larger one is
// built by a background job: the request returns it queued, and the watcher below, mounted once in the
// shell, polls it from whichever screen the user moves on to and says when the file is ready.

// --- The queued exports being watched, kept for the browser tab (sessionStorage) -----------------------

const STORAGE_KEY = "nw_watched_exports"
const CHANGED = "nw:watched-exports"
const NONE: readonly string[] = []
let cached: { raw: string | null; ids: readonly string[] } = { raw: null, ids: NONE }

function readWatched(): readonly string[] {
  const raw = sessionStorage.getItem(STORAGE_KEY)
  if (raw !== cached.raw) {
    let ids: readonly string[] = NONE
    try {
      const parsed: unknown = raw ? JSON.parse(raw) : []
      if (Array.isArray(parsed)) ids = parsed.filter((id): id is string => typeof id === "string").slice(-20)
    } catch {
      // A damaged entry is simply forgotten.
    }
    cached = { raw, ids }
  }
  return cached.ids
}

function writeWatched(ids: readonly string[]) {
  sessionStorage.setItem(STORAGE_KEY, JSON.stringify(ids))
  window.dispatchEvent(new Event(CHANGED))
}

export function watchExport(id: string) {
  const ids = readWatched()
  if (!ids.includes(id)) writeWatched([...ids, id])
}

function unwatchExport(id: string) {
  writeWatched(readWatched().filter((item) => item !== id))
}

function subscribe(onChange: () => void) {
  window.addEventListener(CHANGED, onChange)
  window.addEventListener("storage", onChange)
  return () => {
    window.removeEventListener(CHANGED, onChange)
    window.removeEventListener("storage", onChange)
  }
}

/** Mounted once in the shell: tells the user when each export they queued is ready, or why it failed. */
export function ExportWatcher() {
  const { can } = useSession()
  const ids = useSyncExternalStore(subscribe, readWatched, () => NONE)
  if (!can(Permissions.Report.Export)) return null
  return ids.map((id) => <WatchedExport key={id} id={id} />)
}

function WatchedExport({ id }: { id: string }) {
  const t = useTranslations("reports.exports")
  const tNames = useTranslations("reports.names")
  const status = useReportExport(id)
  const told = useRef(false)

  useEffect(() => {
    const item = status.data
    if (told.current) return
    if (status.isError) {
      // Gone (another account signed in) or unreachable for good: stop watching quietly.
      if (status.failureCount >= 3) unwatchExport(id)
      return
    }
    if (!item || (item.status !== "Succeeded" && item.status !== "Failed")) return
    told.current = true
    const name = tNames(reportIdOf(item))
    if (item.status === "Succeeded") {
      toast.success(t("readyTitle", { name }), {
        description: t("readyBody", { format: item.format === "Pdf" ? "PDF" : "Excel", rows: item.rowCount }),
        duration: 60_000,
        action: { label: t("download"), onClick: () => window.location.assign(exportDownloadHref(item.id)) },
      })
    } else {
      toast.error(t("failedTitle", { name }), { description: item.failure ?? t("failedBody"), duration: 30_000 })
    }
    unwatchExport(id)
  }, [status.data, status.isError, status.failureCount, id, t, tNames])

  return null
}

/** The report's id in this app (and the string table) from the API's ReportKind name. */
export function reportIdOf(item: Pick<ReportExport, "report">): ReportId {
  const ids: Record<ReportExport["report"], ReportId> = {
    DailyRegister: "daily-register",
    MusterRoll: "muster-roll",
    OvertimeSummary: "overtime-summary",
    LateEarly: "late-early",
    LeaveLedger: "leave-ledger",
    Absenteeism: "absenteeism",
  }
  return ids[item.report]
}

// --- The buttons ------------------------------------------------------------------------------------------

/**
 * "Excel" and "PDF" for a report and its current filters. Hidden without `report.export`. `onQueued`
 * lets a screen show the queued state where the user clicked; the watcher notifies either way.
 */
export function ExportButtons({
  report,
  body,
  disabled,
  onQueued,
  variant = "outline",
}: {
  report: ReportId
  body: Record<string, string | number | undefined>
  disabled?: boolean
  onQueued?: (item: ReportExport) => void
  variant?: "outline" | "default"
}) {
  const t = useTranslations("reports.exports")
  const errorText = useErrorText()
  const { can } = useSession()
  const exporting = useExportReport()

  if (!can(Permissions.Report.Export)) return null

  const run = async (format: ReportFormat) => {
    try {
      const outcome = await exporting.mutateAsync({ id: report, body, format })
      if (outcome.kind === "file") {
        toast.success(t("downloaded", { fileName: outcome.fileName }))
      } else {
        watchExport(outcome.export.id)
        onQueued?.(outcome.export)
        toast(t("queuedTitle"), { description: t("queuedBody", { rows: outcome.export.rowCount }) })
      }
    } catch (error) {
      toast.error(t("failedRequest"), { description: errorText(error) })
    }
  }

  const busy = exporting.isPending ? exporting.variables?.format : undefined
  return (
    <div className="flex flex-wrap items-center gap-1" role="group" aria-label={t("label")}>
      <Button variant={variant} disabled={disabled || exporting.isPending} onClick={() => void run("Excel")}>
        {busy === "Excel" ? <Spinner /> : <FileSpreadsheetIcon aria-hidden="true" />}
        {t("excel")}
      </Button>
      <Button variant={variant} disabled={disabled || exporting.isPending} onClick={() => void run("Pdf")}>
        {busy === "Pdf" ? <Spinner /> : <FileTextIcon aria-hidden="true" />}
        {t("pdf")}
      </Button>
    </div>
  )
}
