import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { MusterRoll } from "@/components/reports/muster-roll"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("reports.muster")
  return { title: t("title") }
}

/** Screen 20, the Monthly Muster Roll (§4.4): desktop-first, a card per employee on a phone (§4.6). */
export default function Page() {
  // The month and filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <MusterRoll />
    </Suspense>
  )
}
