"use client"

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import { backend } from "./client"
import type { PagedResult } from "./types"

// The notification centre (FR-11.1): the bell polls a bare count; the list loads only when it is opened.

export type NotificationType =
  | "ExportReady"
  | "ExportFailed"
  | "LeaveSubmitted"
  | "LeaveApproved"
  | "LeaveRejected"
  | "RegularizationRaised"
  | "OvertimePendingApproval"
  | "ProcessingCompleted"
  | "ProcessingFailed"

export type AppNotification = {
  id: string
  type: NotificationType
  title: string
  body: string
  /** A client path (`/approvals?tab=leave&selected=…`) or the BFF download of an export. */
  linkUrl: string | null
  isRead: boolean
  createdAtUtc: string
}

export type NotificationList = { notifications: PagedResult<AppNotification>; unreadCount: number }

export const notificationKeys = {
  all: ["notifications"] as const,
  unread: ["notifications", "unread"] as const,
  list: ["notifications", "list"] as const,
}

const POLL_MS = 60_000

export function useUnreadNotificationCount() {
  return useQuery({
    queryKey: notificationKeys.unread,
    queryFn: ({ signal }) => backend.get<{ unreadCount: number }>("notifications/unread-count", undefined, signal),
    refetchInterval: POLL_MS,
    refetchOnWindowFocus: true,
    select: (data) => data.unreadCount,
  })
}

export function useNotifications(enabled: boolean) {
  return useQuery({
    queryKey: notificationKeys.list,
    queryFn: ({ signal }) => backend.get<NotificationList>("notifications", { pageSize: 20 }, signal),
    enabled,
  })
}

export function useNotificationMutations() {
  const queryClient = useQueryClient()
  const invalidate = () => queryClient.invalidateQueries({ queryKey: notificationKeys.all })

  const markRead = useMutation({
    mutationFn: (id: string) => backend.post<AppNotification>(`notifications/${id}/read`),
    onSuccess: invalidate,
  })
  const markAllRead = useMutation({
    mutationFn: () => backend.post<void>("notifications/read-all"),
    onSuccess: invalidate,
  })
  return { markRead, markAllRead }
}
