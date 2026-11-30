import { format, isSameMonth, isSameYear, parseISO } from "date-fns"

// Display helpers for leave. Dates are calendar dates (`yyyy-MM-dd`), never instants, so no time zone applies.

/** A leave range, as short as stays unambiguous: `12 Sep 2026`, `12–14 Sep 2026`, `30 Sep – 2 Oct 2026`. */
export function formatLeaveRange(from: string, to: string, options: { year?: boolean } = {}): string {
  const start = parseISO(from)
  const end = parseISO(to)
  const year = options.year ?? true
  const tail = year ? " yyyy" : ""
  if (from === to) return format(start, `EEE d MMM${tail}`)
  if (isSameMonth(start, end)) return `${format(start, "d")}–${format(end, `d MMM${tail}`)}`
  if (isSameYear(start, end)) return `${format(start, "d MMM")} – ${format(end, `d MMM${tail}`)}`
  return `${format(start, "d MMM yyyy")} – ${format(end, "d MMM yyyy")}`
}

/** Days as a number for display: 3, 2.5, 0.5, −1.25 (balances and adjustments keep two decimals). */
export function formatDayCount(days: number): string {
  const rounded = Math.round(days * 100) / 100
  const text = Number.isInteger(rounded) ? String(rounded) : rounded.toFixed(2).replace(/0$/, "")
  return text.replace("-", "−")
}

/** Initials for the avatar that stands in for a photo (the system stores none). */
export function initials(fullName: string): string {
  const parts = fullName.trim().split(/\s+/)
  return ((parts[0]?.[0] ?? "") + (parts.length > 1 ? (parts[parts.length - 1]?.[0] ?? "") : "")).toUpperCase()
}
