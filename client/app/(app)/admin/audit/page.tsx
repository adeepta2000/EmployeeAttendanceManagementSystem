import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { DesktopOnly } from "@/components/desktop-only"
import { AuditLog } from "@/components/admin/audit-log"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("admin.audit")
  return { title: t("title") }
}

/** Screen 35, Audit Log (FR-12.2): every recorded change with its old and new values. Desktop only (§4.6). */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <DesktopOnly>
      <Suspense>
        <AuditLog />
      </Suspense>
    </DesktopOnly>
  )
}
