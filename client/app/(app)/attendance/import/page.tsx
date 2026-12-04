import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { DesktopOnly } from "@/components/desktop-only"
import { PunchImport } from "@/components/attendance/punch-import"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("punchImport")
  return { title: t("title") }
}

/** Screen 34, Punch Import (FR-3.3): upload, preview, then commit. Desktop only (§4.6). */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <DesktopOnly>
      <Suspense>
        <PunchImport />
      </Suspense>
    </DesktopOnly>
  )
}
