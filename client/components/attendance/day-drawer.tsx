"use client"

import { format, parseISO, subMinutes } from "date-fns"
import { CircleAlertIcon, FilePenLineIcon, LockIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import type { ReactNode } from "react"

import { FormAlert } from "@/components/forms/form-alert"
import { StatusPill } from "@/components/status-pill"
import { Button } from "@/components/ui/button"
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import { Skeleton } from "@/components/ui/skeleton"
import { useAttendanceDay } from "@/lib/api/attendance-queries"
import type { AttendanceDay } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { formatClockOn, formatInstant, formatMinutes, formatTimeOfDay } from "@/lib/attendance-format"
import { statusFromApi } from "@/lib/status"

import { RegularizationStatusBadge } from "./regularization-status"

/**
 * The day drawer (§4.4): raw punches, the applied shift and the calculated values of one employee-date,
 * opened over the calendar or register so the user keeps their place. `ownRecord` offers "Request a
 * correction", which only the employee themselves can raise (FR-3.5). With `onRequestCorrection` the
 * correction form opens over the screen instead of linking to My requests (the muster roll, where leaving
 * the grid would lose the user's place); `explainOthers` then says why someone else's day has no action.
 */
export function DayDrawer({
  employeeId,
  date,
  onClose,
  ownRecord,
  today,
  onRequestCorrection,
  explainOthers = false,
  onCloseAutoFocus,
}: {
  employeeId: string | undefined
  date: string | undefined
  onClose: () => void
  ownRecord: boolean
  today: string
  onRequestCorrection?: (date: string) => void
  explainOthers?: boolean
  /** Where focus goes when the drawer closes; by default Radix's choice (the page). */
  onCloseAutoFocus?: (event: Event) => void
}) {
  const t = useTranslations("attendance.day")
  const day = useAttendanceDay(employeeId, date)
  const errorText = useErrorText()
  const open = !!employeeId && !!date

  return (
    <Sheet open={open} onOpenChange={(next) => !next && onClose()}>
      <SheetContent closeLabel={t("close")} aria-describedby={undefined} onCloseAutoFocus={onCloseAutoFocus}>
        <SheetHeader>
          <SheetTitle>{date ? format(parseISO(date), "EEEE, d MMMM yyyy") : ""}</SheetTitle>
          <SheetDescription>
            {day.data ? `${day.data.employee.fullName} · ${day.data.employee.employeeCode}` : " "}
          </SheetDescription>
        </SheetHeader>
        <SheetBody>
          {day.isPending ? (
            <DaySkeleton />
          ) : day.isError ? (
            <FormAlert>
              <p>{errorText(day.error)}</p>
            </FormAlert>
          ) : (
            <DayDetail day={day.data} />
          )}
        </SheetBody>
        {ownRecord && day.data && canRequest(day.data, today) && (
          <SheetFooter>
            {onRequestCorrection ? (
              <Button onClick={() => onRequestCorrection(day.data.date)}>
                <FilePenLineIcon aria-hidden="true" />
                {t("addRegularization")}
              </Button>
            ) : (
              <Button asChild>
                <Link href={`/attendance/requests?new=${day.data.date}`}>
                  <FilePenLineIcon aria-hidden="true" />
                  {t("requestCorrection")}
                </Link>
              </Button>
            )}
          </SheetFooter>
        )}
        {!ownRecord && explainOthers && day.data && day.data.isEmployed && (
          <SheetFooter className="block">
            <Button disabled aria-describedby="day-drawer-correction-hint">
              <FilePenLineIcon aria-hidden="true" />
              {t("addRegularization")}
            </Button>
            <p id="day-drawer-correction-hint" className="mt-1 text-13 text-ink-muted">
              {t("othersCorrection", { name: day.data.employee.fullName })}
            </p>
          </SheetFooter>
        )}
      </SheetContent>
    </Sheet>
  )
}

/** The window's end is exclusive; people read "until 22:00", so show the last minute that still counts. */
function lastMinute(local: string) {
  return format(subMinutes(parseISO(local), 1), "yyyy-MM-dd'T'HH:mm:ss")
}

function canRequest(day: AttendanceDay, today: string) {
  return day.isEmployed && day.date <= today && !day.regularizations.some((r) => r.status === "Pending")
}

function DayDetail({ day }: { day: AttendanceDay }) {
  const t = useTranslations("attendance.day")
  const tStatus = useTranslations("attendance.statusNames")
  const processed = day.processed
  const shift = day.shift

  return (
    <div className="grid gap-3">
      <div className="flex flex-wrap items-center gap-1">
        {processed ? (
          <StatusPill status={statusFromApi[processed.status]} showLabel />
        ) : (
          <span className="rounded-pill border border-rule px-0.5 text-12 font-medium text-ink-muted">{t("notProcessed")}</span>
        )}
        {processed && processed.lateInMinutes > 0 && <StatusPill status="late" showLabel />}
        <span className="text-13 text-ink-muted">
          {day.dayType === "Holiday" ? (day.holidayName ?? tStatus("Holiday")) : t(`dayTypes.${day.dayType}`)}
          {day.isRostered && ` · ${t("rostered")}`}
        </span>
      </div>

      {!day.isEmployed && <p className="text-14 text-ink-muted">{t("notEmployed")}</p>}

      {processed?.hasAnomaly && (
        <div className="flex items-start gap-1 rounded-md border border-danger/20 bg-danger/5 px-1.5 py-1 text-14 text-ink">
          <CircleAlertIcon aria-hidden="true" className="mt-0.25 size-2 shrink-0 text-danger" />
          <p>{processed.anomalyNote ?? t("anomaly")}</p>
        </div>
      )}

      <Section title={t("calculated")}>
        {processed ? (
          <dl className="grid grid-cols-2 gap-1 sm:grid-cols-3">
            <Value label={t("firstIn")} mono value={formatClockOn(processed.firstInLocal, day.date) || "—"} />
            <Value label={t("lastOut")} mono value={formatClockOn(processed.lastOutLocal, day.date) || "—"} />
            <Value label={t("worked")} mono value={formatMinutes(processed.workedMinutes)} />
            <Value label={t("late")} mono value={formatMinutes(processed.lateInMinutes)} />
            <Value label={t("earlyOut")} mono value={formatMinutes(processed.earlyOutMinutes)} />
            <Value label={t("overtime")} mono value={formatMinutes(processed.otMinutes)} />
          </dl>
        ) : (
          <p className="text-14 text-ink-muted">{t("notProcessedBody")}</p>
        )}
        {processed && (
          <p className="mt-1 text-12 text-ink-muted">
            {processed.isRegularized && `${t("regularized")} · `}
            {t("processedAt", { time: formatInstant(processed.processedAtUtc) })}
          </p>
        )}
      </Section>

      <Section title={t("shift")}>
        {shift ? (
          <div className="text-14">
            <p className="font-medium">
              {shift.code} · {shift.name}
            </p>
            <p className="mt-0.25 font-mono text-13 text-ink-muted tabular">
              {formatTimeOfDay(shift.startTime)}–{formatTimeOfDay(shift.endTime)}
              {shift.crossesMidnight && ` ${t("nextDay")}`}
            </p>
            <p className="mt-0.5 text-13 text-ink-muted">
              {t("shiftTerms", { breakMinutes: shift.breakMinutes, grace: shift.graceInMinutes })}
            </p>
          </div>
        ) : (
          <p className="text-14 text-ink-muted">{t("noShift")}</p>
        )}
        <p className="mt-1 text-12 text-ink-muted">
          {t("window", { from: formatClockOn(day.windowStartLocal, day.date), to: formatClockOn(lastMinute(day.windowEndLocal), day.date) })}
        </p>
      </Section>

      <Section title={t("punches", { count: day.punches.length })}>
        {day.punches.length === 0 ? (
          <p className="text-14 text-ink-muted">{t("noPunches")}</p>
        ) : (
          <table className="w-full text-13">
            <caption className="sr-only">{t("punchesCaption")}</caption>
            <thead>
              <tr className="text-left text-12 text-ink-muted">
                <th scope="col" className="py-0.5 font-medium">{t("time")}</th>
                <th scope="col" className="py-0.5 font-medium">{t("direction")}</th>
                <th scope="col" className="py-0.5 font-medium">{t("source")}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-rule-soft">
              {day.punches.map((punch) => (
                <tr key={punch.publicId}>
                  <td className="py-0.75 font-mono tabular">{formatClockOn(punch.punchTimeLocal, day.date)}</td>
                  <td className="py-0.75">{t(`punchTypes.${punch.punchType}`)}</td>
                  <td className="py-0.75 text-ink-muted">
                    {t(`sources.${punch.source}`)}
                    {punch.deviceId && ` · ${punch.deviceId}`}
                    {punch.isWithinGeofence && ` · ${t("inGeofence")}`}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="mt-1 flex items-center gap-0.5 text-12 text-ink-muted">
          <LockIcon aria-hidden="true" className="size-1.5" />
          {t("immutable")}
        </p>
      </Section>

      {day.regularizations.length > 0 && (
        <Section title={t("requests")}>
          <ul className="grid gap-1">
            {day.regularizations.map((request) => (
              <li key={request.publicId} className="rounded-md bg-surface-muted px-1.5 py-1 text-13">
                <div className="flex items-center justify-between gap-1">
                  <span className="font-mono tabular">
                    {formatClockOn(request.requestedInLocal, day.date) || "—"} – {formatClockOn(request.requestedOutLocal, day.date) || "—"}
                  </span>
                  <RegularizationStatusBadge status={request.status} />
                </div>
                <p className="mt-0.5 text-ink-muted">{request.reason}</p>
                {request.approverComment && (
                  <p className="mt-0.5 text-ink-muted">
                    {request.approver?.fullName}: “{request.approverComment}”
                  </p>
                )}
              </li>
            ))}
          </ul>
        </Section>
      )}
    </div>
  )
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section>
      <h3 className="mb-1 text-12 font-semibold tracking-[0.04em] text-ink-muted uppercase">{title}</h3>
      {children}
    </section>
  )
}

function Value({ label, value, mono }: { label: string; value: string; mono?: boolean }) {
  return (
    <div className="rounded-md bg-surface-muted px-1 py-0.75">
      <dt className="text-12 text-ink-muted">{label}</dt>
      <dd className={mono ? "font-mono text-16 font-semibold tabular" : "text-14 font-medium"}>{value}</dd>
    </div>
  )
}

function DaySkeleton() {
  return (
    <div className="grid gap-2" aria-hidden="true">
      <Skeleton className="h-2.5 w-16" />
      <div className="grid grid-cols-3 gap-1">
        {Array.from({ length: 6 }, (_, index) => (
          <Skeleton key={index} className="h-6" />
        ))}
      </div>
      <Skeleton className="h-8" />
      <Skeleton className="h-10" />
    </div>
  )
}
