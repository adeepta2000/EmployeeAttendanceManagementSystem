import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { OtAuthorization } from "@/components/overtime/ot-authorization"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("overtime.authorize")
  return { title: t("title") }
}

/** Screen 17, Team OT Authorization (FR-5.5): responsive; the form and the list stack on a phone. */
export default function Page() {
  // The month, view and filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <OtAuthorization />
    </Suspense>
  )
}
