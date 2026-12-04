import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { TeamDashboard } from "@/components/dashboards/team-dashboard"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("dashboards.team")
  return { title: t("title") }
}

/** Screen 12, Team Dashboard: the manager's people today. */
export default function Page() {
  return (
    <Suspense>
      <TeamDashboard />
    </Suspense>
  )
}
