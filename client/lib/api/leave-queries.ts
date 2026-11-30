"use client"

import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  LeaveApplicationListQuery,
  LeaveBalanceListQuery,
  LeavePreviewBody,
  LeaveTypeOutput,
  SetLeaveBalanceOutput,
} from "@/lib/schemas/leave"

import { attendanceKeys } from "./attendance-queries"
import { backend } from "./client"
import type {
  LeaveApplication,
  LeaveBalance,
  LeaveBalanceInitialization,
  LeavePreview,
  LeaveType,
} from "./leave-types"
import type { PagedResult } from "./types"

// Server state of the leave module. Any application change refreshes everything under ["leave"]
// (applications, balances, inbox counts) and the attendance screens, which show approved leave as OnLeave.

export const leaveKeys = {
  all: ["leave"] as const,
  types: ["leave", "types"] as const,
  balances: (query: LeaveBalanceListQuery) => ["leave", "balances", query] as const,
  applications: (query: LeaveApplicationListQuery) => ["leave", "applications", query] as const,
  application: (id: string) => ["leave", "application", id] as const,
  preview: (body: LeavePreviewBody) => ["leave", "preview", body] as const,
}

export function useLeaveTypes() {
  return useQuery({
    queryKey: leaveKeys.types,
    queryFn: ({ signal }) => backend.get<LeaveType[]>("leave-types", undefined, signal),
  })
}

export function useLeaveBalances(query: LeaveBalanceListQuery, enabled = true) {
  return useQuery({
    queryKey: leaveKeys.balances(query),
    queryFn: ({ signal }) => backend.get<PagedResult<LeaveBalance>>("leave-balances", query, signal),
    placeholderData: keepPreviousData,
    enabled,
  })
}

export function useLeaveApplications(query: LeaveApplicationListQuery, options: { enabled?: boolean; refetchInterval?: number } = {}) {
  return useQuery({
    queryKey: leaveKeys.applications(query),
    queryFn: ({ signal }) => backend.get<PagedResult<LeaveApplication>>("leave-applications", query, signal),
    placeholderData: keepPreviousData,
    enabled: options.enabled ?? true,
    refetchInterval: options.refetchInterval,
  })
}

export function useLeaveApplication(id: string | undefined) {
  return useQuery({
    queryKey: leaveKeys.application(id ?? ""),
    queryFn: ({ signal }) => backend.get<LeaveApplication>(`leave-applications/${id}`, undefined, signal),
    enabled: !!id,
  })
}

/**
 * Screen 9's live panel: what the API says the application would take, as the user types. It saves nothing,
 * so it is a query keyed by the inputs (a POST only because the API takes a body). The previous answer stays
 * on screen while the next one loads, so the panel never flashes empty.
 */
export function useLeavePreview(body: LeavePreviewBody | null) {
  return useQuery({
    queryKey: leaveKeys.preview(body ?? ({} as LeavePreviewBody)),
    queryFn: () => backend.post<LeavePreview>("leave-applications/preview", body),
    enabled: !!body,
    placeholderData: keepPreviousData,
    staleTime: 15_000,
    retry: false,
  })
}

export function useLeaveMutations() {
  const queryClient = useQueryClient()
  const invalidate = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: leaveKeys.all }),
      queryClient.invalidateQueries({ queryKey: attendanceKeys.all }),
    ])

  const submit = useMutation({
    mutationFn: (form: FormData) => backend.postForm<LeaveApplication>("leave-applications", form),
    onSuccess: invalidate,
  })

  const cancel = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string | null }) =>
      backend.post<LeaveApplication>(`leave-applications/${id}/cancel`, { reason }),
    onSuccess: invalidate,
  })

  const reject = useMutation({
    mutationFn: ({ id, comment }: { id: string; comment: string }) =>
      backend.post<LeaveApplication>(`leave-applications/${id}/reject`, { comment }),
    onSuccess: invalidate,
  })

  return { submit, cancel, reject, invalidate }
}

/** Approving goes through the inbox's undo window (useDeferredDecisions), so it is a plain call. */
export function approveLeave(id: string, comment: string | null, options: { keepalive?: boolean } = {}) {
  return backend.post<LeaveApplication>(`leave-applications/${id}/approve`, { comment }, options)
}

export function useLeaveTypeMutations() {
  const queryClient = useQueryClient()
  const invalidate = () => queryClient.invalidateQueries({ queryKey: leaveKeys.all })

  const save = useMutation({
    mutationFn: ({ id, values }: { id?: string; values: LeaveTypeOutput }) =>
      id ? backend.put<LeaveType>(`leave-types/${id}`, values) : backend.post<LeaveType>("leave-types", values),
    onSuccess: invalidate,
  })

  const setActive = useMutation({
    mutationFn: ({ id, active }: { id: string; active: boolean }) =>
      backend.post<LeaveType>(`leave-types/${id}/${active ? "activate" : "deactivate"}`),
    onSuccess: invalidate,
  })

  return { save, setActive }
}

export function useLeaveBalanceMutations() {
  const queryClient = useQueryClient()
  const invalidate = () => queryClient.invalidateQueries({ queryKey: leaveKeys.all })

  const set = useMutation({
    mutationFn: (values: SetLeaveBalanceOutput) => backend.put<LeaveBalance>("leave-balances", values),
    onSuccess: invalidate,
  })

  const initialize = useMutation({
    mutationFn: (values: { year: number; leaveTypeId: string | null }) =>
      backend.post<LeaveBalanceInitialization>("leave-balances/initialize", values),
    onSuccess: invalidate,
  })

  return { set, initialize }
}
