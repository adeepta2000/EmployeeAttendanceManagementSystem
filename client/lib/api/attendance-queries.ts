"use client"

import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  DailyListQuery,
  DailySummaryQuery,
  ProcessingBody,
  PunchBody,
  RegularizationListQuery,
} from "@/lib/schemas/attendance"

import type {
  AttendanceDaily,
  AttendanceDailySummary,
  AttendanceDay,
  MyPunchStatus,
  ProcessingPreview,
  ProcessingQueued,
  ProcessingRun,
  Punch,
  Regularization,
} from "./attendance-types"
import { backend } from "./client"
import type { PagedResult } from "./types"

// Server state for punches, processed attendance, processing runs and regularizations. A punch or a decided
// regularization refreshes everything under ["attendance"], so every screen shows what the API now holds.

export const attendanceKeys = {
  all: ["attendance"] as const,
  punchStatus: ["attendance", "punch-status"] as const,
  daily: (query: DailyListQuery) => ["attendance", "daily", query] as const,
  summary: (query: DailySummaryQuery) => ["attendance", "summary", query] as const,
  day: (employeeId: string, date: string) => ["attendance", "day", employeeId, date] as const,
  runs: ["processing-runs"] as const,
  run: (id: string) => ["processing-runs", id] as const,
  regularizations: ["attendance", "regularizations"] as const,
  regularizationList: (query: RegularizationListQuery) => ["attendance", "regularizations", query] as const,
}

export function usePunchStatus() {
  return useQuery({
    queryKey: attendanceKeys.punchStatus,
    queryFn: ({ signal }) => backend.get<MyPunchStatus>("punches/me", undefined, signal),
    // The server's clock anchors the time shown; refetching now and then corrects any drift.
    refetchInterval: 5 * 60_000,
  })
}

export function usePunch() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: PunchBody) => backend.post<Punch>("punches", body),
    onSuccess: async (punch) => {
      // The button flips at once from the punch the API stored, then the status catches up.
      queryClient.setQueryData<MyPunchStatus>(attendanceKeys.punchStatus, (status) =>
        status ? { ...status, openPunch: punch.punchType === "In" ? punch : null, lastPunch: punch } : status,
      )
      await queryClient.invalidateQueries({ queryKey: attendanceKeys.all })
    },
  })
}

export function useAttendanceDaily(query: DailyListQuery, enabled = true) {
  return useQuery({
    queryKey: attendanceKeys.daily(query),
    queryFn: ({ signal }) => backend.get<PagedResult<AttendanceDaily>>("attendance/daily", query, signal),
    placeholderData: keepPreviousData,
    enabled,
  })
}

export function useAttendanceSummary(query: DailySummaryQuery, enabled = true) {
  return useQuery({
    queryKey: attendanceKeys.summary(query),
    queryFn: ({ signal }) => backend.get<AttendanceDailySummary>("attendance/daily/summary", query, signal),
    placeholderData: keepPreviousData,
    enabled,
  })
}

export function useAttendanceDay(employeeId: string | undefined, date: string | undefined) {
  return useQuery({
    queryKey: attendanceKeys.day(employeeId ?? "", date ?? ""),
    queryFn: ({ signal }) => backend.get<AttendanceDay>("attendance/day", { employeeId, date }, signal),
    enabled: !!employeeId && !!date,
  })
}

export function useProcessingPreview() {
  return useMutation({
    mutationFn: (body: ProcessingBody) => backend.post<ProcessingPreview>("attendance/processing/preview", body),
  })
}

export function useStartProcessing() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: ProcessingBody) => backend.post<ProcessingQueued>("attendance/processing", body),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: attendanceKeys.runs }),
  })
}

const ACTIVE_RUN: ReadonlySet<string> = new Set(["Queued", "Running"])

/** Polls a run once a second while it is queued or running (§4.4 step 3), then stops. */
export function useProcessingRun(id: string | undefined) {
  const queryClient = useQueryClient()
  return useQuery({
    queryKey: attendanceKeys.run(id ?? ""),
    queryFn: async ({ signal }) => {
      const run = await backend.get<ProcessingRun>(`attendance/processing/runs/${id}`, undefined, signal)
      if (!ACTIVE_RUN.has(run.status)) {
        // The rows it wrote are now on every attendance screen.
        void queryClient.invalidateQueries({ queryKey: attendanceKeys.all })
        void queryClient.invalidateQueries({ queryKey: attendanceKeys.runs, exact: true })
      }
      return run
    },
    enabled: !!id,
    refetchInterval: (query) => (query.state.data && !ACTIVE_RUN.has(query.state.data.status) ? false : 1000),
  })
}

export function useProcessingRuns() {
  return useQuery({
    queryKey: attendanceKeys.runs,
    queryFn: ({ signal }) => backend.get<PagedResult<ProcessingRun>>("attendance/processing/runs", { pageSize: 8 }, signal),
  })
}

export function useRegularizations(query: RegularizationListQuery, enabled = true) {
  return useQuery({
    queryKey: attendanceKeys.regularizationList(query),
    queryFn: ({ signal }) => backend.get<PagedResult<Regularization>>("regularizations", query, signal),
    placeholderData: keepPreviousData,
    enabled,
  })
}

type RaiseBody = { attendanceDate: string; requestedInLocal: string | null; requestedOutLocal: string | null; reason: string }

export function useRegularizationMutations() {
  const queryClient = useQueryClient()
  const invalidate = () => queryClient.invalidateQueries({ queryKey: attendanceKeys.all })

  const raise = useMutation({
    mutationFn: (body: RaiseBody) => backend.post<Regularization>("regularizations", body),
    onSuccess: invalidate,
  })

  const update = useMutation({
    mutationFn: ({ id, body }: { id: string; body: Omit<RaiseBody, "attendanceDate"> }) =>
      backend.put<Regularization>(`regularizations/${id}`, body),
    onSuccess: invalidate,
  })

  const cancel = useMutation({
    mutationFn: (id: string) => backend.post<Regularization>(`regularizations/${id}/cancel`),
    onSuccess: invalidate,
  })

  const approve = useMutation({
    mutationFn: ({ id, comment }: { id: string; comment: string | null }) =>
      backend.post<Regularization>(`regularizations/${id}/approve`, { comment }),
    onSuccess: invalidate,
  })

  const reject = useMutation({
    mutationFn: ({ id, comment }: { id: string; comment: string }) =>
      backend.post<Regularization>(`regularizations/${id}/reject`, { comment }),
    onSuccess: invalidate,
  })

  return { raise, update, cancel, approve, reject }
}
