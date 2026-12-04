"use client"

import { useTranslations } from "next-intl"

import { PageBody, PageHeader } from "@/components/page-header"
import { useCompanyDashboard } from "@/lib/api/dashboard-queries"

import { DashboardView } from "./dashboard-view"

/** Screen 18, the HR dashboard (spec §4.4): the whole company, four questions above the fold. */
export function HrDashboard() {
  const t = useTranslations("dashboards")
  const dashboard = useCompanyDashboard()
  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("company.title")}
        description={dashboard.data ? t("company.description", { headcount: dashboard.data.headcount }) : t("company.intro")}
      />
      <PageBody>
        <DashboardView kind="Company" dashboard={dashboard.data} isLoading={dashboard.isPending} error={dashboard.error} />
      </PageBody>
    </div>
  )
}
