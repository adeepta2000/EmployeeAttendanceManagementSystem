"use client"

import { zodResolver } from "@hookform/resolvers/zod"
import { useQueries } from "@tanstack/react-query"
import { addDays, format, parseISO } from "date-fns"
import { useTranslations } from "next-intl"
import { useCallback, useMemo, useState } from "react"
import { useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import { SearchBox } from "@/components/data-table/filters"
import { Pagination } from "@/components/data-table/pagination"
import { applyApiErrors } from "@/components/forms/api-errors"
import { CustomField, TextField } from "@/components/forms/fields"
import { FormAlert } from "@/components/forms/form-alert"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Skeleton } from "@/components/ui/skeleton"
import { Textarea } from "@/components/ui/textarea"
import { backend } from "@/lib/api/client"
import { useErrorText } from "@/lib/api/errors"
import { overtimeKeys, useOvertimeAuthorizationMutations, useOvertimeAuthorizations } from "@/lib/api/overtime-queries"
import type { EffectiveOvertimeRule, OvertimeAuthorization } from "@/lib/api/overtime-types"
import { useEmployeeList } from "@/lib/api/queries"
import type { EmployeeSummary } from "@/lib/api/types"
import { formatInstant } from "@/lib/attendance-format"
import { todayInBusinessZone } from "@/lib/dates"
import { formatMinutes } from "@/lib/overtime-format"
import { required } from "@/lib/schemas/fields"
import { m } from "@/lib/schemas/message"
import { OT_AUTHORIZATION_MAX_MINUTES, OT_BULK_MAX_EMPLOYEES, OT_REASON_MAX, raiseOvertimeAuthorizationsSchema } from "@/lib/schemas/overtime"
import { useUrlState } from "@/lib/use-url-state"
import { cn } from "@/lib/utils"

import { CancelAuthorizationDialog, ChangeAuthorizationDialog } from "./overtime-dialogs"

const PRESETS = [60, 90, 120, 180, 240] as const
const PAGE_SIZE = 20
const VIEWS = ["upcoming", "past"] as const

const paramsSchema = z.object({
  view: z.enum(VIEWS).default("upcoming").catch("upcoming"),
  page: z.coerce.number().int().min(1).default(1).catch(1),
})

/** The form holds the minutes as typed (text); they become a number, checked by the API schema, on submit. */
const minutesMessage = m("validation.minutesBetween", { min: 1, max: OT_AUTHORIZATION_MAX_MINUTES })
const formSchema = raiseOvertimeAuthorizationsSchema.extend({
  authorizedMinutes: z
    .string()
    .trim()
    .min(1, required)
    .refine((value) => /^\d+$/.test(value) && Number(value) >= 1 && Number(value) <= OT_AUTHORIZATION_MAX_MINUTES, minutesMessage),
})
type FormValues = z.input<typeof formSchema>
const FIELDS = ["employeeIds", "authorizationDate", "authorizedMinutes", "reason"] as const

/**
 * Screen 17, Team OT Authorization (FR-5.5): a manager authorizes OT before the day for a date and a set of
 * team members, with a reason. Where a department's OT rule is in pre-approved mode only authorized minutes
 * count, so the screen says, per department, whether an authorization matters. Below or beside it, the
 * authorizations already given, which can be changed or withdrawn until their day has passed.
 */
export function OtAuthorization() {
  const t = useTranslations("overtime.authorize")
  const errorText = useErrorText()
  const { employeeId: ownId } = useSession()
  const { raise } = useOvertimeAuthorizationMutations()
  const today = todayInBusinessZone()
  const tomorrow = format(addDays(parseISO(today), 1), "yyyy-MM-dd")

  const form = useForm<FormValues>({
    resolver: zodResolver(formSchema),
    defaultValues: { employeeIds: [], authorizationDate: tomorrow, authorizedMinutes: "120", reason: "" },
  })
  const values = useWatch({ control: form.control })
  const date = values.authorizationDate && values.authorizationDate >= today ? values.authorizationDate : undefined
  const [formError, setFormError] = useState<string | null>(null)

  const onSubmit = form.handleSubmit(async (valid) => {
    setFormError(null)
    try {
      const minutes = Number(valid.authorizedMinutes)
      const created = await raise.mutateAsync({ ...valid, authorizedMinutes: minutes })
      toast.success(t("done", { count: created.length, date: format(parseISO(valid.authorizationDate), "EEE d MMM"), minutes: formatMinutes(minutes) }))
      form.reset({ ...valid, employeeIds: [] })
    } catch (error) {
      if (!applyApiErrors(error, form.setError, FIELDS, { "overtime_authorization.past_date": "authorizationDate", "overtime_authorization.before_joining": "employeeIds" })) {
        setFormError(errorText(error))
      }
    }
  })

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader title={t("title")} description={t("description")} />

      <PageBody className="grid items-start gap-2 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
        <form onSubmit={onSubmit} noValidate className="grid gap-2 rounded-card bg-surface p-2 shadow-card sm:p-3" aria-labelledby="ot-new">
          <CardTitle id="ot-new">{t("newTitle")}</CardTitle>

          <div className="grid gap-1.5 sm:grid-cols-[180px_minmax(0,1fr)]">
            <TextField control={form.control} name="authorizationDate" label={t("date")} type="date" required />
            <div className="grid gap-0.5">
              <TextField control={form.control} name="authorizedMinutes" label={t("minutes")} inputMode="numeric" suffix={t("minutesSuffix")} required mono />
              <div className="flex flex-wrap gap-0.5" role="group" aria-label={t("presets")}>
                {PRESETS.map((minutes) => (
                  <button
                    key={minutes}
                    type="button"
                    aria-pressed={values.authorizedMinutes === String(minutes)}
                    onClick={() => form.setValue("authorizedMinutes", String(minutes), { shouldValidate: true })}
                    className={cn(
                      "h-4 rounded-pill border px-1 font-mono text-12",
                      values.authorizedMinutes === String(minutes) ? "border-brand bg-brand text-on-band" : "border-rule text-ink hover:bg-surface-muted",
                    )}
                  >
                    {formatMinutes(minutes)}
                  </button>
                ))}
              </div>
            </div>
          </div>

          <CustomField
            control={form.control}
            name="employeeIds"
            label={t("members")}
            required
            render={(field, control) => (
              <TeamPicker
                ownId={ownId}
                date={date}
                selected={(field.value as string[] | undefined) ?? []}
                onChange={(ids) => field.onChange(ids)}
                describedBy={control["aria-describedby"]}
              />
            )}
          />

          <CustomField
            control={form.control}
            name="reason"
            label={t("reason")}
            description={t("reasonHint")}
            required
            render={(field, control) => (
              <Textarea
                {...control}
                value={(field.value as string | undefined) ?? ""}
                onChange={(event) => field.onChange(event.target.value)}
                onBlur={field.onBlur}
                maxLength={OT_REASON_MAX}
                rows={2}
              />
            )}
          />

          {formError && (
            <FormAlert>
              <p>{formError}</p>
            </FormAlert>
          )}

          <div className="flex flex-wrap items-center justify-between gap-1">
            <p className="text-13 text-ink-muted">
              {(values.employeeIds?.length ?? 0) > 0 && date
                ? t("summary", {
                    count: values.employeeIds!.length,
                    date: format(parseISO(date), "EEE d MMM"),
                    minutes: /^\d+$/.test(values.authorizedMinutes ?? "") ? formatMinutes(Number(values.authorizedMinutes)) : "—",
                  })
                : t("summaryEmpty")}
            </p>
            <Button type="submit" disabled={raise.isPending}>
              {t("submit", { count: values.employeeIds?.length ?? 0 })}
            </Button>
          </div>
        </form>

        <AuthorizationList today={today} />
      </PageBody>
    </div>
  )
}

/**
 * The team to choose from: active employees in the manager's scope, never the manager (BR-09). Someone who
 * already has OT authorized on the date can't be chosen again (change that one instead). Each department says
 * whether its OT is pre-approved, i.e. whether an authorization makes any difference there.
 */
function TeamPicker({
  ownId,
  date,
  selected,
  onChange,
  describedBy,
}: {
  ownId: string | null
  date: string | undefined
  selected: string[]
  onChange: (ids: string[]) => void
  describedBy: string | undefined
}) {
  const t = useTranslations("overtime.authorize")
  const [search, setSearch] = useState("")
  const team = useEmployeeList({ search: search || undefined, isActive: "true", sortBy: "Name", pageSize: 100 })
  const existing = useOvertimeAuthorizations(
    { fromDate: date, toDate: date, status: "Authorized", pageSize: 200 },
    !!date,
  )
  const authorized = useMemo(
    () => new Map((existing.data?.items ?? []).map((a) => [a.employee.publicId, a.authorizedMinutes])),
    [existing.data],
  )
  const members = useMemo(() => (team.data?.items ?? []).filter((employee) => employee.publicId !== ownId), [team.data, ownId])
  const modes = useDepartmentModes(members, date)

  const selectable = members.filter((member) => !authorized.has(member.publicId))
  const chosen = new Set(selected)
  const allChosen = selectable.length > 0 && selectable.every((member) => chosen.has(member.publicId))

  const toggle = (id: string) => onChange(chosen.has(id) ? selected.filter((other) => other !== id) : [...selected, id])
  const setSearchStable = useCallback((value: string) => setSearch(value), [])

  return (
    <div className="grid gap-1" aria-describedby={describedBy}>
      <div className="flex flex-wrap items-center gap-1">
        <SearchBox value={search} onChange={setSearchStable} label={t("search")} placeholder={t("search")} />
        <span className="text-13 text-ink-muted" aria-live="polite">
          {t("chosen", { count: selected.length, max: OT_BULK_MAX_EMPLOYEES })}
        </span>
      </div>

      {modes.length > 0 && (
        <ul className="grid gap-0.25 text-13">
          {modes.map((mode) => (
            <li key={mode.department.publicId} className={cn(mode.preApproval ? "text-ink" : "text-ink-muted")}>
              <span className="font-medium">{mode.department.name}: </span>
              {mode.preApproval ? t("modePre") : mode.hasRule ? t("modeAuto") : t("modeNone")}
            </li>
          ))}
        </ul>
      )}

      <div className="rounded-md border border-rule">
        <div className="flex h-5 items-center gap-1 border-b border-rule-soft bg-surface-muted px-1">
          <Checkbox
            checked={allChosen ? true : selected.length > 0 ? "indeterminate" : false}
            onCheckedChange={(next) =>
              onChange(next === true ? [...new Set([...selected, ...selectable.map((member) => member.publicId)])] : [])
            }
            aria-label={t("selectAll")}
            disabled={selectable.length === 0}
          />
          <span className="text-13 text-ink-muted">
            {team.data ? t("teamCount", { count: members.length }) : t("loadingTeam")}
            {team.data && team.data.totalCount > team.data.items.length && ` · ${t("narrow")}`}
          </span>
        </div>
        {team.isPending ? (
          <div className="grid gap-0.5 p-1" aria-hidden="true">
            {Array.from({ length: 4 }, (_, index) => (
              <Skeleton key={index} className="h-3 rounded-sm" />
            ))}
          </div>
        ) : members.length === 0 ? (
          <p className="p-1.5 text-14 text-ink-muted">{search ? t("noMatch") : t("noTeam")}</p>
        ) : (
          <ul className="max-h-[320px] divide-y divide-rule-soft overflow-y-auto">
            {members.map((member) => {
              const already = authorized.get(member.publicId)
              const id = `ot-member-${member.publicId}`
              return (
                <li key={member.publicId} className={cn("flex items-center gap-1 px-1 py-0.75", chosen.has(member.publicId) && "bg-brand-soft")}>
                  <Checkbox
                    id={id}
                    checked={chosen.has(member.publicId)}
                    onCheckedChange={() => toggle(member.publicId)}
                    disabled={already !== undefined}
                    aria-label={member.fullName}
                  />
                  <label htmlFor={id} className="flex min-w-0 flex-1 flex-wrap items-baseline gap-x-1 text-14">
                    <span className="truncate font-medium text-ink">{member.fullName}</span>
                    <span className="font-mono text-12 text-ink-muted">{member.employeeCode}</span>
                    <span className="text-12 text-ink-muted">{member.department.name}</span>
                  </label>
                  {already !== undefined && <span className="shrink-0 text-12 text-ink-muted">{t("already", { minutes: formatMinutes(already) })}</span>}
                </li>
              )
            })}
          </ul>
        )}
      </div>
    </div>
  )
}

/** Per department of the listed members: whether its working-day OT rule on the date is in pre-approved mode. */
function useDepartmentModes(members: EmployeeSummary[], date: string | undefined) {
  const departments = useMemo(() => {
    const seen = new Map<string, EmployeeSummary["department"]>()
    for (const member of members) seen.set(member.department.publicId, member.department)
    return [...seen.values()].sort((a, b) => a.name.localeCompare(b.name))
  }, [members])

  const results = useQueries({
    queries: departments.map((department) => ({
      queryKey: overtimeKeys.effectiveRules(department.publicId, date ?? ""),
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        backend.get<EffectiveOvertimeRule[]>("overtime-rules/effective", { departmentId: department.publicId, date }, signal),
      enabled: !!date,
      staleTime: 5 * 60_000,
    })),
  })

  return departments.flatMap((department, index) => {
    const rules = results[index]?.data
    if (!rules) return []
    const working = rules.find((rule) => rule.dayType === "Working")?.rule
    return [{ department, preApproval: !!working?.requiresPreApproval, hasRule: !!working }]
  })
}

/** What has been authorized: upcoming ones can be changed or withdrawn until their day has passed. */
function AuthorizationList({ today }: { today: string }) {
  const t = useTranslations("overtime.authorize")
  const errorText = useErrorText()
  const [params, setParams] = useUrlState(paramsSchema)
  const yesterday = format(addDays(parseISO(today), -1), "yyyy-MM-dd")
  const list = useOvertimeAuthorizations(
    params.view === "upcoming"
      ? { fromDate: today, page: params.page, pageSize: PAGE_SIZE }
      : { toDate: yesterday, page: params.page, pageSize: PAGE_SIZE },
  )
  const [changing, setChanging] = useState<OvertimeAuthorization | null>(null)
  const [withdrawing, setWithdrawing] = useState<OvertimeAuthorization | null>(null)

  // Latest date first, as the API pages them.
  const items = list.data?.items ?? []

  return (
    <section className="flex flex-col rounded-card bg-surface shadow-card" aria-labelledby="ot-given">
      <div className="flex flex-wrap items-center justify-between gap-1 border-b border-rule-soft px-2 py-1.5 sm:px-3">
        <CardTitle id="ot-given">{t("listTitle")}</CardTitle>
        <div role="tablist" aria-label={t("viewLabel")} className="flex gap-0.5">
          {VIEWS.map((view) => (
            <button
              key={view}
              type="button"
              role="tab"
              aria-selected={params.view === view}
              onClick={() => setParams({ view, page: 1 })}
              className={cn(
                "h-4 rounded-pill px-1 text-13 font-medium",
                params.view === view ? "bg-brand text-on-band" : "text-ink-muted not-aria-selected:hover:bg-surface-muted",
              )}
            >
              {t(`views.${view}`)}
            </button>
          ))}
        </div>
      </div>

      {list.isError && !list.data ? (
        <div className="p-2">
          <FormAlert>
            <p>{errorText(list.error)}</p>
          </FormAlert>
        </div>
      ) : list.isPending ? (
        <div className="grid gap-1 p-2" aria-hidden="true">
          {Array.from({ length: 3 }, (_, index) => (
            <Skeleton key={index} className="h-6 rounded-md" />
          ))}
        </div>
      ) : items.length === 0 ? (
        <p className="px-2 py-3 text-14 text-ink-muted sm:px-3">{t(`empty.${params.view}`)}</p>
      ) : (
        <ul className={cn("divide-y divide-rule-soft", list.isPlaceholderData && "opacity-60")}>
          {items.map((authorization) => {
            const changeable = authorization.status === "Authorized" && authorization.authorizationDate >= today
            return (
              <li key={authorization.publicId} className="grid gap-0.5 px-2 py-1.25 sm:grid-cols-[minmax(0,1fr)_auto] sm:items-center sm:px-3">
                <div className="min-w-0">
                  <p className="flex flex-wrap items-baseline gap-x-1 text-14">
                    <span className="font-semibold text-ink">{format(parseISO(authorization.authorizationDate), "EEE d MMM")}</span>
                    <span className="font-medium text-ink">{authorization.employee.fullName}</span>
                    <span className="font-mono text-13 font-semibold">{formatMinutes(authorization.authorizedMinutes)}</span>
                    {authorization.status === "Cancelled" && (
                      <span className="rounded-pill border border-rule bg-surface-muted px-0.5 text-12 text-ink-muted line-through decoration-1">{t("cancelled")}</span>
                    )}
                  </p>
                  <p className="line-clamp-2 text-13 text-ink-muted">
                    {authorization.reason} · {t("by", { name: authorization.requestedBy.fullName, time: formatInstant(authorization.requestedAtUtc) })}
                  </p>
                </div>
                {changeable && (
                  <div className="flex gap-0.5">
                    <Button size="sm" variant="outline" onClick={() => setChanging(authorization)}>
                      {t("changeAction")}
                    </Button>
                    <Button size="sm" variant="ghost" onClick={() => setWithdrawing(authorization)}>
                      {t("withdrawAction")}
                    </Button>
                  </div>
                )}
              </li>
            )
          })}
        </ul>
      )}

      {list.data && list.data.totalPages > 1 && (
        <Pagination
          page={list.data.page}
          pageSize={list.data.pageSize}
          totalCount={list.data.totalCount}
          totalPages={list.data.totalPages}
          pageSizes={[PAGE_SIZE]}
          onPageChange={(page) => setParams({ page })}
          onPageSizeChange={() => undefined}
        />
      )}

      {changing && <ChangeAuthorizationDialog authorization={changing} onClose={() => setChanging(null)} />}
      {withdrawing && <CancelAuthorizationDialog authorization={withdrawing} onClose={() => setWithdrawing(null)} />}
    </section>
  )
}

