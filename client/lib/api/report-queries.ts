"use client"

import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { DailySummaryQuery } from "@/lib/schemas/attendance"
import type { ReportId } from "@/lib/schemas/reports"

import type { AttendanceDailySummary } from "./attendance-types"
import { backend, exportReport } from "./client"
import type { AttendancePeriod, ExportOutcome, MusterRollReport, ReportExport, ReportFormat } from "./report-types"
import type { PagedResult } from "./types"

// Server state for the reports (FR-9), their exports (FR-9.7) and the period lock (FR-10). Locking or
// unlocking a month changes what every attendance screen may do, so it refreshes ["attendance"] too.

type Query = Record<string, string | number | boolean | undefined>

export const reportKeys = {
  all: ["reports"] as const,
  report: (id: ReportId, query: Query) => ["reports", id, query] as const,
  exports: ["report-exports"] as const,
  export: (id: string) => ["report-exports", id] as const,
  periods: (year: number) => ["attendance-periods", year] as const,
  monthSummary: (query: DailySummaryQuery) => ["attendance", "summary", query] as const,
}

/** Any of the six reports, one page of it. */
export function useReport<T>(id: ReportId, query: Query, enabled = true) {
  return useQuery({
    queryKey: reportKeys.report(id, query),
    queryFn: ({ signal }) => backend.get<T>(`reports/${id}`, query, signal),
    // Keep the previous page only while it is the same report: another report's data has another shape,
    // and rendering it with this report's preview crashed the hub when switching reports.
    placeholderData: (previous, previousQuery) => (previousQuery?.queryKey[1] === id ? keepPreviousData(previous) : undefined),
    enabled,
  })
}

export function useMusterRoll(query: { year: number; month: number; departmentId?: string; page: number; pageSize: number }) {
  return useReport<MusterRollReport>("muster-roll", query)
}

/**
 * Exports a report. A small one downloads at once; a large one comes back queued, and is handed to the
 * export watcher (components/reports/export-watcher.tsx), which notifies when it is ready.
 */
export function useExportReport() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body, format }: { id: ReportId; body: Query; format: ReportFormat }) =>
      exportReport<ReportExport>(`reports/${id}/export`, { ...body, format }) as Promise<ExportOutcome>,
    onSuccess: async (outcome) => {
      if (outcome.kind === "queued") await queryClient.invalidateQueries({ queryKey: reportKeys.exports })
    },
  })
}

/** Your recent background exports; polled while one is still being built. */
export function useReportExports(enabled = true) {
  return useQuery({
    queryKey: reportKeys.exports,
    queryFn: ({ signal }) => backend.get<PagedResult<ReportExport>>("report-exports", { pageSize: 8 }, signal),
    enabled,
    refetchInterval: (query) =>
      query.state.data?.items.some((item) => item.status === "Queued" || item.status === "Running") ? 2_000 : false,
  })
}

export function useReportExport(id: string, enabled = true) {
  return useQuery({
    queryKey: reportKeys.export(id),
    queryFn: ({ signal }) => backend.get<ReportExport>(`report-exports/${id}`, undefined, signal),
    enabled,
    refetchInterval: (query) => {
      const status = query.state.data?.status
      return status === "Succeeded" || status === "Failed" ? false : 2_000
    },
    // Keep polling while the user is on another tab: the point is to tell them when it's ready.
    refetchIntervalInBackground: true,
  })
}

/** The BFF path that downloads a finished export (the notification links to the same path). */
export function exportDownloadHref(id: string) {
  return `/api/backend/report-exports/${id}/download`
}

export function usePeriods(year: number) {
  return useQuery({
    queryKey: reportKeys.periods(year),
    queryFn: ({ signal }) => backend.get<AttendancePeriod[]>("attendance-periods", { year }, signal),
    placeholderData: keepPreviousData,
  })
}

export function usePeriodMutations() {
  const queryClient = useQueryClient()
  const refresh = async (period: AttendancePeriod) => {
    queryClient.setQueryData<AttendancePeriod[]>(reportKeys.periods(period.year), (list) =>
      list?.map((item) => (item.month === period.month ? period : item)),
    )
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: reportKeys.periods(period.year) }),
      queryClient.invalidateQueries({ queryKey: ["attendance"] }),
    ])
  }
  return {
    lock: useMutation({
      mutationFn: ({ year, month }: { year: number; month: number }) =>
        backend.post<AttendancePeriod>(`attendance-periods/${year}/${month}/lock`),
      onSuccess: refresh,
    }),
    unlock: useMutation({
      mutationFn: ({ year, month, reason }: { year: number; month: number; reason: string }) =>
        backend.post<AttendancePeriod>(`attendance-periods/${year}/${month}/unlock`, { reason }),
      onSuccess: refresh,
    }),
  }
}

/** A month's processed-attendance counts, to show what locking it would freeze. */
export function useMonthSummary(query: DailySummaryQuery, enabled: boolean) {
  return useQuery({
    queryKey: reportKeys.monthSummary(query),
    queryFn: ({ signal }) => backend.get<AttendanceDailySummary>("attendance/daily/summary", query, signal),
    enabled,
    staleTime: 60_000,
  })
}
