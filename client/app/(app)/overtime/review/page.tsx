import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { OtReview } from "@/components/overtime/ot-review"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("overtime.review")
  return { title: t("title") }
}

/** Screen 23, OT Review: exceptions first; desktop-first, cards on a phone. */
export default function Page() {
  // The month, view and filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <OtReview />
    </Suspense>
  )
}
