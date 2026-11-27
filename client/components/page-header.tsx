import type { ComponentProps, ReactNode } from "react"

import { cn } from "@/lib/utils"

/**
 * A screen's title block on the teal band: the title (Outfit, 36px) and description on the left, its
 * actions on the right, and optional tabs below. It continues the shell's band; the screen's first card
 * (PagePanel or PageBody) overlaps its lower edge, which is what the bottom padding leaves room for.
 * Default buttons in `actions` turn lime here and outline buttons translucent (data-surface="dark").
 */
export function PageHeader({
  title,
  description,
  actions,
  eyebrow,
  className,
  children,
}: {
  title: ReactNode
  description?: ReactNode
  actions?: ReactNode
  /** A line above the title: a back link, or the section name. */
  eyebrow?: ReactNode
  className?: string
  children?: ReactNode
}) {
  return (
    <div data-surface="dark" className={cn("shrink-0 bg-band px-2 pt-2 pb-10 md:px-4", className)}>
      {eyebrow && <div className="mb-1 text-13 font-medium text-on-band-muted">{eyebrow}</div>}
      <div className="flex flex-wrap items-end justify-between gap-2">
        <div className="min-w-0">
          <h1 className="font-heading text-36 font-semibold tracking-[-0.02em] text-on-band">{title}</h1>
          {description && <div className="mt-0.5 max-w-[760px] text-14 text-on-band-muted">{description}</div>}
        </div>
        {actions && <div className="flex shrink-0 flex-wrap items-center gap-1">{actions}</div>}
      </div>
      {children && <div className="mt-2">{children}</div>}
    </div>
  )
}

/**
 * The screen's main card, overlapping the band. It fills the rest of the screen by default, so a list
 * scrolls inside it with its header row in view; pass `fill={false}` for content of its own height.
 * overflow-clip rounds the corners without becoming a scroll container, so sticky children still stick.
 */
export function PagePanel({ className, fill = true, ...props }: ComponentProps<"div"> & { fill?: boolean }) {
  return (
    <div
      className={cn(
        "relative z-10 mx-2 -mt-7 mb-2 flex min-h-0 flex-col overflow-clip rounded-card bg-surface shadow-card md:mx-4 md:mb-4",
        fill && "flex-1",
        className,
      )}
      {...props}
    />
  )
}

/** Several cards (or a card and a sidebar card) overlapping the band, laid out by the screen. */
export function PageBody({ className, ...props }: ComponentProps<"div">) {
  return <div className={cn("relative z-10 mx-2 -mt-7 mb-2 md:mx-4 md:mb-4", className)} {...props} />
}

/** The search and filter row along the top of a PagePanel. */
export const panelToolbarClass = "flex flex-wrap items-center gap-1 border-b border-rule-soft px-2 py-1.5"

/** A title for a card ("Personal details", "Preview"). */
export function CardTitle({ className, ...props }: ComponentProps<"h2">) {
  return <h2 className={cn("font-heading text-20 font-semibold text-ink", className)} {...props} />
}
