"use client"

import { zodResolver } from "@hookform/resolvers/zod"
import { ArchiveIcon, ArchiveRestoreIcon, PlusIcon, SearchIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useId, useMemo, useState, type ReactNode } from "react"
import { Controller, useForm, useWatch, type Control } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import { ActiveBadge } from "@/components/employees/active-badge"
import { applyApiErrors } from "@/components/forms/api-errors"
import { TextField } from "@/components/forms/fields"
import { FormAlert, FormNotice } from "@/components/forms/form-alert"
import { SetActiveDialog } from "@/components/org/org-structure"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select"
import { Skeleton } from "@/components/ui/skeleton"
import { Switch } from "@/components/ui/switch"
import { useErrorText } from "@/lib/api/errors"
import { useLeaveTypeMutations, useLeaveTypes } from "@/lib/api/leave-queries"
import type { LeaveType } from "@/lib/api/leave-types"
import { formatDayCount } from "@/lib/leave-format"
import { Permissions } from "@/lib/permissions"
import { leaveTypeSchema, type LeaveTypeInput, type LeaveTypeOutput } from "@/lib/schemas/leave"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

const FIELDS = [
  "code",
  "name",
  "annualEntitlementDays",
  "isPaid",
  "allowCarryForward",
  "maxCarryForwardDays",
  "requiresAttachment",
  "attachmentRequiredAfterDays",
  "minDaysPerApplication",
  "maxDaysPerApplication",
  "noticeDays",
  "allowHalfDay",
  "requiresHrApproval",
] as const

const paramsSchema = z.object({
  q: z.string().trim().max(100).catch("").default(""),
  status: z.enum(["active", "retired", "all"]).catch("active").default("active"),
  selected: z.union([z.guid(), z.literal("new")]).optional().catch(undefined),
})

const NEW_TYPE: LeaveTypeInput = {
  code: "",
  name: "",
  annualEntitlementDays: "",
  isPaid: true,
  allowCarryForward: false,
  maxCarryForwardDays: "0",
  requiresAttachment: false,
  attachmentRequiredAfterDays: "",
  minDaysPerApplication: "",
  maxDaysPerApplication: "",
  noticeDays: "0",
  allowHalfDay: true,
  requiresHrApproval: false,
}

/**
 * Screen 31, Leave Types (FR-6.1): the types on the left, the open one's policy on the right, with the
 * policy read back in plain sentences as it is typed. Desktop only (§4.6). Types are retired, never deleted;
 * an edit applies to new applications only, since each application keeps the approval path it was
 * submitted with.
 */
export function LeaveTypes() {
  const t = useTranslations("leave.types")
  const errorText = useErrorText()
  const { can } = useSession()
  const canWrite = can(Permissions.Leave.Configure)
  const types = useLeaveTypes()
  const [params, setParams] = useUrlState(paramsSchema)

  const filtered = useMemo(() => {
    const term = params.q.toLowerCase()
    return (types.data ?? []).filter(
      (type) =>
        (params.status === "all" || type.isActive === (params.status === "active")) &&
        (!term || type.name.toLowerCase().includes(term) || type.code.toLowerCase().includes(term)),
    )
  }, [types.data, params.q, params.status])

  const selected = types.data?.find((type) => type.publicId === params.selected)

  return (
    <div className="flex h-full flex-col">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          canWrite && (
            <Button onClick={() => setParams({ selected: "new" })}>
              <PlusIcon aria-hidden="true" />
              {t("add")}
            </Button>
          )
        }
      />

      <PageBody className="flex min-h-0 flex-1 gap-2">
        <aside aria-label={t("listLabel")} className="flex w-[320px] shrink-0 flex-col overflow-clip rounded-card bg-surface shadow-card">
          <div role="search" className="flex gap-1 border-b border-rule-soft p-1.5">
            <div className="relative min-w-0 flex-1">
              <SearchIcon aria-hidden="true" className="pointer-events-none absolute top-1/2 left-1 size-2 -translate-y-1/2 text-ink-muted" />
              <Input
                type="search"
                value={params.q}
                onChange={(event) => setParams({ q: event.target.value }, { replace: true })}
                placeholder={t("searchPlaceholder")}
                aria-label={t("search")}
                maxLength={100}
                className="pl-4"
              />
            </div>
            <Select value={params.status} onValueChange={(status) => setParams({ status: status as typeof params.status })}>
              <SelectTrigger aria-label={t("status")} className="w-[112px]">
                <SelectValue>{t(`statuses.${params.status}`)}</SelectValue>
              </SelectTrigger>
              <SelectContent position="popper">
                {(["active", "retired", "all"] as const).map((status) => (
                  <SelectItem key={status} value={status}>
                    {t(`statuses.${status}`)}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          <div className="relative min-h-0 flex-1 overflow-auto" aria-busy={types.isPending || undefined}>
            {types.isPending ? (
              <ul aria-hidden="true">
                {Array.from({ length: 4 }, (_, index) => (
                  <li key={index} className="border-b border-rule-soft px-1.5 py-1.25">
                    <Skeleton className="h-2 w-18" />
                    <Skeleton className="mt-0.5 h-1.5 w-22" />
                  </li>
                ))}
              </ul>
            ) : types.isError ? (
              <div className="p-1.5">
                <FormAlert>{errorText(types.error)}</FormAlert>
              </div>
            ) : filtered.length === 0 ? (
              <p className="p-1.5 text-14 text-ink-muted">{params.q ? t("emptyFiltered") : t(`empty.${params.status}`)}</p>
            ) : (
              <ul>
                {filtered.map((type) => {
                  const active = type.publicId === params.selected
                  return (
                    <li key={type.publicId}>
                      <button
                        type="button"
                        aria-current={active || undefined}
                        onClick={() => setParams({ selected: type.publicId })}
                        className={cn(
                          "flex w-full flex-col gap-0.25 border-b border-rule-soft px-1.5 py-1.25 text-left hover:bg-surface-muted",
                          active && "bg-brand-soft hover:bg-brand-soft",
                        )}
                      >
                        <span className="flex items-center justify-between gap-1">
                          <span className="truncate text-14 font-medium">{type.name}</span>
                          {!type.isActive ? <ActiveBadge active={false} /> : <span className="font-mono text-12 text-ink-muted">{type.code}</span>}
                        </span>
                        <span className="text-12 text-ink-muted">
                          {t("listSummary", {
                            days: formatDayCount(type.annualEntitlementDays),
                            paid: type.isPaid ? "paid" : "unpaid",
                            hr: type.requiresHrApproval ? "yes" : "no",
                          })}
                        </span>
                      </button>
                    </li>
                  )
                })}
              </ul>
            )}
          </div>
        </aside>

        <main className="@container relative min-w-0 flex-1 overflow-auto rounded-card bg-surface p-3 shadow-card">
          {params.selected === "new" && canWrite ? (
            <LeaveTypeEditor
              key="new"
              onSaved={(type) => setParams({ selected: type.publicId, status: "active", q: "" })}
              onCancel={() => setParams({ selected: undefined })}
            />
          ) : selected ? (
            <LeaveTypeEditor key={selected.publicId} type={selected} readOnly={!canWrite} />
          ) : (
            <div className="flex max-w-form flex-col items-start gap-1 rounded-md border border-dashed border-rule p-3 text-14 text-ink-muted">
              <h2 className="text-16 font-semibold text-ink">{t("pick.title")}</h2>
              <p>{canWrite ? t("pick.bodyWrite") : t("pick.body")}</p>
            </div>
          )}
        </main>
      </PageBody>
    </div>
  )
}

function toInput(type: LeaveType): LeaveTypeInput {
  const text = (value: number | null) => (value === null ? "" : String(value))
  return {
    code: type.code,
    name: type.name,
    annualEntitlementDays: String(type.annualEntitlementDays),
    isPaid: type.isPaid,
    allowCarryForward: type.allowCarryForward,
    maxCarryForwardDays: String(type.maxCarryForwardDays),
    requiresAttachment: type.requiresAttachment,
    attachmentRequiredAfterDays: text(type.attachmentRequiredAfterDays),
    minDaysPerApplication: text(type.minDaysPerApplication),
    maxDaysPerApplication: text(type.maxDaysPerApplication),
    noticeDays: String(type.noticeDays),
    allowHalfDay: type.allowHalfDay,
    requiresHrApproval: type.requiresHrApproval,
  }
}

function LeaveTypeEditor({
  type,
  readOnly = false,
  onSaved,
  onCancel,
}: {
  type?: LeaveType
  readOnly?: boolean
  onSaved?: (type: LeaveType) => void
  onCancel?: () => void
}) {
  const t = useTranslations("leave.types")
  const tForm = useTranslations("leave.types.form")
  const errorText = useErrorText()
  const { save, setActive } = useLeaveTypeMutations()
  const [formError, setFormError] = useState<string | null>(null)
  const [confirming, setConfirming] = useState(false)

  const form = useForm<LeaveTypeInput, unknown, LeaveTypeOutput>({
    resolver: zodResolver(leaveTypeSchema),
    defaultValues: type ? toInput(type) : NEW_TYPE,
  })
  const values = useWatch({ control: form.control })

  const submit = form.handleSubmit(async (output) => {
    setFormError(null)
    try {
      const saved = await save.mutateAsync({ id: type?.publicId, values: output })
      toast.success(type ? t("saved", { name: saved.name }) : t("created", { name: saved.name }))
      form.reset(toInput(saved))
      onSaved?.(saved)
    } catch (error) {
      if (!applyApiErrors(error, form.setError, FIELDS, { "leave_type.code_taken": "code" })) setFormError(errorText(error))
    }
  })

  const disabled = readOnly || (!!type && !type.isActive)

  return (
    // Side by side once the card (not the window) has room: the list beside it takes 320px of the screen.
    <div className="grid max-w-[1080px] gap-3 @3xl:grid-cols-[minmax(0,1fr)_280px]">
      <form onSubmit={submit} noValidate className="grid content-start gap-3">
        <div className="flex flex-wrap items-start justify-between gap-1">
          <div>
            <CardTitle>{type ? type.name : t("newTitle")}</CardTitle>
            {type && <p className="font-mono text-13 text-ink-muted">{type.code}</p>}
          </div>
          {type && <ActiveBadge active={type.isActive} />}
        </div>

        {readOnly && <FormNotice>{t("readOnly")}</FormNotice>}
        {type && !type.isActive && !readOnly && <FormNotice>{t("retiredNotice")}</FormNotice>}

        <Section title={tForm("identity")}>
          <div className="grid gap-2 sm:grid-cols-[160px_minmax(0,1fr)]">
            <TextField control={form.control} name="code" label={tForm("code")} required mono disabled={disabled} />
            <TextField control={form.control} name="name" label={tForm("name")} required disabled={disabled} />
          </div>
        </Section>

        <Section title={tForm("entitlement")}>
          <div className="grid gap-2 sm:grid-cols-2">
            <TextField
              control={form.control}
              name="annualEntitlementDays"
              label={tForm("annual")}
              inputMode="decimal"
              suffix={tForm("daysUnit")}
              required
              disabled={disabled}
            />
            <div className="grid content-end">
              <SwitchField control={form.control} name="isPaid" label={tForm("isPaid")} description={tForm("isPaidHint")} disabled={disabled} />
            </div>
          </div>
          <SwitchField control={form.control} name="allowCarryForward" label={tForm("carryForward")} disabled={disabled} />
          {values.allowCarryForward && (
            <TextField
              control={form.control}
              name="maxCarryForwardDays"
              label={tForm("maxCarryForward")}
              inputMode="decimal"
              suffix={tForm("daysUnit")}
              className="sm:max-w-[50%]"
              disabled={disabled}
            />
          )}
        </Section>

        <Section title={tForm("applications")}>
          <div className="grid gap-2 sm:grid-cols-3">
            <TextField
              control={form.control}
              name="minDaysPerApplication"
              label={tForm("minDays")}
              inputMode="decimal"
              suffix={tForm("daysUnit")}
              description={tForm("blankNoLimit")}
              disabled={disabled}
            />
            <TextField
              control={form.control}
              name="maxDaysPerApplication"
              label={tForm("maxDays")}
              inputMode="decimal"
              suffix={tForm("daysUnit")}
              description={tForm("blankNoLimit")}
              disabled={disabled}
            />
            <TextField
              control={form.control}
              name="noticeDays"
              label={tForm("notice")}
              inputMode="numeric"
              suffix={tForm("daysUnit")}
              description={tForm("noticeHint")}
              required
              disabled={disabled}
            />
          </div>
          <SwitchField control={form.control} name="allowHalfDay" label={tForm("halfDay")} description={tForm("halfDayHint")} disabled={disabled} />
        </Section>

        <Section title={tForm("attachment")}>
          <SwitchField
            control={form.control}
            name="requiresAttachment"
            label={tForm("requiresAttachment")}
            description={tForm("requiresAttachmentHint")}
            disabled={disabled}
            onToggle={(on) => {
              if (!on) form.setValue("attachmentRequiredAfterDays", "")
            }}
          />
          {values.requiresAttachment && (
            <TextField
              control={form.control}
              name="attachmentRequiredAfterDays"
              label={tForm("attachmentAfter")}
              inputMode="numeric"
              suffix={tForm("daysUnit")}
              description={tForm("attachmentAfterHint")}
              className="sm:max-w-[50%]"
              disabled={disabled}
            />
          )}
        </Section>

        <Section title={tForm("approval")}>
          <SwitchField
            control={form.control}
            name="requiresHrApproval"
            label={tForm("hrApproval")}
            description={tForm("hrApprovalHint")}
            disabled={disabled}
          />
        </Section>

        <FormAlert>{formError}</FormAlert>

        {!readOnly && (
          <div className="flex flex-wrap items-center gap-1 border-t border-rule-soft pt-2">
            {type && (
              <Button type="button" variant="ghost" onClick={() => setConfirming(true)}>
                {type.isActive ? <ArchiveIcon aria-hidden="true" /> : <ArchiveRestoreIcon aria-hidden="true" />}
                {type.isActive ? t("retire.action") : t("restore.action")}
              </Button>
            )}
            <div className="ml-auto flex gap-1">
              {onCancel && (
                <Button type="button" variant="outline" onClick={onCancel}>
                  {tForm("cancel")}
                </Button>
              )}
              {!disabled && (
                <Button type="submit" disabled={save.isPending || (!!type && !form.formState.isDirty)}>
                  {save.isPending ? tForm("saving") : type ? tForm("save") : tForm("create")}
                </Button>
              )}
            </div>
          </div>
        )}
      </form>

      <aside className="self-start @3xl:sticky @3xl:top-0">
        <PolicySummary values={values} />
      </aside>

      {type && (
        <SetActiveDialog
          open={confirming}
          onOpenChange={setConfirming}
          retiring={type.isActive}
          title={t(type.isActive ? "retire.title" : "restore.title", { name: type.name })}
          description={t(type.isActive ? "retire.description" : "restore.description")}
          confirmLabel={t(type.isActive ? "retire.confirm" : "restore.confirm")}
          onConfirm={async () => {
            await setActive.mutateAsync({ id: type.publicId, active: !type.isActive })
            toast.success(t(type.isActive ? "retire.done" : "restore.done", { name: type.name }))
          }}
        />
      )}
    </div>
  )
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <fieldset className="grid gap-2 rounded-md border border-rule-soft p-2">
      <legend className="px-0.5 text-14 font-semibold text-ink">{title}</legend>
      {children}
    </fieldset>
  )
}

function SwitchField({
  control,
  name,
  label,
  description,
  disabled,
  onToggle,
}: {
  control: Control<LeaveTypeInput, unknown, LeaveTypeOutput>
  name: "isPaid" | "allowCarryForward" | "requiresAttachment" | "allowHalfDay" | "requiresHrApproval"
  label: string
  description?: string
  disabled?: boolean
  onToggle?: (on: boolean) => void
}) {
  const id = useId()
  return (
    <Controller
      control={control}
      name={name}
      render={({ field }) => (
        <div className="flex items-start gap-1">
          <Switch
            id={id}
            checked={field.value}
            disabled={disabled}
            onCheckedChange={(checked) => {
              field.onChange(checked)
              onToggle?.(checked)
            }}
            aria-describedby={description ? `${id}-hint` : undefined}
            className="mt-0.25"
          />
          <div className="grid gap-0.25">
            <label htmlFor={id} className="text-14 font-medium">
              {label}
            </label>
            {description && (
              <p id={`${id}-hint`} className="text-13 text-ink-muted">
                {description}
              </p>
            )}
          </div>
        </div>
      )}
    />
  )
}

/** The policy as it will be applied, in sentences, updated as the fields change (like the shift editor). */
function PolicySummary({ values }: { values: Partial<LeaveTypeInput> }) {
  const t = useTranslations("leave.types.summary")
  const num = (value: unknown) => {
    const n = typeof value === "number" ? value : typeof value === "string" && value.trim() !== "" ? Number(value) : NaN
    return Number.isFinite(n) ? n : null
  }
  const annual = num(values.annualEntitlementDays)
  const carry = num(values.maxCarryForwardDays)
  const min = num(values.minDaysPerApplication)
  const max = num(values.maxDaysPerApplication)
  const notice = num(values.noticeDays) ?? 0
  const after = num(values.attachmentRequiredAfterDays)

  const lines = [
    values.isPaid
      ? annual === null
        ? t("paidNoFigure")
        : t("paid", { days: formatDayCount(annual) })
      : t("unpaid"),
    values.isPaid ? (values.allowCarryForward ? t("carry", { days: formatDayCount(carry ?? 0) }) : t("noCarry")) : null,
    notice > 0 ? t("notice", { count: notice }) : t("noNotice"),
    min !== null && max !== null
      ? t("minMax", { min: formatDayCount(min), max: formatDayCount(max) })
      : min !== null
        ? t("min", { min: formatDayCount(min) })
        : max !== null
          ? t("max", { max: formatDayCount(max) })
          : null,
    values.allowHalfDay ? t("halfDay") : t("noHalfDay"),
    values.requiresAttachment ? (after === null ? t("attachmentAlways") : t("attachmentOver", { count: after })) : null,
    values.requiresHrApproval ? t("hr") : t("manager"),
    t("weekends"),
  ].filter((line): line is string => !!line)

  return (
    <section className="rounded-md bg-surface-muted p-2">
      <h3 className="text-14 font-semibold text-ink">{t("title")}</h3>
      <ul className="mt-1 grid list-disc gap-0.5 pl-2 text-14 text-ink">
        {lines.map((line) => (
          <li key={line}>{line}</li>
        ))}
      </ul>
    </section>
  )
}
