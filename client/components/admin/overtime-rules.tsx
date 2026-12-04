"use client"

import { zodResolver } from "@hookform/resolvers/zod"
import { ArchiveIcon, ArchiveRestoreIcon, PencilIcon, PlusIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useMemo, useState } from "react"
import { useForm } from "react-hook-form"
import { toast } from "sonner"
import type { z } from "zod"

import { applyApiErrors } from "@/components/forms/api-errors"
import { CustomField, SelectField, TextField } from "@/components/forms/fields"
import { FormAlert, FormNotice } from "@/components/forms/form-alert"
import { CardTitle } from "@/components/page-header"
import { StatusPill } from "@/components/status-pill"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Skeleton } from "@/components/ui/skeleton"
import { Switch } from "@/components/ui/switch"
import { useOvertimeRuleMutations, useOvertimeRules } from "@/lib/api/admin-queries"
import { useErrorText } from "@/lib/api/errors"
import type { OvertimeRule } from "@/lib/api/overtime-types"
import { useDepartments } from "@/lib/api/queries"
import { DayTypes } from "@/lib/api/scheduling-types"
import { formatMinutes } from "@/lib/attendance-format"
import { formatDate, todayInBusinessZone } from "@/lib/dates"
import { overtimeRuleSchema, type OvertimeRuleInput } from "@/lib/schemas/admin"
import { cn } from "@/lib/utils"

type RuleOutput = z.output<typeof overtimeRuleSchema>

const FIELDS = [
  "name",
  "departmentId",
  "dayType",
  "multiplier",
  "minimumMinutes",
  "roundingMinutes",
  "roundingMode",
  "dailyCapMinutes",
  "monthlyCapMinutes",
  "requiresPreApproval",
  "effectiveFrom",
  "effectiveTo",
] as const

/**
 * The overtime rules (FR-5.1 to FR-5.5), on System Settings: one row per department (or the company default) and
 * day type, effective-dated. History is never rewritten: a rule already used by OT records changes only its name
 * and end date, and a new rule from a date ends the one it replaces the day before (the API enforces both).
 */
export function OvertimeRules({ canWrite }: { canWrite: boolean }) {
  const t = useTranslations("admin.settings.ot")
  const errorText = useErrorText()
  const rules = useOvertimeRules()
  const { setActive } = useOvertimeRuleMutations()
  const [editing, setEditing] = useState<OvertimeRule | "new" | null>(null)
  const [showRetired, setShowRetired] = useState(false)

  const list = useMemo(
    () =>
      [...(rules.data ?? [])]
        .filter((rule) => showRetired || rule.isActive)
        .sort(
          (a, b) =>
            (a.department?.name ?? "").localeCompare(b.department?.name ?? "") ||
            DayTypes.indexOf(a.dayType) - DayTypes.indexOf(b.dayType) ||
            b.effectiveFrom.localeCompare(a.effectiveFrom),
        ),
    [rules.data, showRetired],
  )

  const toggle = async (rule: OvertimeRule) => {
    try {
      await setActive.mutateAsync({ id: rule.publicId, active: !rule.isActive })
      toast.success(rule.isActive ? t("retired", { name: rule.name }) : t("restored", { name: rule.name }))
    } catch (error) {
      toast.error(errorText(error))
    }
  }

  return (
    <section className="rounded-card bg-surface p-3 shadow-card" aria-labelledby="ot-rules-title">
      <div className="flex flex-wrap items-start justify-between gap-1">
        <div>
          <CardTitle id="ot-rules-title">{t("title")}</CardTitle>
          <p className="mt-0.5 max-w-[720px] text-13 text-ink-muted">{t("intro")}</p>
        </div>
        <div className="flex items-center gap-1">
          <label className="flex items-center gap-0.5 text-13 text-ink-muted">
            <Switch size="sm" checked={showRetired} onCheckedChange={setShowRetired} />
            {t("showRetired")}
          </label>
          {canWrite && (
            <Button onClick={() => setEditing("new")}>
              <PlusIcon aria-hidden="true" />
              {t("add")}
            </Button>
          )}
        </div>
      </div>
      {!canWrite && <FormNotice className="mt-1.5">{t("readOnly")}</FormNotice>}
      {rules.isError ? (
        <FormAlert className="mt-2">
          <p>{errorText(rules.error)}</p>
        </FormAlert>
      ) : rules.isPending ? (
        <Skeleton className="mt-2 h-20 rounded-lg" />
      ) : list.length === 0 ? (
        <p className="mt-2 rounded-lg bg-surface-muted p-2 text-center text-14 text-ink-muted">{t("empty")}</p>
      ) : (
        <div className="mt-2 overflow-x-auto">
          <table className="w-full text-13">
            <caption className="sr-only">{t("caption")}</caption>
            <thead>
              <tr className="border-b border-rule text-left text-12 text-ink-muted">
                <th scope="col" className="py-0.75 pr-1 font-medium">{t("columns.rule")}</th>
                <th scope="col" className="py-0.75 pr-1 font-medium">{t("columns.dayType")}</th>
                <th scope="col" className="py-0.75 pr-1 text-right font-medium">{t("columns.multiplier")}</th>
                <th scope="col" className="py-0.75 pr-1 font-medium">{t("columns.counting")}</th>
                <th scope="col" className="py-0.75 pr-1 font-medium">{t("columns.caps")}</th>
                <th scope="col" className="py-0.75 pr-1 font-medium">{t("columns.effective")}</th>
                {canWrite && (
                  <th scope="col" className="py-0.75 text-right font-medium">
                    <span className="sr-only">{t("columns.actions")}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {list.map((rule) => (
                <tr key={rule.publicId} className={cn("border-b border-rule-soft align-top", !rule.isActive && "text-ink-muted")}>
                  <th scope="row" className="py-1 pr-1 text-left font-normal">
                    <span className="block font-medium text-ink">{rule.name}</span>
                    <span className="block text-12 text-ink-muted">
                      {rule.department ? rule.department.name : t("companyDefault")}
                      {!rule.isActive && ` · ${t("retiredLabel")}`}
                    </span>
                  </th>
                  <td className="py-1 pr-1">
                    {rule.dayType === "Working" ? t("working") : <StatusPill status={rule.dayType === "Holiday" ? "holiday" : "weeklyOff"} showLabel />}
                  </td>
                  <td className="py-1 pr-1 text-right font-mono">{rule.multiplier}×</td>
                  <td className="py-1 pr-1">
                    {t("counting", { minimum: rule.minimumMinutes, rounding: rule.roundingMinutes, mode: t(`modes.${rule.roundingMode}`) })}
                    {rule.requiresPreApproval && <span className="block text-12 font-medium text-ink">{t("preApproved")}</span>}
                  </td>
                  <td className="py-1 pr-1 tabular-nums">
                    {t("caps", {
                      daily: rule.dailyCapMinutes ? formatMinutes(rule.dailyCapMinutes) : t("none"),
                      monthly: rule.monthlyCapMinutes ? formatMinutes(rule.monthlyCapMinutes) : t("none"),
                    })}
                  </td>
                  <td className="py-1 pr-1 tabular-nums">
                    {rule.effectiveTo
                      ? t("between", { from: formatDate(rule.effectiveFrom), to: formatDate(rule.effectiveTo) })
                      : t("since", { from: formatDate(rule.effectiveFrom) })}
                  </td>
                  {canWrite && (
                    <td className="py-0.5 text-right whitespace-nowrap">
                      <Button variant="ghost" size="icon-sm" aria-label={t("edit", { name: rule.name })} onClick={() => setEditing(rule)}>
                        <PencilIcon aria-hidden="true" />
                      </Button>
                      <Button
                        variant="ghost"
                        size="icon-sm"
                        aria-label={rule.isActive ? t("retire", { name: rule.name }) : t("restore", { name: rule.name })}
                        onClick={() => toggle(rule)}
                        disabled={setActive.isPending}
                      >
                        {rule.isActive ? <ArchiveIcon aria-hidden="true" /> : <ArchiveRestoreIcon aria-hidden="true" />}
                      </Button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && <RuleDialog rule={editing === "new" ? null : editing} onClose={() => setEditing(null)} />}
    </section>
  )
}

function toInput(rule: OvertimeRule | null): OvertimeRuleInput {
  if (!rule) {
    return {
      name: "",
      departmentId: "",
      dayType: "Working",
      multiplier: "1.5",
      minimumMinutes: "30",
      roundingMinutes: "15",
      roundingMode: "Down",
      dailyCapMinutes: "240",
      monthlyCapMinutes: "",
      requiresPreApproval: false,
      effectiveFrom: todayInBusinessZone(),
      effectiveTo: "",
    }
  }
  return {
    name: rule.name,
    departmentId: rule.department?.publicId ?? "",
    dayType: rule.dayType,
    multiplier: String(rule.multiplier),
    minimumMinutes: String(rule.minimumMinutes),
    roundingMinutes: String(rule.roundingMinutes),
    roundingMode: rule.roundingMode,
    dailyCapMinutes: rule.dailyCapMinutes === null ? "" : String(rule.dailyCapMinutes),
    monthlyCapMinutes: rule.monthlyCapMinutes === null ? "" : String(rule.monthlyCapMinutes),
    requiresPreApproval: rule.requiresPreApproval,
    effectiveFrom: rule.effectiveFrom,
    effectiveTo: rule.effectiveTo ?? "",
  }
}

function RuleDialog({ rule, onClose }: { rule: OvertimeRule | null; onClose: () => void }) {
  const t = useTranslations("admin.settings.ot.form")
  const tRules = useTranslations("admin.settings.ot")
  const errorText = useErrorText()
  const departments = useDepartments()
  const { save } = useOvertimeRuleMutations()
  const [formError, setFormError] = useState<string | null>(null)
  const form = useForm<OvertimeRuleInput, unknown, RuleOutput>({
    resolver: zodResolver(overtimeRuleSchema),
    defaultValues: toInput(rule),
  })

  const submit = form.handleSubmit(async (values) => {
    setFormError(null)
    try {
      const saved = await save.mutateAsync({ id: rule?.publicId ?? null, body: values })
      toast.success(rule ? tRules("saved", { name: saved.name }) : tRules("created", { name: saved.name }))
      onClose()
    } catch (error) {
      if (!applyApiErrors(error, form.setError, FIELDS)) setFormError(errorText(error))
    }
  })

  const departmentOptions = (departments.data ?? []).filter((d) => d.isActive).map((d) => ({ value: d.publicId, label: d.name }))

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="sm:max-w-[720px]">
        <DialogHeader>
          <DialogTitle>{rule ? t("editTitle", { name: rule.name }) : t("addTitle")}</DialogTitle>
          <DialogDescription>{rule ? t("editDescription") : t("addDescription")}</DialogDescription>
        </DialogHeader>
        <form id="ot-rule-form" onSubmit={submit} noValidate className="grid max-h-[60vh] gap-1.5 overflow-y-auto px-0.25 sm:grid-cols-2">
          <TextField control={form.control} name="name" label={t("name")} required className="sm:col-span-2" />
          <SelectField control={form.control} name="departmentId" label={t("department")} options={departmentOptions} noneLabel={t("companyDefault")} />
          <SelectField
            control={form.control}
            name="dayType"
            label={t("dayType")}
            required
            options={DayTypes.map((d) => ({ value: d, label: t(`dayTypes.${d}`) }))}
          />
          <TextField control={form.control} name="multiplier" label={t("multiplier")} required inputMode="decimal" mono suffix="×" />
          <TextField control={form.control} name="minimumMinutes" label={t("minimum")} required inputMode="numeric" mono suffix={t("min")} description={t("minimumHint")} />
          <TextField control={form.control} name="roundingMinutes" label={t("rounding")} required inputMode="numeric" mono suffix={t("min")} />
          <SelectField
            control={form.control}
            name="roundingMode"
            label={t("roundingMode")}
            required
            options={[
              { value: "Down", label: tRules("modes.Down") },
              { value: "Nearest", label: tRules("modes.Nearest") },
            ]}
          />
          <TextField control={form.control} name="dailyCapMinutes" label={t("dailyCap")} inputMode="numeric" mono suffix={t("min")} description={t("capHint")} />
          <TextField control={form.control} name="monthlyCapMinutes" label={t("monthlyCap")} inputMode="numeric" mono suffix={t("min")} description={t("capHint")} />
          <TextField control={form.control} name="effectiveFrom" label={t("effectiveFrom")} type="date" required />
          <TextField control={form.control} name="effectiveTo" label={t("effectiveTo")} type="date" description={t("effectiveToHint")} />
          <CustomField
            control={form.control}
            name="requiresPreApproval"
            label={t("preApproval")}
            description={t("preApprovalHint")}
            className="sm:col-span-2"
            render={(field, control) => (
              <Switch {...control} checked={field.value === true} onCheckedChange={(on) => field.onChange(on)} />
            )}
          />
          {rule && <FormNotice className="sm:col-span-2">{t("historyNote")}</FormNotice>}
          {formError && (
            <FormAlert className="sm:col-span-2">
              <p>{formError}</p>
            </FormAlert>
          )}
        </form>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button type="submit" form="ot-rule-form" disabled={save.isPending}>
            {rule ? t("save") : t("create")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
