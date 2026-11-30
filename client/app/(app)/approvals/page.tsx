import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { ApprovalsInbox } from "@/components/approvals/approvals-inbox"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("approvals")
  return { title: t("title") }
}

/**
 * Screens 14 and 15, the Approvals Inbox with its detail: responsive (§4.6): master-detail on a desktop, one
 * column with the detail as a full-screen sheet on a phone.
 */
export default function Page() {
  // The open tab and row live in the URL (useSearchParams).
  return (
    <Suspense>
      <ApprovalsInbox />
    </Suspense>
  )
}
