import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"

import { MyDashboard } from "@/components/attendance/my-dashboard"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("attendance.dashboard")
  return { title: t("title") }
}

/** Screen 5, My Dashboard: mobile-first (§4.6). */
export default function Page() {
  return <MyDashboard />
}
