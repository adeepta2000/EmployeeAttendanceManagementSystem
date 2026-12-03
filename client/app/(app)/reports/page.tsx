import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { ReportsHub } from "@/components/reports/reports-hub"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("reports.hub")
  return { title: t("title") }
}

/** Screen 37, the Reports Hub: pick a report, set its parameters, preview it, export it (FR-9). */
export default function Page() {
  return (
    <Suspense>
      <ReportsHub />
    </Suspense>
  )
}
