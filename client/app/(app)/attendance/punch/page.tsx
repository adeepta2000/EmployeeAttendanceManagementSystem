import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"

import { PunchScreen } from "@/components/attendance/punch-screen"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("attendance.punch")
  return { title: t("title") }
}

/** Screen 6, Punch: mobile-first (§4.6). */
export default function Page() {
  return <PunchScreen />
}
