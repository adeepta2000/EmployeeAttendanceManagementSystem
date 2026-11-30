"use client"

import { useTranslations } from "next-intl"
import { useCallback, useEffect, useRef, useState } from "react"
import { toast } from "sonner"

import { useErrorText } from "@/lib/api/errors"

/** §4.4: "Approve is optimistic: the row animates out immediately, with an undo toast for 5 seconds." */
export const UNDO_WINDOW_MS = 5000

export type DeferredDecision = {
  id: string
  /** Who it was for, to name them if the decision then fails. */
  label: string
  /** Sends the decision. `keepalive` lets it finish when the page is being closed. */
  send: (keepalive: boolean) => Promise<unknown>
}

type Batch = { timer: ReturnType<typeof setTimeout>; items: DeferredDecision[] }

/**
 * Optimistic approvals with undo. A decision hides its rows at once (they animate out) but is only sent
 * when the undo window closes, so Undo is a real undo: nothing reached the server. Leaving the screen, or
 * closing the tab, sends whatever is still waiting, so a decision is never silently lost. A decision the
 * API refuses (decided by someone else meanwhile, a locked month) brings its row back with the reason.
 */
export function useDeferredDecisions(refresh: () => Promise<unknown>) {
  const t = useTranslations("approvals.undo")
  const errorText = useErrorText()
  const [hidden, setHidden] = useState<ReadonlySet<string>>(() => new Set())
  const batches = useRef(new Map<string, Batch>())
  const refreshRef = useRef(refresh)
  useEffect(() => {
    refreshRef.current = refresh
  }, [refresh])

  const show = useCallback((ids: string[]) => {
    setHidden((current) => {
      const next = new Set(current)
      for (const id of ids) next.delete(id)
      return next
    })
  }, [])

  const commit = useCallback(
    async (batchId: string, keepalive: boolean) => {
      const batch = batches.current.get(batchId)
      if (!batch) return
      batches.current.delete(batchId)
      clearTimeout(batch.timer)
      toast.dismiss(batchId)

      const results = await Promise.allSettled(batch.items.map((item) => item.send(keepalive)))
      if (keepalive) return // The page is going away; nobody is left to show anything to.

      for (const [index, item] of batch.items.entries()) {
        const result = results[index]!
        if (result.status === "rejected") toast.error(t("failed", { name: item.label, reason: errorText(result.reason) }))
      }
      // Refetch first, so the decided rows are gone from the data before they stop being hidden; a refused
      // one is still there and comes back.
      await refreshRef.current().catch(() => undefined)
      show(batch.items.map((item) => item.id))
    },
    [errorText, show, t],
  )

  const undo = useCallback(
    (batchId: string) => {
      const batch = batches.current.get(batchId)
      if (!batch) return
      clearTimeout(batch.timer)
      batches.current.delete(batchId)
      show(batch.items.map((item) => item.id))
      toast(t("undone"), { duration: 2000 })
    },
    [show, t],
  )

  /** Hides the rows now and sends the decisions when the undo window closes. */
  const decide = useCallback(
    (items: DeferredDecision[], message: string) => {
      if (items.length === 0) return
      const batchId = crypto.randomUUID()
      setHidden((current) => new Set([...current, ...items.map((item) => item.id)]))
      batches.current.set(batchId, { items, timer: setTimeout(() => void commit(batchId, false), UNDO_WINDOW_MS) })
      toast.success(message, {
        id: batchId,
        duration: UNDO_WINDOW_MS,
        action: { label: t("undo"), onClick: () => undo(batchId) },
      })
    },
    [commit, t, undo],
  )

  // Leaving the screen or closing the tab sends what is still waiting. The effect runs once (the commit
  // function is read through a ref), so a re-render never flushes a decision before its window closes.
  const commitRef = useRef(commit)
  useEffect(() => {
    commitRef.current = commit
  }, [commit])
  useEffect(() => {
    const pending = batches.current
    const flush = () => {
      for (const batchId of [...pending.keys()]) void commitRef.current(batchId, true)
    }
    window.addEventListener("pagehide", flush)
    return () => {
      window.removeEventListener("pagehide", flush)
      flush()
    }
  }, [])

  return { hidden, decide }
}
