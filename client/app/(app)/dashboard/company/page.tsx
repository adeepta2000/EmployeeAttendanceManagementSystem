import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { HrDashboard } from "@/components/dashboards/hr-dashboard"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("dashboards.company")
  return { title: t("title") }
}

/** Screen 18, HR Dashboard (spec §4.4). */
export default function Page() {
  return (
    <Suspense>
      <HrDashboard />
    </Suspense>
  )
}
