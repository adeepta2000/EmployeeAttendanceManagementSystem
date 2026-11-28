import { differenceInSeconds, format, isValid, parseISO } from "date-fns"
import { formatInTimeZone } from "date-fns-tz"

import { BUSINESS_TIME_ZONE } from "@/lib/dates"

// Display helpers for times and durations. Local times from the API are Asia/Dhaka wall-clock text
// (`2026-11-28T08:47:00`), formatted as they are; instants (`…Z`) are converted to Asia/Dhaka. Never raw
// Date arithmetic (§2.4).

/** `08:47` from a local wall-clock date-time. */
export function formatClock(local: string | null | undefined): string {
  if (!local) return ""
  const date = parseISO(local)
  return isValid(date) ? format(date, "HH:mm") : ""
}

/** `08:47` (and `+1` when it falls on the next date) from a local date-time, relative to the attendance date. */
export function formatClockOn(local: string | null | undefined, attendanceDate: string): string {
  if (!local) return ""
  const clock = formatClock(local)
  return local.slice(0, 10) > attendanceDate ? `${clock} +1` : clock
}

/** `08:47` in Asia/Dhaka from a UTC instant. */
export function formatInstantClock(utc: string | null | undefined): string {
  if (!utc) return ""
  return formatInTimeZone(parseISO(utc), BUSINESS_TIME_ZONE, "HH:mm")
}

/** `28 Nov 2026, 08:47` in Asia/Dhaka from a UTC instant. */
export function formatInstant(utc: string | null | undefined): string {
  if (!utc) return ""
  return formatInTimeZone(parseISO(utc), BUSINESS_TIME_ZONE, "dd MMM yyyy, HH:mm")
}

/** `8h 05m`, `45m`, `0m`: a duration in minutes, as the summary tiles and register show it. */
export function formatMinutes(minutes: number): string {
  if (minutes <= 0) return "0m"
  const hours = Math.floor(minutes / 60)
  const rest = minutes % 60
  if (hours === 0) return `${rest}m`
  return `${hours}h ${String(rest).padStart(2, "0")}m`
}

/** `02:14:07` from a span of seconds. */
export function formatElapsed(seconds: number): string {
  const safe = Math.max(0, Math.floor(seconds))
  const h = Math.floor(safe / 3600)
  const m = Math.floor((safe % 3600) / 60)
  const s = safe % 60
  return [h, m, s].map((part) => String(part).padStart(2, "0")).join(":")
}

/** Seconds between a UTC instant and `nowMs` (epoch milliseconds, already corrected to the server's clock). */
export function secondsSince(utc: string, nowMs: number): number {
  return differenceInSeconds(new Date(nowMs), parseISO(utc))
}

/** `HH:mm` from the API's `HH:mm:ss` time of day. */
export function formatTimeOfDay(time: string | null | undefined): string {
  return time ? time.slice(0, 5) : ""
}
