import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { MyRegularizations } from "@/components/attendance/my-regularizations"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("attendance.requests")
  return { title: t("title") }
}

/** Screen 11, My Regularization Requests: mobile-first, like the other self-service screens. */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <MyRegularizations />
    </Suspense>
  )
}
