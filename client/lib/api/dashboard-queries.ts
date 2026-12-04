"use client"

import { useQuery } from "@tanstack/react-query"

import type { LiveTodayFilter } from "@/lib/schemas/admin"

import { backend } from "./client"
import type { Dashboard, LiveTodayEmployee } from "./dashboard-types"

// The dashboards (screens 12 and 18). Today's figures are live from the punches, so they refresh every
// minute while the screen is open; the trend and attention parts change once a night and ride along.

export const dashboardKeys = {
  company: ["dashboards", "company"] as const,
  team: (directOnly: boolean) => ["dashboards", "team", directOnly] as const,
  today: (kind: "Company" | "Team", filter: LiveTodayFilter, directOnly: boolean) =>
    ["dashboards", "today", kind, filter, directOnly] as const,
}

const REFRESH_MS = 60_000

export function useCompanyDashboard() {
  return useQuery({
    queryKey: dashboardKeys.company,
    queryFn: ({ signal }) => backend.get<Dashboard>("dashboards/company", undefined, signal),
    refetchInterval: REFRESH_MS,
  })
}

export function useTeamDashboard(directOnly: boolean) {
  return useQuery({
    queryKey: dashboardKeys.team(directOnly),
    queryFn: ({ signal }) => backend.get<Dashboard>("dashboards/team", { directOnly }, signal),
    refetchInterval: REFRESH_MS,
  })
}

/** The people behind one of today's figures (the click-through); fetched when the drawer opens. */
export function useLiveToday(kind: "Company" | "Team", filter: LiveTodayFilter | null, directOnly: boolean) {
  return useQuery({
    queryKey: dashboardKeys.today(kind, filter ?? "Present", directOnly),
    queryFn: ({ signal }) => backend.get<LiveTodayEmployee[]>("dashboards/today", { kind, filter: filter!, directOnly }, signal),
    enabled: filter !== null,
  })
}
