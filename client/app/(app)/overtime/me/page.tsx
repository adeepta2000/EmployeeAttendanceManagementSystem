import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { MyOvertime } from "@/components/overtime/my-overtime"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("overtime.mine")
  return { title: t("title") }
}

/** Screen 10, My Overtime: mobile-first, like the other self-service screens (§4.6). */
export default function Page() {
  // The month, view and filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <MyOvertime />
    </Suspense>
  )
}
