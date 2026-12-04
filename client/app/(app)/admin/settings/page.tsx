import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { DesktopOnly } from "@/components/desktop-only"
import { SystemSettingsScreen } from "@/components/admin/system-settings"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("admin.settings")
  return { title: t("title") }
}

/** Screen 36, System Settings: shift defaults, notifications and the overtime rules. Desktop only (§4.6). */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <DesktopOnly>
      <Suspense>
        <SystemSettingsScreen />
      </Suspense>
    </DesktopOnly>
  )
}
