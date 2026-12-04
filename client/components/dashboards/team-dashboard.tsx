"use client"

import { useTranslations } from "next-intl"

import { PageBody, PageHeader } from "@/components/page-header"
import { useTeamDashboard } from "@/lib/api/dashboard-queries"
import { teamDashboardParamsSchema } from "@/lib/schemas/admin"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { DashboardView } from "./dashboard-view"

/**
 * Screen 12, the team dashboard: today's present / absent / late / on leave for the manager's direct reports,
 * with the same trend, departments and attention as HR's. A toggle widens it to the whole reporting tree.
 */
export function TeamDashboard() {
  const t = useTranslations("dashboards")
  const [params, setParams] = useUrlState(teamDashboardParamsSchema)
  const directOnly = params.scope === "direct"
  const dashboard = useTeamDashboard(directOnly)

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("team.title")}
        description={
          dashboard.data
            ? t(directOnly ? "team.descriptionDirect" : "team.descriptionTree", { headcount: dashboard.data.headcount })
            : t("team.intro")
        }
        actions={
          <div role="radiogroup" aria-label={t("team.scopeLabel")} className="flex rounded-md border border-band-line p-0.25">
            {(["direct", "tree"] as const).map((scope) => (
              <button
                key={scope}
                type="button"
                role="radio"
                aria-checked={params.scope === scope}
                onClick={() => setParams({ scope }, { replace: true })}
                className={cn(
                  "h-4 rounded-sm px-1.25 text-13 font-medium transition-colors",
                  params.scope === scope ? "bg-lime text-lime-ink" : "text-on-band-soft not-aria-checked:hover:bg-band-hover hover:text-on-band",
                )}
              >
                {t(`team.scope.${scope}`)}
              </button>
            ))}
          </div>
        }
      />
      <PageBody>
        {dashboard.data?.headcount === 0 && !dashboard.isFetching ? (
          <p className="rounded-card bg-surface p-3 text-center text-14 text-ink-muted shadow-card">{t("team.empty")}</p>
        ) : (
          <DashboardView kind="Team" directOnly={directOnly} dashboard={dashboard.data} isLoading={dashboard.isPending} error={dashboard.error} />
        )}
      </PageBody>
    </div>
  )
}
