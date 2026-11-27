import { cn } from "@/lib/utils"

/** The product mark: a lime tile with the initial, plus the name unless `compact`. Sits on the teal band. */
export function BrandMark({ name, compact, className }: { name: string; compact?: boolean; className?: string }) {
  return (
    <span className={cn("flex items-center gap-1.25 font-heading font-semibold text-on-band", className)}>
      <span
        aria-hidden="true"
        className="grid size-5 shrink-0 place-items-center rounded-md bg-lime font-heading text-20 font-bold text-lime-ink"
      >
        N
      </span>
      <span className={cn("truncate text-16", compact && "sr-only")}>{name}</span>
    </span>
  )
}
