import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { DesktopOnly } from "@/components/desktop-only"
import { LeaveTypes } from "@/components/leave/leave-types"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("leave.types")
  return { title: t("title") }
}

/** Screen 31: master data, desktop only (§4.6). */
export default function Page() {
  return (
    <DesktopOnly>
      {/* The open type and the list's filter live in the URL (useSearchParams). */}
      <Suspense>
        <LeaveTypes />
      </Suspense>
    </DesktopOnly>
  )
}
