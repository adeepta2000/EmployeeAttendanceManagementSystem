"use client"

import { CheckCircle2Icon, LoaderCircleIcon, MapPinIcon, MapPinOffIcon, TriangleAlertIcon } from "lucide-react"
import { formatInTimeZone } from "date-fns-tz"
import { useTranslations } from "next-intl"
import { useEffect, useState } from "react"

import { FormAlert } from "@/components/forms/form-alert"
import { Skeleton } from "@/components/ui/skeleton"
import { usePunch } from "@/lib/api/attendance-queries"
import type { Geofence, MyPunchStatus } from "@/lib/api/attendance-types"
import { useErrorText } from "@/lib/api/errors"
import { formatElapsed, formatInstantClock, formatTimeOfDay, secondsSince } from "@/lib/attendance-format"
import { BUSINESS_TIME_ZONE } from "@/lib/dates"
import { cn } from "@/lib/utils"

/**
 * The punch control of §4.4: the server's time in mono at 40px, today's shift, one 160px circular button and
 * the geofence line under it. Punched out, the button says "Punch in"; punched in, the same button says
 * "Punch out" with the time since the in punch counting inside it. The state change is the confirmation:
 * there is no toast, and the line "Punched in at 08:47" stays until the next punch.
 */
export function PunchControl({ status }: { status: MyPunchStatus }) {
  const t = useTranslations("attendance.punch")
  const errorText = useErrorText()
  const punch = usePunch()
  const now = useServerClock(status.serverTimeUtc)
  const geofence = status.workLocation.geofence
  const position = useGeofencePosition(geofence)

  const open = status.openPunch
  const punchedIn = !!open
  const blocked = geofence !== null && position.state !== "inside"

  const onPunch = () => {
    if (punch.isPending || blocked) return
    punch.mutate({
      punchType: punchedIn ? "Out" : "In",
      source: isTouchDevice() ? "Mobile" : "Web",
      // Coordinates only where the workplace has a geofence: elsewhere nothing needs them (FR-3.2).
      latitude: geofence && position.point ? round6(position.point.latitude) : null,
      longitude: geofence && position.point ? round6(position.point.longitude) : null,
    })
  }

  const elapsed = open ? formatElapsed(secondsSince(open.punchTimeUtc, now)) : null
  const shift = status.shift

  return (
    <div className="flex flex-col items-center text-center">
      <p className="font-mono text-40 leading-none font-semibold tracking-[-0.02em] text-ink tabular" aria-live="off">
        {formatInTimeZone(new Date(now), BUSINESS_TIME_ZONE, "hh:mm")}
        <span className="ml-0.5 text-16 font-medium text-ink-muted">{formatInTimeZone(new Date(now), BUSINESS_TIME_ZONE, "a")}</span>
      </p>
      <p className="mt-1 text-14 text-ink-muted">
        {status.dayType === "Holiday"
          ? t("holiday", { name: status.holidayName ?? "" })
          : status.dayType === "WeeklyOff"
            ? t("weeklyOff")
            : shift
              ? t("shiftLine", { code: shift.code, start: formatTimeOfDay(shift.startTime), end: formatTimeOfDay(shift.endTime) })
              : t("noShift")}
      </p>

      <button
        type="button"
        onClick={onPunch}
        disabled={punch.isPending || blocked}
        aria-label={punchedIn ? t("punchOutLabel", { elapsed: elapsed ?? "" }) : t("punchInLabel")}
        className={cn(
          "relative mt-3 flex size-20 flex-col items-center justify-center rounded-full font-heading transition-[background-color,box-shadow,color] duration-300 select-none motion-reduce:transition-none",
          "focus-visible:ring-2 focus-visible:ring-brand focus-visible:ring-offset-4 focus-visible:outline-none",
          "disabled:cursor-not-allowed",
          punchedIn
            ? "bg-surface text-brand shadow-[inset_0_0_0_4px_var(--brand)] hover:bg-brand-soft"
            : "bg-brand text-white shadow-card hover:bg-brand/90",
          blocked && !punchedIn && "bg-rule text-ink-muted shadow-none hover:bg-rule",
          blocked && punchedIn && "text-ink-muted shadow-[inset_0_0_0_4px_var(--rule)] hover:bg-surface",
        )}
      >
        {punch.isPending ? (
          <LoaderCircleIcon aria-hidden="true" className="size-4 animate-spin motion-reduce:animate-none" />
        ) : (
          <>
            <span className="text-20 font-semibold tracking-[0.04em] uppercase">{punchedIn ? t("punchOut") : t("punchIn")}</span>
            {elapsed && <span className="mt-0.5 font-mono text-16 font-medium tabular">{elapsed}</span>}
          </>
        )}
      </button>

      {/* The lasting confirmation: it describes the current state, so it never disappears on its own. */}
      <p className="mt-2 min-h-2.5 text-14 text-ink" role="status">
        {open
          ? t("punchedInAt", { time: formatInstantClock(open.punchTimeUtc) })
          : status.lastPunch?.punchType === "Out"
            ? t("punchedOutAt", { time: formatInstantClock(status.lastPunch.punchTimeUtc) })
            : t("notPunched")}
      </p>

      <GeofenceLine name={status.workLocation.name} geofence={geofence} position={position} />

      {punch.isError && (
        <FormAlert className="mt-2 w-full text-left">
          <p>{errorText(punch.error)}</p>
        </FormAlert>
      )}
    </div>
  )
}

export function PunchControlSkeleton() {
  return (
    <div className="flex flex-col items-center" aria-hidden="true">
      <Skeleton className="h-5 w-18" />
      <Skeleton className="mt-1 h-2 w-16" />
      <Skeleton className="mt-3 size-20 rounded-full" />
      <Skeleton className="mt-2 h-2 w-20" />
    </div>
  )
}

function GeofenceLine({ name, geofence, position }: { name: string; geofence: Geofence | null; position: GeofencePosition }) {
  const t = useTranslations("attendance.punch.geofence")
  const base = "mt-1 flex items-center justify-center gap-0.5 text-13"

  if (!geofence) {
    return (
      <p className={cn(base, "text-ink-muted")}>
        <MapPinIcon aria-hidden="true" className="size-1.75" />
        {t("none", { name })}
      </p>
    )
  }

  switch (position.state) {
    case "locating":
      return (
        <p className={cn(base, "text-ink-muted")}>
          <LoaderCircleIcon aria-hidden="true" className="size-1.75 animate-spin motion-reduce:animate-none" />
          {t("locating", { name })}
        </p>
      )
    case "inside":
      return (
        <p className={cn(base, "font-medium text-present")}>
          <CheckCircle2Icon aria-hidden="true" className="size-1.75" />
          {t("inside", { name })}
        </p>
      )
    case "outside":
      return (
        <p className={cn(base, "text-danger")}>
          <TriangleAlertIcon aria-hidden="true" className="size-1.75 shrink-0" />
          {t("outside", { name, distance: formatDistance(position.distance ?? 0), radius: geofence.radiusMeters })}
        </p>
      )
    case "denied":
      return (
        <p className={cn(base, "text-danger")}>
          <MapPinOffIcon aria-hidden="true" className="size-1.75 shrink-0" />
          {t("denied", { name })}
        </p>
      )
    default:
      return (
        <p className={cn(base, "text-danger")}>
          <MapPinOffIcon aria-hidden="true" className="size-1.75 shrink-0" />
          {t("unavailable", { name })}
        </p>
      )
  }
}

/** The server's clock, ticking once a second: the device's offset from it is measured once per status fetch. */
function useServerClock(serverTimeUtc: string) {
  const [now, setNow] = useState(() => Date.parse(serverTimeUtc))
  useEffect(() => {
    const offset = Date.parse(serverTimeUtc) - Date.now()
    const tick = () => setNow(Date.now() + offset)
    tick()
    const timer = setInterval(tick, 1000)
    return () => clearInterval(timer)
  }, [serverTimeUtc])
  return now
}

type GeofencePosition = {
  state: "locating" | "inside" | "outside" | "denied" | "unavailable"
  point?: { latitude: number; longitude: number }
  distance?: number
}

/**
 * Watches the device's position while the screen is open, only when the workplace has a geofence. The check
 * here is a courtesy that explains a refusal before it happens; the API checks the punch itself (FR-3.2).
 */
function useGeofencePosition(geofence: Geofence | null): GeofencePosition {
  const [position, setPosition] = useState<GeofencePosition>({ state: "locating" })
  // Primitives, so a refetched status with the same geofence doesn't restart the watch.
  const latitude = geofence?.latitude
  const longitude = geofence?.longitude
  const radius = geofence?.radiusMeters

  useEffect(() => {
    if (latitude === undefined || longitude === undefined || radius === undefined) return
    if (typeof navigator === "undefined" || !navigator.geolocation) {
      // eslint-disable-next-line react-hooks/set-state-in-effect -- the browser has no geolocation at all
      setPosition({ state: "unavailable" })
      return
    }
    const id = navigator.geolocation.watchPosition(
      ({ coords }) => {
        const point = { latitude: coords.latitude, longitude: coords.longitude }
        const distance = haversineMeters(point, { latitude, longitude })
        setPosition({ state: distance <= radius ? "inside" : "outside", point, distance })
      },
      (error) => setPosition({ state: error.code === error.PERMISSION_DENIED ? "denied" : "unavailable" }),
      { enableHighAccuracy: true, maximumAge: 15_000, timeout: 20_000 },
    )
    return () => navigator.geolocation.clearWatch(id)
  }, [latitude, longitude, radius])

  return geofence ? position : { state: "inside" }
}

/** Great-circle distance in metres, as the API's Geofence.DistanceMeters. */
function haversineMeters(a: { latitude: number; longitude: number }, b: { latitude: number; longitude: number }) {
  const radians = (degrees: number) => (degrees * Math.PI) / 180
  const dLat = radians(b.latitude - a.latitude)
  const dLon = radians(b.longitude - a.longitude)
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(radians(a.latitude)) * Math.cos(radians(b.latitude)) * Math.sin(dLon / 2) ** 2
  return 2 * 6_371_000 * Math.asin(Math.sqrt(h))
}

function formatDistance(meters: number) {
  return meters >= 1000 ? `${(meters / 1000).toFixed(1)} km` : `${Math.round(meters)} m`
}

const round6 = (value: number) => Math.round(value * 1e6) / 1e6

function isTouchDevice() {
  return typeof window !== "undefined" && window.matchMedia("(pointer: coarse)").matches
}
