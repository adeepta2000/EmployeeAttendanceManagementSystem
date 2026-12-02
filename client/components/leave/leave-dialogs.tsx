"use client"

import { useTranslations } from "next-intl"
import { useId, useState } from "react"

import { FormAlert } from "@/components/forms/form-alert"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Textarea } from "@/components/ui/textarea"
import { useErrorText, useMessageText } from "@/lib/api/errors"
import { useLeaveMutations } from "@/lib/api/leave-queries"
import type { LeaveApplication } from "@/lib/api/leave-types"
import { formatLeaveRange } from "@/lib/leave-format"
import { LEAVE_COMMENT_MAX } from "@/lib/schemas/leave"

import { DayCount } from "./leave-bits"

/** A reason box: required ones say so and are announced when left empty (§4.5, §4.7). */
/** A typed reason (§4.5): labelled, with its error linked and Ctrl/Cmd+Enter to send. Shared by the decision dialogs. */
export function ReasonBox({
  label,
  value,
  onChange,
  required,
  error,
  autoFocus,
  onSubmitShortcut,
  maxLength = LEAVE_COMMENT_MAX,
}: {
  label: string
  value: string
  onChange: (value: string) => void
  required: boolean
  error: string | undefined
  autoFocus?: boolean
  onSubmitShortcut?: () => void
  maxLength?: number
}) {
  const id = useId()
  return (
    <div className="grid gap-0.5">
      <label htmlFor={id} className="text-14 font-medium">
        {label}
        {required && (
          <span aria-hidden="true" className="text-danger">
            {" "}
            *
          </span>
        )}
      </label>
      <Textarea
        id={id}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        onKeyDown={(event) => {
          // Ctrl/Cmd+Enter sends, so a keyboard-only reviewer never has to reach for the mouse.
          if (event.key === "Enter" && (event.ctrlKey || event.metaKey) && onSubmitShortcut) {
            event.preventDefault()
            onSubmitShortcut()
          }
        }}
        maxLength={maxLength}
        rows={3}
        autoFocus={autoFocus}
        aria-invalid={!!error}
        aria-describedby={error ? `${id}-error` : undefined}
        aria-required={required || undefined}
      />
      {error && (
        <p id={`${id}-error`} role="alert" className="text-13 text-danger">
          {error}
        </p>
      )}
    </div>
  )
}

/**
 * Withdraw a pending application, or cancel approved leave (FR-6.7): the days go back to the balance, and
 * for approved leave the dates are recalculated. Cancelling approved leave needs a reason.
 */
export function CancelLeaveDialog({ application, onClose }: { application: LeaveApplication; onClose: () => void }) {
  const t = useTranslations("leave.cancel")
  const errorText = useErrorText()
  const { cancel } = useLeaveMutations()
  const [reason, setReason] = useState("")
  const [touched, setTouched] = useState(false)
  const approved = application.status === "Approved"
  const missing = approved && !reason.trim()

  const submit = async () => {
    setTouched(true)
    if (missing) return
    try {
      await cancel.mutateAsync({ id: application.publicId, reason: reason.trim() || null })
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[480px]">
        <DialogHeader>
          <DialogTitle>{approved ? t("approvedTitle") : t("pendingTitle")}</DialogTitle>
          <DialogDescription>
            {application.leaveType.name} · {formatLeaveRange(application.fromDate, application.toDate)} ·{" "}
            <DayCount days={application.totalDays} />
          </DialogDescription>
        </DialogHeader>
        <p className="text-14 text-ink-muted">{approved ? t("approvedEffect") : t("pendingEffect")}</p>
        <ReasonBox
          label={approved ? t("reasonRequired") : t("reasonOptional")}
          value={reason}
          onChange={setReason}
          required={approved}
          error={touched && missing ? t("reasonMissing") : undefined}
          onSubmitShortcut={submit}
        />
        {cancel.isError && (
          <FormAlert>
            <p>{errorText(cancel.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("keep")}
          </Button>
          <Button variant="destructive" onClick={submit} disabled={cancel.isPending}>
            {approved ? t("confirmApproved") : t("confirmPending")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/**
 * Reject one application: a typed reason is required (§4.5). It goes to the applicant and stays on the
 * application's trail; the reserved days go back to the balance.
 */
export function RejectLeaveDialog({
  application,
  onClose,
  onRejected,
}: {
  application: LeaveApplication
  onClose: () => void
  onRejected?: () => void
}) {
  const t = useTranslations("leave.reject")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { reject } = useLeaveMutations()
  const [comment, setComment] = useState("")
  const [touched, setTouched] = useState(false)
  const missing = !comment.trim()

  const submit = async () => {
    setTouched(true)
    if (missing) return
    try {
      await reject.mutateAsync({ id: application.publicId, comment: comment.trim() })
      onRejected?.()
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[480px]">
        <DialogHeader>
          <DialogTitle>{t("title")}</DialogTitle>
          <DialogDescription>
            {application.employee.fullName} · {application.leaveType.name} ·{" "}
            {formatLeaveRange(application.fromDate, application.toDate)} · <DayCount days={application.totalDays} />
          </DialogDescription>
        </DialogHeader>
        <p className="text-14 text-ink-muted">{t("effect")}</p>
        <ReasonBox
          label={t("reason")}
          value={comment}
          onChange={setComment}
          required
          autoFocus
          error={touched && missing ? messageText("validation.rejectReason") : undefined}
          onSubmitShortcut={submit}
        />
        {reject.isError && (
          <FormAlert>
            <p>{errorText(reject.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button variant="destructive" onClick={submit} disabled={reject.isPending}>
            {t("confirm")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
