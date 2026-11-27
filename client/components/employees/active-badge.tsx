import { useTranslations } from "next-intl"

import { cn } from "@/lib/utils"

/**
 * Whether a record is active. Not an attendance status, so never in the status colours of §4.2: active is
 * the primary colour (teal on a card, lime on the band), inactive an outline in the muted text colour.
 */
export function ActiveBadge({ active, className }: { active: boolean; className?: string }) {
  const t = useTranslations("common")
  return (
    <span
      className={cn(
        "inline-flex h-3 items-center rounded-full px-1.25 text-12 font-semibold",
        active ? "bg-primary text-primary-foreground" : "border border-rule text-ink-muted in-data-[surface=dark]:text-on-band-soft",
        className,
      )}
    >
      {active ? t("active") : t("inactive")}
    </span>
  )
}
