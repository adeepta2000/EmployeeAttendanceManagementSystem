"use client"

import { SearchIcon } from "lucide-react"
import { useEffect, useState } from "react"

import { Input } from "@/components/ui/input"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select"

const ALL = "__all__"

/** Search by code or name. Typing updates the URL after a pause, replacing rather than adding history. */
export function SearchBox({
  value,
  onChange,
  label,
  placeholder,
}: {
  value: string
  onChange: (value: string) => void
  label: string
  placeholder: string
}) {
  const [text, setText] = useState(value)

  // Follow the URL when it changes from elsewhere (back button, "Clear filters").
  // Keeps what was typed (trailing space included) when the URL merely caught up with it.
  // eslint-disable-next-line react-hooks/set-state-in-effect -- mirrors external state into the input
  useEffect(() => setText((current) => (current.trim() === value ? current : value)), [value])

  useEffect(() => {
    if (text.trim() === value) return
    const timer = setTimeout(() => onChange(text.trim()), 300)
    return () => clearTimeout(timer)
  }, [text, value, onChange])

  return (
    <div className="relative w-full max-w-[280px]">
      <SearchIcon aria-hidden="true" className="pointer-events-none absolute top-1/2 left-1 size-2 -translate-y-1/2 text-ink-muted" />
      <Input
        type="search"
        value={text}
        onChange={(event) => setText(event.target.value)}
        placeholder={placeholder}
        aria-label={label}
        maxLength={100}
        className="pl-4"
      />
    </div>
  )
}

/** A filter with an "all" choice that clears it. */
export function FilterSelect({
  label,
  allLabel,
  value,
  onChange,
  options,
  className = "max-w-24 min-w-14",
}: {
  label: string
  allLabel: string
  value: string | undefined
  onChange: (value: string | undefined) => void
  options: { value: string; label: string }[]
  className?: string
}) {
  return (
    <Select value={value ?? ALL} onValueChange={(next) => onChange(next === ALL ? undefined : next)}>
      <SelectTrigger aria-label={label} className={className}>
        {/* Explicit text: Radix only fills SelectValue in after its items mount, which leaves a blank trigger. */}
        <SelectValue>{options.find((option) => option.value === value)?.label ?? allLabel}</SelectValue>
      </SelectTrigger>
      <SelectContent position="popper">
        <SelectItem value={ALL}>{allLabel}</SelectItem>
        {options.map((option) => (
          <SelectItem key={option.value} value={option.value}>
            {option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}
