"use client"

import { zodResolver } from "@hookform/resolvers/zod"
import { format, parseISO } from "date-fns"
import { useTranslations } from "next-intl"
import { useId, useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"

import { applyApiErrors } from "@/components/forms/api-errors"
import { CustomField, TextField } from "@/components/forms/fields"
import { FormAlert } from "@/components/forms/form-alert"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Textarea } from "@/components/ui/textarea"
import { useAttendanceDay, useRegularizationMutations } from "@/lib/api/attendance-queries"
import type { Regularization } from "@/lib/api/attendance-types"
import { useErrorText, useMessageText } from "@/lib/api/errors"
import { formatClock, formatClockOn } from "@/lib/attendance-format"
import { todayInBusinessZone } from "@/lib/dates"
import {
  REGULARIZATION_TEXT_MAX,
  regularizationFormSchema,
  toRegularizationTimes,
  type RegularizationForm,
} from "@/lib/schemas/attendance"

const FIELDS = ["attendanceDate", "inTime", "outTime", "reason"] as const

/**
 * Raise (or change) a regularization request (FR-3.5): the corrected in time, out time or both, and why.
 * Beside the form it shows what was actually recorded for the date, so the request is made against the
 * facts. It never touches the raw punches: approval layers the times over them (BR-10).
 */
export function RegularizationFormDialog({
  employeeId,
  date,
  existing,
  onClose,
}: {
  employeeId: string
  date?: string
  existing?: Regularization
  onClose: () => void
}) {
  const t = useTranslations("attendance.requestForm")
  const errorText = useErrorText()
  const { raise, update } = useRegularizationMutations()
  const mutation = existing ? update : raise
  const today = todayInBusinessZone()

  const form = useForm<RegularizationForm>({
    resolver: zodResolver(regularizationFormSchema),
    defaultValues: existing
      ? {
          attendanceDate: existing.attendanceDate,
          inTime: formatClock(existing.requestedInLocal),
          outTime: formatClock(existing.requestedOutLocal),
          outNextDay: !!existing.requestedOutLocal && existing.requestedOutLocal.slice(0, 10) > existing.attendanceDate,
          reason: existing.reason,
        }
      : { attendanceDate: date ?? today, inTime: "", outTime: "", outNextDay: false, reason: "" },
  })
  const attendanceDate = useWatch({ control: form.control, name: "attendanceDate" })
  const day = useAttendanceDay(employeeId, /^\d{4}-\d{2}-\d{2}$/.test(attendanceDate) && attendanceDate <= today ? attendanceDate : undefined)

  const submit = form.handleSubmit(async (values) => {
    const times = toRegularizationTimes(values)
    try {
      if (existing) await update.mutateAsync({ id: existing.publicId, body: { ...times, reason: values.reason } })
      else await raise.mutateAsync({ attendanceDate: values.attendanceDate, ...times, reason: values.reason })
      onClose()
    } catch (error) {
      applyApiErrors(error, form.setError, FIELDS, {
        "regularization.pending_exists": "attendanceDate",
        "regularization.before_joining": "attendanceDate",
      })
    }
  })

  const recorded = day.data
  const shift = recorded?.shift

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="max-h-[calc(100dvh-2rem)] overflow-y-auto sm:max-w-[560px]">
        <DialogHeader>
          <DialogTitle>{existing ? t("editTitle") : t("title")}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
        <form id="regularization-form" onSubmit={submit} noValidate className="grid gap-2">
          <TextField
            control={form.control}
            name="attendanceDate"
            label={t("date")}
            type="date"
            required
            disabled={!!existing}
            description={existing ? t("dateFixed") : undefined}
          />

          {recorded && (
            <div className="rounded-md bg-surface-muted px-1.5 py-1 text-13">
              <p className="font-medium text-ink">{t("recorded")}</p>
              <p className="mt-0.25 font-mono text-ink-muted tabular">
                {recorded.punches.length === 0
                  ? t("noPunches")
                  : recorded.punches.map((p) => `${formatClockOn(p.punchTimeLocal, recorded.date)} ${t(`direction.${p.punchType}`)}`).join(" · ")}
              </p>
              {shift && (
                <p className="mt-0.25 text-ink-muted">
                  {t("shift", { code: shift.code, start: shift.startTime.slice(0, 5), end: shift.endTime.slice(0, 5) })}
                </p>
              )}
            </div>
          )}

          <div className="grid gap-2 sm:grid-cols-2">
            <TextField control={form.control} name="inTime" label={t("inTime")} type="time" mono description={t("blankKeeps")} />
            <TextField control={form.control} name="outTime" label={t("outTime")} type="time" mono />
          </div>
          <NextDayCheckbox control={form.control} label={t("outNextDay")} />

          <CustomField
            control={form.control}
            name="reason"
            label={t("reason")}
            required
            description={t("reasonHint", { max: REGULARIZATION_TEXT_MAX })}
            render={(field, control) => (
              <Textarea
                {...control}
                value={String(field.value ?? "")}
                onChange={(event) => field.onChange(event.target.value)}
                onBlur={field.onBlur}
                maxLength={REGULARIZATION_TEXT_MAX}
                rows={3}
              />
            )}
          />

          {mutation.isError && !Object.keys(form.formState.errors).length && (
            <FormAlert>
              <p>{errorText(mutation.error)}</p>
            </FormAlert>
          )}
        </form>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button type="submit" form="regularization-form" disabled={mutation.isPending}>
            {mutation.isPending ? t("sending") : existing ? t("saveChanges") : t("submit")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function NextDayCheckbox({ control, label }: { control: ReturnType<typeof useForm<RegularizationForm>>["control"]; label: string }) {
  const id = useId()
  return (
    <Controller
      control={control}
      name="outNextDay"
      render={({ field }) => (
        <div className="flex items-center gap-1">
          <Checkbox id={id} checked={field.value} onCheckedChange={(checked) => field.onChange(checked === true)} />
          <label htmlFor={id} className="text-14">
            {label}
          </label>
        </div>
      )}
    />
  )
}

/**
 * Approve (optional comment) or reject (a typed reason is required, §4.5) one request. The comment is stored
 * with the decision; approval queues the date for recalculation.
 */
export function DecisionDialog({
  request,
  decision,
  onClose,
}: {
  request: Regularization
  decision: "approve" | "reject"
  onClose: () => void
}) {
  const t = useTranslations("attendance.decision")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { approve, reject } = useRegularizationMutations()
  const mutation = decision === "approve" ? approve : reject
  const [comment, setComment] = useState("")
  const [touched, setTouched] = useState(false)
  const id = useId()
  const missing = decision === "reject" && !comment.trim()

  const submit = async () => {
    setTouched(true)
    if (missing) return
    try {
      if (decision === "approve") await approve.mutateAsync({ id: request.publicId, comment: comment.trim() || null })
      else await reject.mutateAsync({ id: request.publicId, comment: comment.trim() })
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-[520px]">
        <DialogHeader>
          <DialogTitle>{t(`${decision}Title`)}</DialogTitle>
          <DialogDescription>
            {t("subject", {
              name: request.employee.fullName,
              date: format(parseISO(request.attendanceDate), "EEE d MMM yyyy"),
            })}
          </DialogDescription>
        </DialogHeader>
        <dl className="grid grid-cols-2 gap-1 text-13">
          <div className="rounded-md bg-surface-muted px-1 py-0.75">
            <dt className="text-12 text-ink-muted">{t("in")}</dt>
            <dd className="font-mono text-16 font-semibold tabular">{formatClockOn(request.requestedInLocal, request.attendanceDate) || "—"}</dd>
          </div>
          <div className="rounded-md bg-surface-muted px-1 py-0.75">
            <dt className="text-12 text-ink-muted">{t("out")}</dt>
            <dd className="font-mono text-16 font-semibold tabular">{formatClockOn(request.requestedOutLocal, request.attendanceDate) || "—"}</dd>
          </div>
          <div className="col-span-2">
            <dt className="text-12 text-ink-muted">{t("reason")}</dt>
            <dd className="text-14">{request.reason}</dd>
          </div>
        </dl>
        <p className="text-13 text-ink-muted">{t(`${decision}Effect`)}</p>
        <div className="grid gap-0.5">
          <label htmlFor={id} className="text-14 font-medium">
            {t(decision === "reject" ? "reasonLabel" : "commentLabel")}
            {decision === "reject" && <span aria-hidden="true" className="text-danger"> *</span>}
          </label>
          <Textarea
            id={id}
            value={comment}
            onChange={(event) => setComment(event.target.value)}
            maxLength={REGULARIZATION_TEXT_MAX}
            rows={3}
            aria-invalid={touched && missing}
            aria-describedby={touched && missing ? `${id}-error` : undefined}
            aria-required={decision === "reject" || undefined}
          />
          {touched && missing && (
            <p id={`${id}-error`} role="alert" className="text-13 text-danger">
              {messageText("validation.rejectReason")}
            </p>
          )}
        </div>
        {mutation.isError && (
          <FormAlert>
            <p>{errorText(mutation.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button variant={decision === "reject" ? "destructive" : "default"} onClick={submit} disabled={mutation.isPending}>
            {t(decision)}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
