"use client"

import { zodResolver } from "@hookform/resolvers/zod"
import { format, parseISO } from "date-fns"
import { ArrowLeftIcon, CalendarOffIcon, CircleAlertIcon, PaperclipIcon, XIcon } from "lucide-react"
import Link from "next/link"
import { useRouter, useSearchParams } from "next/navigation"
import { useTranslations } from "next-intl"
import { useEffect, useId, useMemo, useRef, useState } from "react"
import { Controller, useForm, useWatch, type Control } from "react-hook-form"
import { toast } from "sonner"

import { applyApiErrors } from "@/components/forms/api-errors"
import { CustomField, SelectField, TextField } from "@/components/forms/fields"
import { FormAlert } from "@/components/forms/form-alert"
import { PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Skeleton } from "@/components/ui/skeleton"
import { Textarea } from "@/components/ui/textarea"
import { ApiError } from "@/lib/api/client"
import { useErrorText, useMessageText } from "@/lib/api/errors"
import { useLeaveBalances, useLeaveMutations, useLeavePreview, useLeaveTypes } from "@/lib/api/leave-queries"
import type { LeavePreview, LeaveType } from "@/lib/api/leave-types"
import { todayInBusinessZone } from "@/lib/dates"
import { formatDayCount, formatLeaveRange } from "@/lib/leave-format"
import {
  applyLeaveFormSchema,
  attachmentProblem,
  LEAVE_ATTACHMENT_ACCEPT,
  LEAVE_REASON_MAX,
  leavePreviewSchema,
  toLeaveFlags,
  type ApplyLeaveForm,
  type LeavePreviewBody,
} from "@/lib/schemas/leave"
import { cn } from "@/lib/utils"

import { DayCount } from "./leave-bits"

const FIELDS = ["leaveTypeId", "fromDate", "toDate", "reason"] as const

/** How long the form waits after the last change before it asks the API again. */
const PREVIEW_DEBOUNCE_MS = 300

/**
 * Screen 9, Apply for Leave (§4.4). The live calculation panel is the whole design: as the dates change it
 * shows, from the API's preview, the working days counted, the weekly offs and holidays excluded and why,
 * the balance after approval, and anything that would stop the submit. Nothing is recomputed here: the
 * browser only shows what the server would do. Mobile-first: one column on a phone, the panel beside the
 * dates from `sm`.
 */
export function ApplyLeave() {
  const t = useTranslations("leave.apply")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const router = useRouter()
  const searchParams = useSearchParams()
  const { employeeId } = useSession()
  const types = useLeaveTypes()
  const { submit } = useLeaveMutations()
  const today = todayInBusinessZone()

  const activeTypes = useMemo(() => (types.data ?? []).filter((type) => type.isActive), [types.data])

  const form = useForm<ApplyLeaveForm>({
    resolver: zodResolver(applyLeaveFormSchema),
    defaultValues: {
      leaveTypeId: searchParams.get("type") ?? "",
      fromDate: searchParams.get("from") ?? "",
      toDate: searchParams.get("to") ?? searchParams.get("from") ?? "",
      singleDay: "full",
      halfDayStart: false,
      halfDayEnd: false,
      reason: "",
    },
  })
  const values = useWatch({ control: form.control })
  const leaveType = activeTypes.find((type) => type.publicId === values.leaveTypeId)
  const singleDay = !!values.fromDate && values.fromDate === values.toDate

  // A half day is a choice only where the leave type allows one.
  useEffect(() => {
    if (leaveType && !leaveType.allowHalfDay) {
      form.setValue("singleDay", "full")
      form.setValue("halfDayStart", false)
      form.setValue("halfDayEnd", false)
    }
  }, [leaveType, form])

  const previewBody = usePreviewBody(values)
  const preview = useLeavePreview(previewBody)

  const balanceYear = Number((values.fromDate || today).slice(0, 4))
  const balances = useLeaveBalances(
    { year: balanceYear, employeeId: employeeId ?? undefined, pageSize: 50 },
    !!employeeId && balanceYear >= 2000 && balanceYear <= 2099,
  )
  const currentBalance = balances.data?.items.find((b) => b.leaveType.publicId === values.leaveTypeId)

  const [file, setFile] = useState<File | null>(null)
  const [fileError, setFileError] = useState<string | null>(null)
  const [formError, setFormError] = useState<string | null>(null)

  const previewData = preview.data && previewBody && preview.data.leaveType.publicId === previewBody.leaveTypeId ? preview.data : undefined
  const blocking = previewData && !preview.isPlaceholderData ? previewData.problems.length > 0 : false

  const onSubmit = form.handleSubmit(async (valid) => {
    setFormError(null)
    if (previewData?.attachmentRequired && !file) {
      setFileError(t("attachmentMissing"))
      return
    }
    const flags = toLeaveFlags(valid)
    const body = new FormData()
    body.set("leaveTypeId", valid.leaveTypeId)
    body.set("fromDate", valid.fromDate)
    body.set("toDate", valid.toDate)
    body.set("isHalfDayStart", String(flags.isHalfDayStart))
    body.set("isHalfDayEnd", String(flags.isHalfDayEnd))
    body.set("reason", valid.reason)
    if (file) body.set("attachment", file, file.name)

    try {
      const created = await submit.mutateAsync(body)
      toast.success(t("submitted", { range: formatLeaveRange(created.fromDate, created.toDate), type: created.leaveType.name }))
      router.push("/leave/me")
    } catch (error) {
      if (error instanceof ApiError && error.fieldErrors.attachment?.[0]) setFileError(error.fieldErrors.attachment[0])
      else if (error instanceof ApiError && (error.code === "leave.attachment_required" || error.code === "leave.invalid_attachment")) {
        setFileError(error.detail ?? t("attachmentMissing"))
      } else if (
        !applyApiErrors(error, form.setError, FIELDS, {
          "leave.overlap": "fromDate",
          "leave.notice_required": "fromDate",
          "leave.outside_employment": "fromDate",
          "leave.period_locked": "fromDate",
        })
      ) {
        setFormError(errorText(error))
      }
    }
  })

  const typeOptions = activeTypes.map((type) => ({ value: type.publicId, label: `${type.name} (${type.code})` }))
  const available = previewData?.balances[0]?.availableDays ?? currentBalance?.availableDays

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        eyebrow={
          <Link href="/leave/me" className="inline-flex items-center gap-0.5 hover:text-on-band">
            <ArrowLeftIcon aria-hidden="true" className="size-1.75" />
            {t("back")}
          </Link>
        }
        title={t("title")}
        description={t("description")}
      />

      <PageBody className="max-w-form">
        <form onSubmit={onSubmit} noValidate className="rounded-card bg-surface p-2 shadow-card sm:p-3">
          <div className="grid gap-2 sm:grid-cols-[minmax(0,1fr)_minmax(0,300px)] sm:gap-x-3">
            {/* Leave type, with what is available beside it. */}
            <div className="grid content-start gap-1">
              {types.isPending ? (
                <Skeleton className="h-8 rounded-md" />
              ) : (
                <SelectField
                  control={form.control}
                  name="leaveTypeId"
                  label={t("leaveType")}
                  options={typeOptions}
                  placeholder={t("chooseType")}
                  required
                />
              )}
              {leaveType && <TypePolicy type={leaveType} />}
            </div>
            <div className="flex items-end pb-0.5 sm:pb-1.25">
              {leaveType && (
                <p className="text-14 text-ink-muted" aria-live="polite">
                  {!leaveType.isPaid ? (
                    t("unpaidNoBalance")
                  ) : available === undefined || available === null ? (
                    balances.isPending ? " " : t("noBalanceYet", { year: balanceYear })
                  ) : (
                    <>
                      {t("availableLabel")}{" "}
                      <span className="font-semibold text-ink">
                        <DayCount days={available} />
                      </span>
                    </>
                  )}
                </p>
              )}
            </div>

            {/* The dates, and the live panel beside them. */}
            <div className="grid content-start gap-2">
              <div className="grid gap-1">
                <TextField control={form.control} name="fromDate" label={t("from")} type="date" required />
                {leaveType?.allowHalfDay && !singleDay && (
                  <HalfDayCheckbox control={form.control} name="halfDayStart" label={t("halfDayStart")} />
                )}
              </div>
              <div className="grid gap-1">
                <TextField control={form.control} name="toDate" label={t("to")} type="date" required />
                {leaveType?.allowHalfDay && !singleDay && (
                  <HalfDayCheckbox control={form.control} name="halfDayEnd" label={t("halfDayEnd")} />
                )}
              </div>
              {leaveType?.allowHalfDay && singleDay && <SingleDayChoice control={form.control} />}
            </div>

            <CalculationPanel
              ready={!!previewBody}
              preview={previewData}
              loading={preview.isFetching}
              stale={preview.isPlaceholderData}
              error={preview.isError ? errorText(preview.error) : null}
            />

            {/* Reason and attachment, across both columns. */}
            <CustomField
              control={form.control}
              name="reason"
              label={t("reason")}
              required
              className="sm:col-span-2"
              description={t("reasonHint", { max: LEAVE_REASON_MAX })}
              render={(field, control) => (
                <Textarea
                  {...control}
                  value={String(field.value ?? "")}
                  onChange={(event) => field.onChange(event.target.value)}
                  onBlur={field.onBlur}
                  maxLength={LEAVE_REASON_MAX}
                  rows={3}
                />
              )}
            />

            <AttachmentField
              className="sm:col-span-2"
              file={file}
              error={fileError}
              required={!!previewData?.attachmentRequired}
              hint={attachmentHint(t, leaveType)}
              onChange={(next) => {
                const problem = next ? attachmentProblem(next) : null
                setFileError(problem ? (messageText(problem) ?? problem) : null)
                setFile(problem ? null : next)
              }}
            />
          </div>

          {(formError || submit.isError) && formError && (
            <FormAlert className="mt-2">
              <p>{formError}</p>
            </FormAlert>
          )}

          <div className="mt-3 flex flex-wrap justify-end gap-1 border-t border-rule-soft pt-2">
            <Button variant="outline" asChild>
              <Link href="/leave/me">{t("cancel")}</Link>
            </Button>
            <Button type="submit" disabled={submit.isPending || blocking}>
              {submit.isPending ? t("submitting") : t("submit")}
            </Button>
          </div>
          {blocking && <p className="mt-1 text-right text-13 text-ink-muted">{t("fixFirst")}</p>}
        </form>
      </PageBody>
    </div>
  )
}

/**
 * The preview request for the current values, once they are complete and valid, held back until typing
 * pauses. Returns null while incomplete, so the panel says what is missing instead of guessing.
 */
function usePreviewBody(values: Partial<ApplyLeaveForm>): LeavePreviewBody | null {
  const candidate = useMemo(() => {
    if (!values.leaveTypeId || !values.fromDate || !values.toDate) return null
    const parsed = leavePreviewSchema.safeParse({
      leaveTypeId: values.leaveTypeId,
      fromDate: values.fromDate,
      toDate: values.toDate,
      ...toLeaveFlags({
        fromDate: values.fromDate,
        toDate: values.toDate,
        singleDay: values.singleDay ?? "full",
        halfDayStart: values.halfDayStart ?? false,
        halfDayEnd: values.halfDayEnd ?? false,
      }),
    })
    return parsed.success ? parsed.data : null
  }, [values.leaveTypeId, values.fromDate, values.toDate, values.singleDay, values.halfDayStart, values.halfDayEnd])

  // Keyed by value, not identity: the memo above makes a new object whenever any watched field changes.
  const key = JSON.stringify(candidate)
  const [debounced, setDebounced] = useState<string>(key)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(key), PREVIEW_DEBOUNCE_MS)
    return () => clearTimeout(timer)
  }, [key])
  return useMemo(() => JSON.parse(debounced) as LeavePreviewBody | null, [debounced])
}

/**
 * §4.4's panel: "3 working days · 1 weekly off excluded · Balance after approval: 5.5 days", plus every reason
 * the API would refuse the submit, in its own words. A live region, so a screen reader hears the new figures.
 */
function CalculationPanel({
  ready,
  preview,
  loading,
  stale,
  error,
}: {
  ready: boolean
  preview: LeavePreview | undefined
  loading: boolean
  stale: boolean
  error: string | null
}) {
  const t = useTranslations("leave.apply.panel")

  const weeklyOffs = preview?.excluded.filter((day) => day.reason === "WeeklyOff") ?? []
  const holidays = preview?.excluded.filter((day) => day.reason === "Holiday") ?? []
  const halfDays = preview ? preview.days.filter((day) => day.dayPortion !== "Full").length : 0

  return (
    <section
      aria-label={t("label")}
      aria-live="polite"
      aria-busy={loading || undefined}
      className="self-start rounded-md border border-rule-soft bg-surface-muted p-1.5 sm:row-span-1"
    >
      {!ready ? (
        <p className="flex items-start gap-1 text-14 text-ink-muted">
          <CalendarOffIcon aria-hidden="true" className="mt-0.25 size-2 shrink-0" />
          {t("empty")}
        </p>
      ) : error && !preview ? (
        <p className="text-14 text-danger">{error}</p>
      ) : !preview ? (
        <div aria-hidden="true" className="grid gap-1">
          <Skeleton className="h-3 w-20" />
          <Skeleton className="h-2 w-24" />
          <Skeleton className="h-2 w-16" />
        </div>
      ) : (
        <div className={cn("grid gap-1 transition-opacity", stale && "opacity-60")}>
          <div>
            <p className="font-heading text-24 font-semibold text-ink tabular">
              {t("workingDays", { count: preview.workingDays })}
            </p>
            {halfDays > 0 && (
              <p className="text-13 text-ink-muted">
                {t("halfDays", { count: halfDays, total: formatDayCount(preview.totalDays) })}
              </p>
            )}
            {weeklyOffs.length > 0 && <p className="text-14 text-ink-muted">{t("weeklyOffsExcluded", { count: weeklyOffs.length })}</p>}
            {holidays.length > 0 && (
              <p className="text-14 text-ink-muted">
                {t("holidaysExcluded", {
                  count: holidays.length,
                  names: holidays.map((day) => day.holidayName ?? format(parseISO(day.date), "d MMM")).join(", "),
                })}
              </p>
            )}
            {preview.excluded.length === 0 && preview.workingDays > 0 && <p className="text-14 text-ink-muted">{t("nothingExcluded")}</p>}
          </div>

          <div className="border-t border-rule pt-1">
            {!preview.leaveType.isPaid ? (
              <p className="text-14 text-ink-muted">{t("unpaid")}</p>
            ) : (
              preview.balances.map((balance) => (
                <p key={balance.year} className="text-14">
                  {preview.balances.length > 1 ? t("afterApprovalYear", { year: balance.year }) : t("afterApproval")}{" "}
                  {balance.availableAfter === null ? (
                    <span className="font-semibold text-danger">{t("noBalance")}</span>
                  ) : (
                    <span className={cn("font-semibold", balance.availableAfter < 0 ? "text-danger" : "text-ink")}>
                      <DayCount days={balance.availableAfter} />
                    </span>
                  )}
                </p>
              ))
            )}
            {preview.attachmentRequired && <p className="mt-0.5 text-13 text-ink-muted">{t("attachmentRequired")}</p>}
          </div>

          {preview.problems.length > 0 && (
            <ul className="grid gap-0.5 border-t border-rule pt-1">
              {preview.problems.map((problem) => (
                <li key={problem.code} className="flex items-start gap-0.5 text-13 text-danger">
                  <CircleAlertIcon aria-hidden="true" className="mt-0.25 size-1.75 shrink-0" />
                  <span>{problem.message}</span>
                </li>
              ))}
            </ul>
          )}

          {preview.days.length > 0 && preview.days.length <= 31 && (
            <details className="text-13">
              <summary className="cursor-pointer font-medium text-brand">{t("showDays")}</summary>
              <ul className="mt-0.5 grid gap-0.25 text-ink-muted">
                {preview.days.map((day) => (
                  <li key={day.leaveDate} className="flex justify-between gap-1">
                    <span>{format(parseISO(day.leaveDate), "EEE d MMM")}</span>
                    <span>{t(`portion.${day.dayPortion}`)}</span>
                  </li>
                ))}
                {preview.excluded.map((day) => (
                  <li key={day.date} className="flex justify-between gap-1 line-through decoration-1">
                    <span>{format(parseISO(day.date), "EEE d MMM")}</span>
                    <span>{day.reason === "Holiday" ? (day.holidayName ?? t("holiday")) : t("weeklyOff")}</span>
                  </li>
                ))}
              </ul>
            </details>
          )}
        </div>
      )}
    </section>
  )
}

/** One line about the type's policy, so the rules are seen before they bite. */
function TypePolicy({ type }: { type: LeaveType }) {
  const t = useTranslations("leave.apply.policy")
  const parts = [
    type.noticeDays > 0 ? t("notice", { count: type.noticeDays }) : null,
    type.maxDaysPerApplication !== null ? t("max", { days: formatDayCount(type.maxDaysPerApplication) }) : null,
    type.requiresHrApproval ? t("hr") : t("manager"),
  ].filter(Boolean)
  return <p className="text-13 text-ink-muted">{parts.join(" · ")}</p>
}

function attachmentHint(t: ReturnType<typeof useTranslations<"leave.apply">>, type: LeaveType | undefined): string {
  if (!type?.requiresAttachment) return t("attachmentOptional")
  return type.attachmentRequiredAfterDays === null
    ? t("attachmentAlways")
    : t("attachmentOver", { count: type.attachmentRequiredAfterDays })
}

function HalfDayCheckbox({
  control,
  name,
  label,
}: {
  control: Control<ApplyLeaveForm>
  name: "halfDayStart" | "halfDayEnd"
  label: string
}) {
  const id = useId()
  return (
    <Controller
      control={control}
      name={name}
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

/** A one-day application: the whole day, or the first or second half of it. Native radios, so arrows work. */
function SingleDayChoice({ control }: { control: Control<ApplyLeaveForm> }) {
  const t = useTranslations("leave.apply")
  const name = useId()
  return (
    <Controller
      control={control}
      name="singleDay"
      render={({ field }) => (
        <fieldset className="grid gap-0.5">
          <legend className="mb-0.5 text-14 font-medium">{t("dayLength")}</legend>
          <div className="inline-flex w-fit rounded-md border border-rule p-0.25">
            {(["full", "firstHalf", "secondHalf"] as const).map((option) => (
              <label
                key={option}
                className={cn(
                  "cursor-pointer rounded-sm px-1 py-0.5 text-13 font-medium has-focus-visible:ring-2 has-focus-visible:ring-brand",
                  field.value === option ? "bg-brand text-on-band" : "text-ink-muted hover:bg-surface-muted",
                )}
              >
                <input
                  type="radio"
                  name={name}
                  value={option}
                  checked={field.value === option}
                  onChange={() => field.onChange(option)}
                  className="sr-only"
                />
                {t(`single.${option}`)}
              </label>
            ))}
          </div>
        </fieldset>
      )}
    />
  )
}

function AttachmentField({
  file,
  error,
  required,
  hint,
  onChange,
  className,
}: {
  file: File | null
  error: string | null
  required: boolean
  hint: string
  onChange: (file: File | null) => void
  className?: string
}) {
  const t = useTranslations("leave.apply")
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  return (
    <div className={cn("grid gap-0.5", className)}>
      <label htmlFor={id} className="text-14 font-medium">
        {t("attachment")}
        {required && (
          <span aria-hidden="true" className="text-danger">
            {" "}
            *
          </span>
        )}
      </label>
      <div className="flex flex-wrap items-center gap-1">
        <input
          ref={input}
          id={id}
          type="file"
          accept={LEAVE_ATTACHMENT_ACCEPT}
          className="sr-only"
          aria-invalid={!!error}
          aria-describedby={`${id}-hint${error ? ` ${id}-error` : ""}`}
          aria-required={required || undefined}
          onChange={(event) => onChange(event.target.files?.[0] ?? null)}
        />
        <Button type="button" variant="outline" onClick={() => input.current?.click()}>
          <PaperclipIcon aria-hidden="true" />
          {file ? t("replaceFile") : t("chooseFile")}
        </Button>
        {file && (
          <span className="flex min-w-0 items-center gap-0.5 text-14">
            <span className="truncate">{file.name}</span>
            <Button
              type="button"
              variant="ghost"
              size="icon-sm"
              aria-label={t("removeFile")}
              onClick={() => {
                if (input.current) input.current.value = ""
                onChange(null)
              }}
            >
              <XIcon aria-hidden="true" />
            </Button>
          </span>
        )}
        <span id={`${id}-hint`} className={cn("text-13", required ? "font-medium text-ink" : "text-ink-muted")}>
          {hint}
        </span>
      </div>
      {error && (
        <p id={`${id}-error`} role="alert" className="text-13 text-danger">
          {error}
        </p>
      )}
    </div>
  )
}
