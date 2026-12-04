"use client"

import { useTranslations } from "next-intl"

import type { UserAccount } from "@/lib/api/admin-types"
import { cn } from "@/lib/utils"

/**
 * Where an account stands: Deactivated, Locked (too many failed sign-ins), Invited (never signed in) or
 * Active. A workflow state, not an attendance status, so it stays out of the status palette.
 */
export function accountStanding(user: UserAccount): "inactive" | "locked" | "invited" | "active" {
  if (!user.isActive) return "inactive"
  if (user.isLockedOut) return "locked"
  if (!user.lastLoginUtc) return "invited"
  return "active"
}

export function AccountStatusBadge({ user }: { user: UserAccount }) {
  const t = useTranslations("admin.users.standing")
  const standing = accountStanding(user)
  return (
    <span
      className={cn(
        "inline-flex h-2.75 items-center rounded-pill border px-0.75 text-12 font-medium",
        standing === "active" && "border-brand/30 bg-brand-soft text-brand",
        standing === "invited" && "border-rule border-dashed bg-surface text-ink-muted",
        standing === "locked" && "border-danger/30 bg-danger/10 text-danger",
        standing === "inactive" && "border-rule bg-surface-muted text-ink-muted",
      )}
    >
      {t(standing)}
    </span>
  )
}
