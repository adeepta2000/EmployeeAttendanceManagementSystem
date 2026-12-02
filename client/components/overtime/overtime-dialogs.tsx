"use client"

import { format, parseISO } from "date-fns"
import { useTranslations } from "next-intl"
import { useState } from "react"

import { FormAlert } from "@/components/forms/form-alert"
import { ReasonBox } from "@/components/leave/leave-dialogs"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Input } from "@/components/ui/input"
import { useErrorText, useMessageText } from "@/lib/api/errors"
import { useOvertimeAuthorizationMutations, useOvertimeRecordMutations } from "@/lib/api/overtime-queries"
import type { OvertimeAuthorization, OvertimeRecord } from "@/lib/api/overtime-types"
import { formatMinutes } from "@/lib/overtime-format"
import { OT_AUTHORIZATION_MAX_MINUTES, OT_COMMENT_MAX, OT_REASON_MAX } from "@/lib/schemas/overtime"

import { CapFlags, OvertimeSum } from "./overtime-bits"

function RecordLine({ record }: { record: OvertimeRecord }) {
  return (
    <>
      {record.employee.fullName} · {format(parseISO(record.attendanceDate), "EEE d MMM yyyy")} · <OvertimeSum record={record} />
    </>
  )
}

/** Reject one record: a typed reason is required (§4.5). It is kept with the record and the employee sees it. */
export function RejectOvertimeDialog({
  record,
  onClose,
  onRejected,
}: {
  record: OvertimeRecord
  onClose: () => void
  onRejected?: () => void
}) {
  const t = useTranslations("overtime.reject")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { reject } = useOvertimeRecordMutations()
  const [comment, setComment] = useState("")
  const [touched, setTouched] = useState(false)
  const missing = !comment.trim()

  const submit = async () => {
    setTouched(true)
    if (missing) return
    try {
      await reject.mutateAsync({ id: record.publicId, comment: comment.trim() })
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
            <RecordLine record={record} />
          </DialogDescription>
        </DialogHeader>
        <p className="text-14 text-ink-muted">{t("effect")}</p>
        <ReasonBox
          label={t("reason")}
          value={comment}
          onChange={setComment}
          required
          autoFocus
          maxLength={OT_COMMENT_MAX}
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

/**
 * Release a record above its cap for the payroll export (BR-07). Overriding a control is a destructive kind of
 * action, so it takes a typed reason (§4.5) that is stored with the record. The minutes are never truncated:
 * the dialog says what will go to payroll, in full.
 */
export function OverrideCapDialog({ record, onClose }: { record: OvertimeRecord; onClose: () => void }) {
  const t = useTranslations("overtime.override")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { overrideCap } = useOvertimeRecordMutations()
  const [reason, setReason] = useState("")
  const [touched, setTouched] = useState(false)
  const missing = !reason.trim()

  const submit = async () => {
    setTouched(true)
    if (missing) return
    try {
      await overrideCap.mutateAsync({ id: record.publicId, reason: reason.trim() })
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[520px]">
        <DialogHeader>
          <DialogTitle>{t("title")}</DialogTitle>
          <DialogDescription>
            <RecordLine record={record} />
          </DialogDescription>
        </DialogHeader>
        <div className="grid gap-0.5 rounded-md bg-surface-muted px-1.25 py-1 text-14">
          <CapFlags record={record} />
          <p>{t("effect", { minutes: formatMinutes(record.rawOtMinutes), equivalent: formatMinutes(record.equivalentMinutes) })}</p>
          <p className="text-ink-muted">{record.status === "Pending" ? t("stillPending") : t("approved")}</p>
        </div>
        <ReasonBox
          label={t("reason")}
          value={reason}
          onChange={setReason}
          required
          autoFocus
          maxLength={OT_REASON_MAX}
          error={touched && missing ? messageText("validation.overrideReason") : undefined}
          onSubmitShortcut={submit}
        />
        {overrideCap.isError && (
          <FormAlert>
            <p>{errorText(overrideCap.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button onClick={submit} disabled={overrideCap.isPending}>
            {t("confirm")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Change an authorization's minutes or reason, until its day has passed. */
export function ChangeAuthorizationDialog({ authorization, onClose }: { authorization: OvertimeAuthorization; onClose: () => void }) {
  const t = useTranslations("overtime.authorize.change")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { update } = useOvertimeAuthorizationMutations()
  const [hours, setHours] = useState(String(authorization.authorizedMinutes / 60))
  const [reason, setReason] = useState(authorization.reason)
  const [touched, setTouched] = useState(false)
  const minutes = Math.round(Number(hours) * 60)
  const minutesInvalid = !Number.isFinite(minutes) || minutes < 1 || minutes > OT_AUTHORIZATION_MAX_MINUTES
  const reasonMissing = !reason.trim()

  const submit = async () => {
    setTouched(true)
    if (minutesInvalid || reasonMissing) return
    try {
      await update.mutateAsync({ id: authorization.publicId, authorizedMinutes: minutes, reason: reason.trim() })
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
            {authorization.employee.fullName} · {format(parseISO(authorization.authorizationDate), "EEE d MMM yyyy")}
          </DialogDescription>
        </DialogHeader>
        <label className="grid gap-0.5 text-14 font-medium">
          {t("hours")}
          <Input
            type="number"
            inputMode="decimal"
            min={0.25}
            max={24}
            step={0.25}
            value={hours}
            onChange={(event) => setHours(event.target.value)}
            aria-invalid={touched && minutesInvalid}
            className="w-[140px]"
          />
          {touched && minutesInvalid && (
            <span role="alert" className="text-13 font-normal text-danger">
              {t("hoursInvalid")}
            </span>
          )}
        </label>
        <ReasonBox
          label={t("reason")}
          value={reason}
          onChange={setReason}
          required
          maxLength={OT_REASON_MAX}
          error={touched && reasonMissing ? messageText("validation.otReason") : undefined}
          onSubmitShortcut={submit}
        />
        {update.isError && (
          <FormAlert>
            <p>{errorText(update.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button onClick={submit} disabled={update.isPending}>
            {t("save")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Withdraw an authorization before its day has passed. */
export function CancelAuthorizationDialog({ authorization, onClose }: { authorization: OvertimeAuthorization; onClose: () => void }) {
  const t = useTranslations("overtime.authorize.withdraw")
  const errorText = useErrorText()
  const { cancel } = useOvertimeAuthorizationMutations()

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[440px]">
        <DialogHeader>
          <DialogTitle>{t("title")}</DialogTitle>
          <DialogDescription>
            {authorization.employee.fullName} · {format(parseISO(authorization.authorizationDate), "EEE d MMM yyyy")} ·{" "}
            {formatMinutes(authorization.authorizedMinutes)}
          </DialogDescription>
        </DialogHeader>
        <p className="text-14 text-ink-muted">{t("effect")}</p>
        {cancel.isError && (
          <FormAlert>
            <p>{errorText(cancel.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("keep")}
          </Button>
          <Button
            variant="destructive"
            disabled={cancel.isPending}
            onClick={async () => {
              try {
                await cancel.mutateAsync(authorization.publicId)
                onClose()
              } catch {
                // Shown above.
              }
            }}
          >
            {t("confirm")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
