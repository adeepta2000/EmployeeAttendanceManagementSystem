"use client"

import { MenuIcon, SearchIcon } from "lucide-react"
import Link from "next/link"
import { usePathname } from "next/navigation"
import { useTranslations } from "next-intl"
import { Suspense, useEffect, useState, type ReactNode } from "react"

import { BrandMark } from "@/components/brand-mark"
import { ExportWatcher } from "@/components/reports/export-controls"
import { Button } from "@/components/ui/button"
import { Kbd, KbdGroup } from "@/components/ui/kbd"
import { activeGroup, type NavGroup } from "@/lib/nav"

import { CommandPalette } from "./command-palette"
import { MobileMenu } from "./mobile-menu"
import { NotificationBell } from "./notification-bell"
import { Rail } from "./rail"
import { SectionNav } from "./section-nav"
import { UserMenu, UserMenuFallback, type ShellUser } from "./user-menu"

type Props = {
  groups: NavGroup[]
  canSearchEmployees: boolean
  userPromise: Promise<ShellUser>
  children: ReactNode
}

/**
 * The application shell ("Signal" design): an 80px icon rail with one entry per menu group, and a teal
 * band across the top holding the open group's screens as pills, the global search and the user menu.
 * Each screen's PageHeader continues the band below it, and the screen's cards overlap its lower edge.
 * On a phone the rail gives way to a menu button and a drawer.
 */
export function AppShell({ groups, canSearchEmployees, userPromise, children }: Props) {
  const t = useTranslations("shell")
  const pathname = usePathname()
  const [menuOpen, setMenuOpen] = useState(false)
  const [searchOpen, setSearchOpen] = useState(false)
  const [isMac, setIsMac] = useState(false)

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the platform is only known in the browser
    setIsMac(/Mac|iPhone|iPad/.test(navigator.platform))
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
        event.preventDefault()
        setSearchOpen((open) => !open)
      }
    }
    window.addEventListener("keydown", onKeyDown)
    return () => window.removeEventListener("keydown", onKeyDown)
  }, [])

  const group = activeGroup(groups, pathname)

  return (
    <div className="flex h-dvh">
      <a
        href="#main"
        className="sr-only z-50 rounded-md bg-surface px-1.5 py-1 text-14 focus:not-sr-only focus:fixed focus:top-1 focus:left-1"
      >
        {t("skipToContent")}
      </a>

      <Rail groups={groups} activeId={group?.id} />

      <div className="flex min-w-0 flex-1 flex-col">
        <header data-surface="dark" className="flex h-topbar shrink-0 items-center gap-1.5 bg-band px-2 md:px-4">
          <Button
            variant="ghost"
            size="icon"
            className="md:hidden"
            onClick={() => setMenuOpen(true)}
            aria-controls="app-menu"
            aria-expanded={menuOpen}
            aria-label={t("openMenu")}
          >
            <MenuIcon aria-hidden="true" />
          </Button>
          <Link href="/" className="min-w-0 rounded-md md:hidden">
            <BrandMark name={t("productName")} />
          </Link>

          {group && <SectionNav group={group} />}

          <div className="ml-auto flex shrink-0 items-center gap-1">
            <button
              type="button"
              onClick={() => setSearchOpen(true)}
              aria-keyshortcuts={isMac ? "Meta+K" : "Control+K"}
              aria-label={t("search.trigger")}
              className="flex h-5 items-center gap-1 rounded-md border border-band-line bg-band-hover/50 px-1.25 text-left text-13 text-on-band-soft transition-colors hover:bg-band-hover hover:text-on-band sm:w-[220px] xl:w-[300px]"
            >
              <SearchIcon aria-hidden="true" className="size-2 shrink-0" />
              <span className="hidden min-w-0 flex-1 truncate sm:inline xl:hidden">{t("search.short")}</span>
              <span className="hidden min-w-0 flex-1 truncate xl:inline">{t("search.trigger")}</span>
              <KbdGroup className="hidden sm:inline-flex">
                <Kbd>{isMac ? "⌘" : "Ctrl"}</Kbd>
                <Kbd>K</Kbd>
              </KbdGroup>
            </button>
            <NotificationBell />
            <Suspense fallback={<UserMenuFallback />}>
              <UserMenu userPromise={userPromise} />
            </Suspense>
          </div>
        </header>

        <main id="main" tabIndex={-1} className="relative min-w-0 flex-1 overflow-auto focus:outline-none">
          {children}
        </main>
      </div>

      <MobileMenu open={menuOpen} onOpenChange={setMenuOpen} groups={groups} />
      <CommandPalette
        open={searchOpen}
        onOpenChange={setSearchOpen}
        groups={groups}
        canSearchEmployees={canSearchEmployees}
      />
      {/* Background report exports queued on any screen announce themselves here when ready (FR-9.7). */}
      <ExportWatcher />
    </div>
  )
}
