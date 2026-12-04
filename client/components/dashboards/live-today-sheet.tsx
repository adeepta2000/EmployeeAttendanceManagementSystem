"use client"

import { format, parseISO } from "date-fns"
import Link from "next/link"
import { useTranslations } from "next-intl"

import { FormAlert } from "@/components/forms/form-alert"
import { useSession } from "@/components/shell/session-context"
import { StatusPill } from "@/components/status-pill"
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import { Skeleton } from "@/components/ui/skeleton"
import { useLiveToday } from "@/lib/api/dashboard-queries"
import type { LiveTodayEmployee } from "@/lib/api/dashboard-types"
import { useErrorText } from "@/lib/api/errors"
import { formatClock, formatTimeOfDay } from "@/lib/attendance-format"
import { Permissions } from "@/lib/permissions"
import type { LiveTodayFilter } from "@/lib/schemas/admin"
import type { AttendanceStatus } from "@/lib/status"

const statusOf: Record<LiveTodayEmployee["state"], AttendanceStatus | null> = {
  Present: "present",
  Absent: "absent",
  OnLeave: "leave",
  Off: "weeklyOff",
  NotYetIn: null,
}

/**
 * The people behind one of today's figures (the dashboards' click-through). Today isn't in the register until
 * tonight's processing, so the figures open this live list instead; it links on to the register for days
 * already processed.
 */
export function LiveTodaySheet({
  kind,
  filter,
  directOnly,
  date,
  onClose,
}: {
  kind: "Company" | "Team"
  filter: LiveTodayFilter | null
  directOnly: boolean
  date: string | undefined
  onClose: () => void
}) {
  const t = useTranslations("dashboards.live")
  const errorText = useErrorText()
  const { can } = useSession()
  const list = useLiveToday(kind, filter, directOnly)
  const people = list.data ?? []
  const canOpenEmployee = can(Permissions.Employee.Read)

  return (
    <Sheet open={filter !== null} onOpenChange={(next) => !next && onClose()}>
      <SheetContent closeLabel={t("close")}>
        <SheetHeader>
          <SheetTitle>{filter ? t(`title.${filter}`) : ""}</SheetTitle>
          <SheetDescription>
            {date ? t("description", { date: format(parseISO(date), "EEEE d MMMM"), count: people.length }) : " "}
          </SheetDescription>
        </SheetHeader>
        <SheetBody>
          {filter && <p className="mb-1.5 text-13 text-ink-muted">{t(`explain.${filter}`)}</p>}
          {list.isError ? (
            <FormAlert>
              <p>{errorText(list.error)}</p>
            </FormAlert>
          ) : list.isPending ? (
            <div className="grid gap-1">
              {Array.from({ length: 6 }, (_, i) => (
                <Skeleton key={i} className="h-6 rounded-md" />
              ))}
            </div>
          ) : people.length === 0 ? (
            <p className="rounded-lg bg-surface-muted p-2 text-center text-14 text-ink-muted">{filter ? t(`empty.${filter}`) : ""}</p>
          ) : (
            <table className="w-full text-14">
              <thead>
                <tr className="border-b border-rule text-left text-12 text-ink-muted">
                  <th scope="col" className="py-0.5 font-medium">
                    {t("employee")}
                  </th>
                  <th scope="col" className="py-0.5 font-medium">
                    {t("status")}
                  </th>
                  <th scope="col" className="py-0.5 text-right font-medium">
                    {t("firstPunch")}
                  </th>
                </tr>
              </thead>
              <tbody>
                {people.map((person) => {
                  const status = statusOf[person.state]
                  return (
                    <tr key={person.employeeId} className="border-b border-rule-soft">
                      <th scope="row" className="py-0.75 pr-1 text-left font-normal">
                        {canOpenEmployee ? (
                          <Link href={`/employees/${person.employeeId}`} className="font-medium text-ink hover:underline">
                            {person.fullName}
                          </Link>
                        ) : (
                          <span className="font-medium text-ink">{person.fullName}</span>
                        )}
                        <span className="block text-12 text-ink-muted">
                          <span className="font-mono">{person.employeeCode}</span>
                          {person.departmentName ? ` · ${person.departmentName}` : ""}
                        </span>
                      </th>
                      <td className="py-0.75 pr-1">
                        <span className="flex flex-wrap items-center gap-0.5">
                          {status ? <StatusPill status={status} /> : <span className="text-12 text-ink-muted">{t("notYetIn")}</span>}
                          {person.isLate && <StatusPill status="late" />}
                        </span>
                      </td>
                      <td className="py-0.75 text-right font-mono text-13 text-ink">
                        {person.firstPunchLocal ? formatClock(person.firstPunchLocal) : "—"}
                        {person.shiftStart && (
                          <span className="block text-12 text-ink-muted">{t("shiftStart", { time: formatTimeOfDay(person.shiftStart) })}</span>
                        )}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          )}
        </SheetBody>
        <SheetFooter>
          <p className="text-13 text-ink-muted">{t("footer")}</p>
          {can(Permissions.Report.View) && (
            <Link href="/attendance/register" className="text-13 font-medium text-brand underline underline-offset-2">
              {t("openRegister")}
            </Link>
          )}
        </SheetFooter>
      </SheetContent>
    </Sheet>
  )
}
