import { MonitorSmartphoneIcon } from "lucide-react"
import { getTranslations } from "next-intl/server"
import type { ReactNode } from "react"

/**
 * Setup and master-data screens are desktop only (§4.6). Below 900px (the `desk` breakpoint) they say so
 * plainly instead of pretending a wide form, grid or table works on a phone. Pure CSS, so nothing flips
 * after hydration.
 */
export async function DesktopOnly({ children }: { children: ReactNode }) {
  const t = await getTranslations("shell.desktopOnly")
  return (
    <>
      <div className="m-2 flex flex-col items-start gap-1 rounded-card bg-surface p-3 shadow-card desk:hidden">
        <MonitorSmartphoneIcon aria-hidden="true" className="size-4 text-brand" />
        <h1 className="font-heading text-20 font-semibold">{t("title")}</h1>
        <p className="text-14 text-ink-muted">{t("body")}</p>
      </div>
      <div className="hidden h-full desk:block">{children}</div>
    </>
  )
}
