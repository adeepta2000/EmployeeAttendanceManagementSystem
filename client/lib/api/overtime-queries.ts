"use client"

import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { OvertimeAuthorizationListQuery, OvertimeRecordListQuery, RaiseOvertimeAuthorizationsOutput } from "@/lib/schemas/overtime"

import { attendanceKeys } from "./attendance-queries"
import { backend } from "./client"
import type { EffectiveOvertimeRule, OvertimeAuthorization, OvertimeRecord } from "./overtime-types"
import type { PagedResult } from "./types"

// Server state of the overtime module. Any decision refreshes everything under ["overtime"] (records,
// authorizations, inbox counts); an authorization also refreshes the attendance screens, because one for today
// recalculates the day.

export const overtimeKeys = {
  all: ["overtime"] as const,
  records: (query: OvertimeRecordListQuery) => ["overtime", "records", query] as const,
  authorizations: (query: OvertimeAuthorizationListQuery) => ["overtime", "authorizations", query] as const,
  effectiveRules: (departmentId: string | undefined, date: string) => ["overtime", "effective-rules", departmentId ?? "", date] as const,
}

export function useOvertimeRecords(
  query: OvertimeRecordListQuery,
  options: { enabled?: boolean; refetchInterval?: number; keepPrevious?: boolean } = {},
) {
  return useQuery({
    queryKey: overtimeKeys.records(query),
    queryFn: ({ signal }) => backend.get<PagedResult<OvertimeRecord>>("overtime-records", query, signal),
    placeholderData: options.keepPrevious === false ? undefined : keepPreviousData,
    enabled: options.enabled ?? true,
    refetchInterval: options.refetchInterval,
  })
}

export function useOvertimeAuthorizations(query: OvertimeAuthorizationListQuery, enabled = true) {
  return useQuery({
    queryKey: overtimeKeys.authorizations(query),
    queryFn: ({ signal }) => backend.get<PagedResult<OvertimeAuthorization>>("overtime-authorizations", query, signal),
    placeholderData: keepPreviousData,
    enabled,
  })
}

/** The rule per day type that processing uses for a department on a date (the company default without one). */
export function useEffectiveOvertimeRules(departmentId: string | undefined, date: string, enabled = true) {
  return useQuery({
    queryKey: overtimeKeys.effectiveRules(departmentId, date),
    queryFn: ({ signal }) => backend.get<EffectiveOvertimeRule[]>("overtime-rules/effective", { departmentId, date }, signal),
    enabled,
    staleTime: 5 * 60_000,
  })
}

/** Approving goes through the inbox's undo window (useDeferredDecisions), so it is a plain call. */
export function approveOvertime(id: string, comment: string | null, options: { keepalive?: boolean } = {}) {
  return backend.post<OvertimeRecord>(`overtime-records/${id}/approve`, { comment }, options)
}

export function useOvertimeRecordMutations() {
  const queryClient = useQueryClient()
  const invalidate = () => queryClient.invalidateQueries({ queryKey: overtimeKeys.all })

  const approve = useMutation({
    mutationFn: ({ id, comment }: { id: string; comment: string | null }) => approveOvertime(id, comment),
    onSuccess: invalidate,
  })

  const reject = useMutation({
    mutationFn: ({ id, comment }: { id: string; comment: string }) =>
      backend.post<OvertimeRecord>(`overtime-records/${id}/reject`, { comment }),
    onSuccess: invalidate,
  })

  const overrideCap = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      backend.post<OvertimeRecord>(`overtime-records/${id}/override-cap`, { reason }),
    onSuccess: invalidate,
  })

  return { approve, reject, overrideCap, invalidate }
}

export function useOvertimeAuthorizationMutations() {
  const queryClient = useQueryClient()
  const invalidate = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: overtimeKeys.all }),
      queryClient.invalidateQueries({ queryKey: attendanceKeys.all }),
    ])

  const raise = useMutation({
    mutationFn: (values: RaiseOvertimeAuthorizationsOutput) =>
      backend.post<OvertimeAuthorization[]>("overtime-authorizations/bulk", values),
    onSuccess: invalidate,
  })

  const update = useMutation({
    mutationFn: ({ id, authorizedMinutes, reason }: { id: string; authorizedMinutes: number; reason: string }) =>
      backend.put<OvertimeAuthorization>(`overtime-authorizations/${id}`, { authorizedMinutes, reason }),
    onSuccess: invalidate,
  })

  const cancel = useMutation({
    mutationFn: (id: string) => backend.post<OvertimeAuthorization>(`overtime-authorizations/${id}/cancel`),
    onSuccess: invalidate,
  })

  return { raise, update, cancel }
}
