"use client"

import { formatDistanceToNowStrict, parseISO } from "date-fns"
import {
  BellIcon,
  CalendarCheckIcon,
  CalendarXIcon,
  CheckCheckIcon,
  ClockAlertIcon,
  CogIcon,
  FileDownIcon,
  FilePenLineIcon,
  TriangleAlertIcon,
  type LucideIcon,
} from "lucide-react"
import { useRouter } from "next/navigation"
import { useTranslations } from "next-intl"
import { useState } from "react"

import { FormAlert } from "@/components/forms/form-alert"
import { Button } from "@/components/ui/button"
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover"
import { Skeleton } from "@/components/ui/skeleton"
import { useErrorText } from "@/lib/api/errors"
import {
  type AppNotification,
  type NotificationType,
  useNotificationMutations,
  useNotifications,
  useUnreadNotificationCount,
} from "@/lib/api/notification-queries"
import { formatInstant } from "@/lib/attendance-format"
import { cn } from "@/lib/utils"

const icons: Record<NotificationType, LucideIcon> = {
  ExportReady: FileDownIcon,
  ExportFailed: TriangleAlertIcon,
  LeaveSubmitted: CalendarCheckIcon,
  LeaveApproved: CalendarCheckIcon,
  LeaveRejected: CalendarXIcon,
  RegularizationRaised: FilePenLineIcon,
  OvertimePendingApproval: ClockAlertIcon,
  ProcessingCompleted: CogIcon,
  ProcessingFailed: TriangleAlertIcon,
}

/**
 * The notification centre (FR-11.1) in the top bar: an unread badge polled every minute, and a list of the
 * latest twenty. Opening one marks it read and goes to its record; an export opens its download.
 */
export function NotificationBell() {
  const t = useTranslations("shell.notifications")
  const errorText = useErrorText()
  const router = useRouter()
  const [open, setOpen] = useState(false)
  const unread = useUnreadNotificationCount()
  const list = useNotifications(open)
  const { markRead, markAllRead } = useNotificationMutations()
  const count = unread.data ?? 0
  const items = list.data?.notifications.items ?? []

  const openItem = (item: AppNotification) => {
    if (!item.isRead) markRead.mutate(item.id)
    if (!item.linkUrl) return
    setOpen(false)
    // Downloads go through the BFF (a file, not a page); everything else is a screen of the app.
    if (item.linkUrl.startsWith("/api/")) window.location.assign(item.linkUrl)
    else router.push(item.linkUrl)
  }

  const label = count > 0 ? t("triggerUnread", { count }) : t("trigger")

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={label} className="relative">
          <BellIcon aria-hidden="true" />
          {count > 0 && (
            <span
              aria-hidden="true"
              className="absolute -top-0.25 -right-0.25 flex h-2.25 min-w-2.25 items-center justify-center rounded-full bg-lime px-0.5 text-12 leading-none font-bold text-lime-ink tabular-nums"
            >
              {count > 99 ? "99+" : count}
            </span>
          )}
        </Button>
      </PopoverTrigger>
      <PopoverContent align="end" className="w-[380px] max-w-[calc(100vw-16px)] p-0">
        <div className="flex items-center justify-between gap-1 border-b border-rule-soft px-2 py-1.25">
          <h2 className="font-heading text-16 font-semibold text-ink">{t("title")}</h2>
          <Button
            variant="ghost"
            size="sm"
            disabled={count === 0 || markAllRead.isPending}
            onClick={() => markAllRead.mutate()}
          >
            <CheckCheckIcon aria-hidden="true" />
            {t("markAllRead")}
          </Button>
        </div>
        <div className="max-h-[420px] overflow-y-auto">
          {list.isError ? (
            <div className="p-2">
              <FormAlert>
                <p>{errorText(list.error)}</p>
              </FormAlert>
            </div>
          ) : list.isPending ? (
            <div className="grid gap-1 p-2">
              {Array.from({ length: 3 }, (_, i) => (
                <Skeleton key={i} className="h-7 rounded-md" />
              ))}
            </div>
          ) : items.length === 0 ? (
            <p className="px-2 py-4 text-center text-14 text-ink-muted">{t("empty")}</p>
          ) : (
            <ul aria-label={t("listLabel")}>
              {items.map((item) => {
                const Icon = icons[item.type] ?? BellIcon
                return (
                  <li key={item.id} className="border-b border-rule-soft last:border-b-0">
                    <button
                      type="button"
                      onClick={() => openItem(item)}
                      className={cn(
                        "flex w-full items-start gap-1 px-2 py-1.25 text-left transition-colors hover:bg-brand-soft focus-visible:bg-brand-soft focus-visible:outline-none",
                        !item.isRead && "bg-surface-muted",
                      )}
                    >
                      <span
                        className={cn(
                          "mt-0.25 grid size-4 shrink-0 place-items-center rounded-full",
                          item.type === "ExportFailed" || item.type === "ProcessingFailed" ? "bg-danger/10 text-danger" : "bg-brand-soft text-brand",
                        )}
                      >
                        <Icon aria-hidden="true" className="size-2" />
                      </span>
                      <span className="min-w-0 flex-1">
                        <span className={cn("block text-14 text-ink", !item.isRead && "font-semibold")}>{item.title}</span>
                        <span className="line-clamp-2 block text-13 text-ink-muted">{item.body}</span>
                        <time dateTime={item.createdAtUtc} title={formatInstant(item.createdAtUtc)} className="block text-12 text-ink-muted">
                          {t("ago", { time: formatDistanceToNowStrict(parseISO(item.createdAtUtc)) })}
                        </time>
                      </span>
                      {!item.isRead && (
                        <span className="mt-0.75 size-1 shrink-0 rounded-full bg-brand">
                          <span className="sr-only">{t("unread")}</span>
                        </span>
                      )}
                    </button>
                  </li>
                )
              })}
            </ul>
          )}
        </div>
      </PopoverContent>
    </Popover>
  )
}
