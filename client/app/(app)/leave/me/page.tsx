import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { MyLeave } from "@/components/leave/my-leave"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("leave.mine")
  return { title: t("title") }
}

/** Screen 8, My Leave: mobile-first, like the other self-service screens (§4.6). */
export default function Page() {
  // The year and status filter live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <MyLeave />
    </Suspense>
  )
}
