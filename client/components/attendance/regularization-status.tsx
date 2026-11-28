import { useTranslations } from "next-intl"

import type { RegularizationStatus } from "@/lib/api/attendance-types"
import { cn } from "@/lib/utils"

/**
 * A request's state. These are workflow states, not attendance statuses, so they stay out of the status
 * palette: ink on a neutral tile, with the decided ones marked by weight and an icon-free word.
 */
export function RegularizationStatusBadge({ status, className }: { status: RegularizationStatus; className?: string }) {
  const t = useTranslations("attendance.requestStatus")
  return (
    <span
      className={cn(
        "inline-flex h-2.5 items-center rounded-pill border px-0.5 text-12 font-semibold",
        status === "Pending" && "border-brand/30 bg-brand-soft text-brand",
        status === "Approved" && "border-rule bg-surface text-ink",
        status === "Rejected" && "border-danger/30 bg-danger/5 text-danger",
        status === "Cancelled" && "border-rule bg-surface-muted text-ink-muted line-through decoration-1",
        className,
      )}
    >
      {t(status)}
    </span>
  )
}
