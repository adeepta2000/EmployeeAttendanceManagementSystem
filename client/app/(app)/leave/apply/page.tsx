import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { ApplyLeave } from "@/components/leave/apply-leave"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("leave.apply")
  return { title: t("title") }
}

/** Screen 9, Apply for Leave: mobile-first (§4.6), with the live calculation panel of §4.4. */
export default function Page() {
  // A leave type and dates may come prefilled in the URL (useSearchParams).
  return (
    <Suspense>
      <ApplyLeave />
    </Suspense>
  )
}
