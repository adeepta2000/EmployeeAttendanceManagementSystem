import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { PeriodLock } from "@/components/periods/period-lock"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("periods")
  return { title: t("title") }
}

/** Screen 25, Period Lock (FR-10): the year's months with their lock state, locked and unlocked here. */
export default function Page() {
  return (
    <Suspense>
      <PeriodLock />
    </Suspense>
  )
}
