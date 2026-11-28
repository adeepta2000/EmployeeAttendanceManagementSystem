import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { RegularizationQueue } from "@/components/attendance/regularization-queue"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("attendance.queue")
  return { title: t("title") }
}

/** Screen 22, the Regularization Queue: desktop-first, cards on a phone. */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <RegularizationQueue />
    </Suspense>
  )
}
