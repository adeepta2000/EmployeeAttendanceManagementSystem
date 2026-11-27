"use client"

import { XIcon } from "lucide-react"
import Link from "next/link"
import { usePathname } from "next/navigation"
import { useTranslations } from "next-intl"
import { Dialog as DialogPrimitive } from "radix-ui"

import { BrandMark } from "@/components/brand-mark"
import { Button } from "@/components/ui/button"
import { SINGLE_SCREEN_GROUPS, isActive, type NavGroup } from "@/lib/nav"
import { cn } from "@/lib/utils"

import { navIcons } from "./nav-icons"

/**
 * The whole menu on a phone, where there is no rail: a drawer from the left with every group and screen.
 * A Radix dialog, so focus stays inside while it is open and Esc closes it.
 */
export function MobileMenu({
  open,
  onOpenChange,
  groups,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  groups: NavGroup[]
}) {
  const t = useTranslations("nav")
  const tShell = useTranslations("shell")
  const pathname = usePathname()

  return (
    <DialogPrimitive.Root open={open} onOpenChange={onOpenChange}>
      <DialogPrimitive.Portal>
        <DialogPrimitive.Overlay className="fixed inset-0 z-50 bg-rail/45 data-open:animate-in data-open:fade-in-0 data-closed:animate-out data-closed:fade-out-0 md:hidden" />
        <DialogPrimitive.Content
          id="app-menu"
          aria-describedby={undefined}
          data-surface="dark"
          className="fixed inset-y-0 left-0 z-50 flex w-sidebar max-w-[85vw] flex-col bg-rail shadow-card outline-none data-open:animate-in data-open:slide-in-from-left data-closed:animate-out data-closed:slide-out-to-left md:hidden"
        >
          <div className="flex h-topbar shrink-0 items-center justify-between px-2">
            <BrandMark name={tShell("productName")} />
            <DialogPrimitive.Close asChild>
              <Button variant="ghost" size="icon" aria-label={tShell("closeMenu")}>
                <XIcon aria-hidden="true" />
              </Button>
            </DialogPrimitive.Close>
          </div>
          <DialogPrimitive.Title className="sr-only">{t("label")}</DialogPrimitive.Title>
          <nav aria-label={t("label")} className="min-h-0 flex-1 overflow-y-auto px-1 pb-2">
            {groups.map((group) => (
              <div key={group.id} className="py-0.5">
                {!SINGLE_SCREEN_GROUPS.has(group.id) && (
                  <div className="px-1 pt-1.5 pb-0.5 text-12 font-semibold tracking-wide text-on-band-muted uppercase">
                    {t(`groups.${group.id}`)}
                  </div>
                )}
                <ul className="flex flex-col gap-0.25">
                  {group.items.map((item) => {
                    const Icon = navIcons[item.id]
                    const active = isActive(item, pathname)
                    const content = (
                      <>
                        {Icon && <Icon aria-hidden="true" className={cn("size-2 shrink-0", active && "text-lime")} />}
                        <span className="min-w-0 flex-1 truncate">{t(`items.${item.id}`)}</span>
                        {!item.available && <span className="text-12">{t("soon")}</span>}
                      </>
                    )
                    const className = cn(
                      "flex h-5 items-center gap-1 rounded-md px-1 text-14",
                      item.available
                        ? active
                          ? "bg-band-hover font-semibold text-on-band"
                          : "text-on-band-soft hover:bg-band-hover hover:text-on-band"
                        : "cursor-not-allowed text-on-band-muted",
                    )
                    return (
                      <li key={item.id}>
                        {item.available ? (
                          <Link
                            href={item.href}
                            aria-current={active ? "page" : undefined}
                            className={className}
                            onClick={() => onOpenChange(false)}
                          >
                            {content}
                          </Link>
                        ) : (
                          <span role="link" aria-disabled="true" className={className}>
                            {content}
                          </span>
                        )}
                      </li>
                    )
                  })}
                </ul>
              </div>
            ))}
          </nav>
        </DialogPrimitive.Content>
      </DialogPrimitive.Portal>
    </DialogPrimitive.Root>
  )
}
