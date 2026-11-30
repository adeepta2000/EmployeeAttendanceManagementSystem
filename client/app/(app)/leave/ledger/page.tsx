import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { LeaveLedger } from "@/components/leave/leave-ledger"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("leave.ledger")
  return { title: t("title") }
}

/** Screen 24, the Leave Ledger: desktop-first, its tables scroll sideways on a small screen (§4.6). */
export default function Page() {
  return (
    <Suspense>
      <LeaveLedger />
    </Suspense>
  )
}
