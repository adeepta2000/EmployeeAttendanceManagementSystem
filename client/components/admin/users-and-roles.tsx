"use client"

import { useTranslations } from "next-intl"

import { PageHeader } from "@/components/page-header"
import { usersParamsSchema } from "@/lib/schemas/admin"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { PermissionMatrix } from "./permission-matrix"
import { UserList } from "./user-list"

/**
 * Screen 33, Users & Roles (FR-8.1, FR-8.2): login accounts on one tab, the role × permission matrix on the
 * other. Separation of duties (§2.6) holds throughout: nobody changes their own roles or status, or adds
 * permissions to a role they hold; the API refuses either, and the screen says why before anyone tries.
 */
export function UsersAndRoles() {
  const t = useTranslations("admin.users")
  const [params, setParams] = useUrlState(usersParamsSchema)

  return (
    <div className="flex h-full flex-col">
      <PageHeader title={t("title")} description={t(params.tab === "users" ? "descriptionUsers" : "descriptionRoles")}>
        <div role="tablist" aria-label={t("title")} className="flex gap-0.5">
          {(["users", "roles"] as const).map((tab) => {
            const active = params.tab === tab
            return (
              <button
                key={tab}
                type="button"
                role="tab"
                aria-selected={active}
                aria-controls={`panel-${tab}`}
                id={`tab-${tab}`}
                onClick={() => setParams({ tab, page: 1, selected: undefined })}
                className={cn(
                  "flex h-4.5 items-center rounded-full px-1.75 text-14 font-medium transition-colors",
                  active ? "bg-on-band font-semibold text-ink" : "text-on-band-soft not-aria-selected:hover:bg-band-hover hover:text-on-band",
                )}
              >
                {t(`tabs.${tab}`)}
              </button>
            )
          })}
        </div>
      </PageHeader>
      <div role="tabpanel" id={`panel-${params.tab}`} aria-labelledby={`tab-${params.tab}`} className="flex min-h-0 flex-1 flex-col">
        {params.tab === "users" ? <UserList params={params} setParams={setParams} /> : <PermissionMatrix />}
      </div>
    </div>
  )
}
