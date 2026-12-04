"use client"

import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { OvertimeRuleInput } from "@/lib/schemas/admin"

import type { AuditLogEntry, PermissionInfo, PunchImportResult, Role, SystemSettings, UnlinkedEmployee, UserAccount } from "./admin-types"
import { attendanceKeys } from "./attendance-queries"
import { backend } from "./client"
import type { OvertimeRule } from "./overtime-types"
import type { PagedResult } from "./types"

// Server state of the admin screens: Users & Roles (33), Punch Import (34), Audit Log (35), Settings (36).

type Query = Record<string, string | number | boolean | undefined>

export const adminKeys = {
  users: ["admin", "users"] as const,
  userList: (query: Query) => ["admin", "users", "list", query] as const,
  user: (id: string) => ["admin", "users", id] as const,
  unlinked: (search: string) => ["admin", "unlinked", search] as const,
  roles: ["admin", "roles"] as const,
  permissions: ["admin", "permissions"] as const,
  settings: ["settings"] as const,
  overtimeRules: ["overtime", "rules"] as const,
  audit: (query: Query) => ["audit", query] as const,
}

// --- Users & Roles -------------------------------------------------------------------------------------------

export function useUsers(query: Query) {
  return useQuery({
    queryKey: adminKeys.userList(query),
    queryFn: ({ signal }) => backend.get<PagedResult<UserAccount>>("users", query, signal),
    placeholderData: keepPreviousData,
  })
}

export function useUser(id: string | undefined) {
  return useQuery({
    queryKey: adminKeys.user(id ?? ""),
    queryFn: ({ signal }) => backend.get<UserAccount>(`users/${id}`, undefined, signal),
    enabled: !!id,
  })
}

export function useUnlinkedEmployees(search: string, enabled: boolean) {
  return useQuery({
    queryKey: adminKeys.unlinked(search),
    queryFn: ({ signal }) => backend.get<UnlinkedEmployee[]>("users/unlinked-employees", { search }, signal),
    placeholderData: keepPreviousData,
    enabled,
  })
}

export function useRoles(enabled = true) {
  return useQuery({
    queryKey: adminKeys.roles,
    queryFn: ({ signal }) => backend.get<Role[]>("roles", undefined, signal),
    enabled,
  })
}

export function usePermissionCatalog() {
  return useQuery({
    queryKey: adminKeys.permissions,
    queryFn: ({ signal }) => backend.get<PermissionInfo[]>("roles/permissions", undefined, signal),
    staleTime: Infinity,
  })
}

export function useUserMutations() {
  const queryClient = useQueryClient()
  const refresh = (user?: UserAccount) => {
    if (user) queryClient.setQueryData(adminKeys.user(user.id), user)
    return Promise.all([
      queryClient.invalidateQueries({ queryKey: adminKeys.users }),
      queryClient.invalidateQueries({ queryKey: adminKeys.roles }),
      queryClient.invalidateQueries({ queryKey: ["admin", "unlinked"] }),
    ])
  }

  const create = useMutation({
    mutationFn: (body: { email: string; employeeId: string | null; roleIds: string[] }) => backend.post<UserAccount>("users", body),
    onSuccess: refresh,
  })
  const setRoles = useMutation({
    mutationFn: ({ id, roleIds }: { id: string; roleIds: string[] }) => backend.put<UserAccount>(`users/${id}/roles`, { roleIds }),
    onSuccess: refresh,
  })
  const deactivate = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => backend.post<UserAccount>(`users/${id}/deactivate`, { reason }),
    onSuccess: refresh,
  })
  const activate = useMutation({
    mutationFn: (id: string) => backend.post<UserAccount>(`users/${id}/activate`),
    onSuccess: refresh,
  })
  const unlock = useMutation({
    mutationFn: (id: string) => backend.post<UserAccount>(`users/${id}/unlock`),
    onSuccess: refresh,
  })
  const sendResetLink = useMutation({
    mutationFn: (id: string) => backend.post<void>(`users/${id}/password-reset`),
  })
  return { create, setRoles, deactivate, activate, unlock, sendResetLink }
}

export function useRoleMutations() {
  const queryClient = useQueryClient()
  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: adminKeys.roles }),
      queryClient.invalidateQueries({ queryKey: adminKeys.users }),
    ])

  const create = useMutation({
    mutationFn: (body: { name: string; description: string | null; permissions: string[] }) => backend.post<Role>("roles", body),
    onSuccess: refresh,
  })
  const update = useMutation({
    mutationFn: ({ id, ...body }: { id: string; name: string; description: string | null }) => backend.put<Role>(`roles/${id}`, body),
    onSuccess: refresh,
  })
  const setPermissions = useMutation({
    mutationFn: ({ id, permissions, reason }: { id: string; permissions: string[]; reason: string | null }) =>
      backend.put<Role>(`roles/${id}/permissions`, { permissions, reason }),
    onSuccess: refresh,
  })
  return { create, update, setPermissions }
}

// --- Settings ------------------------------------------------------------------------------------------------

export function useSystemSettings() {
  return useQuery({
    queryKey: adminKeys.settings,
    queryFn: ({ signal }) => backend.get<SystemSettings>("settings", undefined, signal),
  })
}

export function useUpdateSettings() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (values: Record<string, string>) => backend.put<SystemSettings>("settings", { values }),
    onSuccess: (data) => queryClient.setQueryData(adminKeys.settings, data),
  })
}

export function useOvertimeRules() {
  return useQuery({
    queryKey: adminKeys.overtimeRules,
    queryFn: ({ signal }) => backend.get<OvertimeRule[]>("overtime-rules", undefined, signal),
  })
}

export function useOvertimeRuleMutations() {
  const queryClient = useQueryClient()
  const refresh = () => queryClient.invalidateQueries({ queryKey: ["overtime"] })
  const save = useMutation({
    mutationFn: ({ id, body }: { id: string | null; body: OvertimeRuleInput }) =>
      id ? backend.put<OvertimeRule>(`overtime-rules/${id}`, body) : backend.post<OvertimeRule>("overtime-rules", body),
    onSuccess: refresh,
  })
  const setActive = useMutation({
    mutationFn: ({ id, active }: { id: string; active: boolean }) =>
      backend.post<OvertimeRule>(`overtime-rules/${id}/${active ? "activate" : "deactivate"}`),
    onSuccess: refresh,
  })
  return { save, setActive }
}

// --- Audit log -----------------------------------------------------------------------------------------------

export function useAuditLog(query: Query) {
  return useQuery({
    queryKey: adminKeys.audit(query),
    queryFn: ({ signal }) => backend.get<PagedResult<AuditLogEntry>>("audit-logs", query, signal),
    placeholderData: keepPreviousData,
  })
}

// --- Punch import --------------------------------------------------------------------------------------------

/** A dry run (nothing saved) or the commit of the same file; a commit refreshes the attendance screens. */
export function usePunchImport() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ file, dryRun }: { file: File; dryRun: boolean }) => {
      const form = new FormData()
      form.set("file", file, file.name)
      return backend.postForm<PunchImportResult>(`punches/import?dryRun=${dryRun}`, form)
    },
    onSuccess: async (result) => {
      if (!result.dryRun) await queryClient.invalidateQueries({ queryKey: attendanceKeys.all })
    },
  })
}
