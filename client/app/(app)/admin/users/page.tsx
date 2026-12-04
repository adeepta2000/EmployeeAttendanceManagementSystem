import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { DesktopOnly } from "@/components/desktop-only"
import { UsersAndRoles } from "@/components/admin/users-and-roles"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("admin.users")
  return { title: t("title") }
}

/** Screen 33, Users & Roles (FR-8.1, FR-8.2): accounts and the permission matrix. Desktop only (§4.6). */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <DesktopOnly>
      <Suspense>
        <UsersAndRoles />
      </Suspense>
    </DesktopOnly>
  )
}
