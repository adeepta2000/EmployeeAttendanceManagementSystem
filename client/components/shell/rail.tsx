"use client"

import Link from "next/link"
import { useTranslations } from "next-intl"

import { BrandMark } from "@/components/brand-mark"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { SINGLE_SCREEN_GROUPS, groupHref, type NavGroup } from "@/lib/nav"
import { cn } from "@/lib/utils"

import { groupIcons } from "./nav-icons"

/**
 * The icon rail (desktop): one entry per menu group, filtered by permission on the server. An entry opens
 * its group's first screen; the group's other screens are the pill menu on the band (SectionNav). A group
 * whose screens all arrive in later phases shows disabled, so the rail doesn't reshuffle as modules land.
 */
export function Rail({ groups, activeId }: { groups: NavGroup[]; activeId: string | undefined }) {
  const t = useTranslations("nav")
  const tShell = useTranslations("shell")

  return (
    <nav
      aria-label={t("label")}
      data-surface="dark"
      className="hidden w-rail shrink-0 flex-col items-center gap-0.5 overflow-y-auto bg-rail py-2 md:flex"
    >
      <Link href="/" className="mb-2 rounded-md" aria-label={tShell("productName")}>
        <BrandMark name={tShell("productName")} compact />
      </Link>
      {groups.map((group) => (
        <RailEntry key={group.id} group={group} active={group.id === activeId} label={railLabel(group, t)} />
      ))}
    </nav>
  )
}

/** A single-screen group is named after its screen ("Dashboard"); the others after the group ("Setup"). */
export function railLabel(group: NavGroup, t: (key: string) => string): string {
  return SINGLE_SCREEN_GROUPS.has(group.id) && group.items[0] ? t(`items.${group.items[0].id}`) : t(`groups.${group.id}`)
}

function RailEntry({ group, active, label }: { group: NavGroup; active: boolean; label: string }) {
  const t = useTranslations("nav")
  const Icon = groupIcons[group.id]
  const href = groupHref(group)

  const content = (
    <>
      {Icon && <Icon aria-hidden="true" className={cn("size-2.5", active && "text-lime")} />}
      <span className="max-w-full truncate px-0.25 text-12 font-medium">{label}</span>
    </>
  )
  const className = cn(
    "flex w-9.5 flex-col items-center gap-0.5 rounded-[14px] py-1 text-center transition-colors",
    href
      ? active
        ? "bg-band-hover text-on-band"
        : "text-on-band-muted hover:bg-band-hover hover:text-on-band"
      : "cursor-not-allowed text-on-band-muted/60",
  )

  return (
    <Tooltip>
      <TooltipTrigger asChild>
        {href ? (
          <Link href={href} aria-current={active ? "true" : undefined} className={className}>
            {content}
          </Link>
        ) : (
          // Not a link: the group's screens arrive in a later phase. aria-disabled keeps it discoverable.
          <span role="link" aria-disabled="true" tabIndex={0} className={className}>
            {content}
          </span>
        )}
      </TooltipTrigger>
      <TooltipContent side="right">{href ? label : t("soonLabel", { label })}</TooltipContent>
    </Tooltip>
  )
}
