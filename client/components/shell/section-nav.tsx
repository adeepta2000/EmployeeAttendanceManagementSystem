"use client"

import Link from "next/link"
import { usePathname } from "next/navigation"
import { useTranslations } from "next-intl"

import { SINGLE_SCREEN_GROUPS, isActive, type NavGroup } from "@/lib/nav"
import { cn } from "@/lib/utils"

import { railLabel } from "./rail"

/**
 * The open group's screens, as pills on the band (desktop). Screens of later phases show disabled with
 * "Soon". Single-screen groups (Dashboard, Approvals, Reports) have none. Scrolls sideways rather than
 * wrapping, so the band keeps its height.
 */
export function SectionNav({ group }: { group: NavGroup }) {
  const t = useTranslations("nav")
  const pathname = usePathname()
  if (SINGLE_SCREEN_GROUPS.has(group.id)) return null

  return (
    <nav aria-label={railLabel(group, t)} className="hidden min-w-0 md:block">
      <ul className="flex items-center gap-0.5 overflow-x-auto py-0.5 [scrollbar-width:none] [&::-webkit-scrollbar]:hidden">
        {group.items.map((item) => {
          const label = t(`items.${item.id}`)
          const active = isActive(item, pathname)
          return (
            <li key={item.id} className="shrink-0">
              {item.available ? (
                <Link
                  href={item.href}
                  aria-current={active ? "page" : undefined}
                  className={cn(
                    "flex h-4.5 items-center rounded-full px-1.75 text-13 whitespace-nowrap transition-colors",
                    active
                      ? "bg-on-band font-semibold text-ink"
                      : "font-medium text-on-band-soft hover:bg-band-hover hover:text-on-band",
                  )}
                >
                  {label}
                </Link>
              ) : (
                <span
                  role="link"
                  aria-disabled="true"
                  className="flex h-4.5 cursor-not-allowed items-center gap-0.75 rounded-full px-1.75 text-13 font-medium whitespace-nowrap text-on-band-muted"
                >
                  {label}
                  <span className="rounded-full border border-band-line px-0.75 text-12">{t("soon")}</span>
                </span>
              )}
            </li>
          )
        })}
      </ul>
    </nav>
  )
}
