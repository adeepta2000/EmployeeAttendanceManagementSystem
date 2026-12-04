"use client"

import { GlobeIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useId, useState } from "react"
import { toast } from "sonner"

import { FormAlert, FormNotice } from "@/components/forms/form-alert"
import { CardTitle, PageBody, PageHeader } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Skeleton } from "@/components/ui/skeleton"
import { Switch } from "@/components/ui/switch"
import { useSystemSettings, useUpdateSettings } from "@/lib/api/admin-queries"
import type { SystemSetting } from "@/lib/api/admin-types"
import { useErrorText } from "@/lib/api/errors"
import { Permissions } from "@/lib/permissions"

import { OvertimeRules } from "./overtime-rules"

const cardClass = "rounded-card bg-surface p-3 shadow-card"

/**
 * Screen 36, System Settings: the business time zone (shown, fixed), the defaults a new shift starts from, which
 * notifications go out, and the overtime rules. Settings need `settings.write`, the OT rules
 * `overtime.configure`; each part shows read-only to someone who can open the screen without its permission.
 */
export function SystemSettingsScreen() {
  const t = useTranslations("admin.settings")
  const errorText = useErrorText()
  const { can } = useSession()
  const settings = useSystemSettings()
  const canWrite = can(Permissions.Settings.Write)

  const byGroup = (group: SystemSetting["group"]) => settings.data?.settings.filter((s) => s.group === group) ?? []

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader title={t("title")} description={t("description")} />
      <PageBody className="grid max-w-[1200px] gap-2">
        {settings.isError && !settings.data ? (
          <FormAlert>
            <p>{errorText(settings.error)}</p>
          </FormAlert>
        ) : (
          <div className="grid gap-2 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
            <section className={cardClass} aria-labelledby="settings-timezone">
              <CardTitle id="settings-timezone">{t("timeZone.title")}</CardTitle>
              <div className="mt-1 flex items-center gap-1 text-16 font-medium text-ink">
                <GlobeIcon aria-hidden="true" className="size-2 text-brand" />
                {settings.data ? settings.data.timeZone : <Skeleton className="h-3 w-16" />}
              </div>
              <p className="mt-1 text-13 text-ink-muted">{t("timeZone.fixed")}</p>
            </section>
            <SettingsGroup
              title={t("shiftDefaults.title")}
              intro={t("shiftDefaults.intro")}
              settings={byGroup("shiftDefaults")}
              loading={settings.isPending}
              canWrite={canWrite}
            />
            <SettingsGroup
              title={t("notifications.title")}
              intro={t("notifications.intro")}
              settings={byGroup("notifications")}
              loading={settings.isPending}
              canWrite={canWrite}
              className="lg:col-span-2"
            />
          </div>
        )}
        <OvertimeRules canWrite={can(Permissions.Overtime.Configure)} />
      </PageBody>
    </div>
  )
}

/** One group of settings with its own Save: integers as minute fields, booleans as switches. */
function SettingsGroup({
  title,
  intro,
  settings,
  loading,
  canWrite,
  className,
}: {
  title: string
  intro: string
  settings: SystemSetting[]
  loading: boolean
  canWrite: boolean
  className?: string
}) {
  const t = useTranslations("admin.settings")
  const errorText = useErrorText()
  const update = useUpdateSettings()
  const headingId = useId()
  const [draft, setDraft] = useState<Record<string, string>>({})
  const [invalid, setInvalid] = useState<Record<string, boolean>>({})

  const value = (setting: SystemSetting) => draft[setting.key] ?? setting.value
  const changed = settings.filter((s) => draft[s.key] !== undefined && draft[s.key] !== s.value)

  const save = async () => {
    const problems: Record<string, boolean> = {}
    for (const setting of changed) {
      if (setting.dataType !== "Integer") continue
      const n = Number(draft[setting.key])
      if (!/^\d+$/.test(draft[setting.key].trim()) || n < (setting.min ?? 0) || n > (setting.max ?? Number.MAX_SAFE_INTEGER)) {
        problems[setting.key] = true
      }
    }
    setInvalid(problems)
    if (Object.keys(problems).length) return
    try {
      await update.mutateAsync(Object.fromEntries(changed.map((s) => [s.key, draft[s.key].trim()])))
      setDraft({})
      toast.success(t("saved"))
    } catch {
      // Shown below.
    }
  }

  return (
    <section className={`${cardClass} ${className ?? ""}`} aria-labelledby={headingId}>
      <CardTitle id={headingId}>{title}</CardTitle>
      <p className="mt-0.5 mb-2 text-13 text-ink-muted">{intro}</p>
      {loading ? (
        <div className="grid gap-1">
          {Array.from({ length: 4 }, (_, i) => (
            <Skeleton key={i} className="h-5 rounded-md" />
          ))}
        </div>
      ) : (
        <ul className="grid gap-1.5 sm:grid-cols-2">
          {settings.map((setting) => (
            <li key={setting.key}>
              <SettingControl
                setting={setting}
                value={value(setting)}
                invalid={!!invalid[setting.key]}
                disabled={!canWrite}
                onChange={(next) => setDraft((d) => ({ ...d, [setting.key]: next }))}
              />
            </li>
          ))}
        </ul>
      )}
      {!canWrite && !loading && <FormNotice className="mt-2">{t("readOnly")}</FormNotice>}
      {update.isError && (
        <FormAlert className="mt-2">
          <p>{errorText(update.error)}</p>
        </FormAlert>
      )}
      {canWrite && changed.length > 0 && (
        <div className="mt-2 flex gap-1">
          <Button onClick={save} disabled={update.isPending}>
            {t("save")}
          </Button>
          <Button
            variant="outline"
            onClick={() => {
              setDraft({})
              setInvalid({})
            }}
          >
            {t("discard")}
          </Button>
        </div>
      )}
    </section>
  )
}

function SettingControl({
  setting,
  value,
  invalid,
  disabled,
  onChange,
}: {
  setting: SystemSetting
  value: string
  invalid: boolean
  disabled: boolean
  onChange: (value: string) => void
}) {
  const t = useTranslations("admin.settings")
  const id = useId()
  const label = t(`keys.${setting.key.replaceAll(".", "_")}`)
  const hint = t("default", { value: setting.dataType === "Boolean" ? t(setting.defaultValue === "true" ? "on" : "off") : setting.defaultValue })

  if (setting.dataType === "Boolean") {
    return (
      <div className="flex items-start justify-between gap-1 rounded-md border border-rule-soft px-1.25 py-1">
        <label htmlFor={id} className="min-w-0">
          <span className="block text-14 font-medium text-ink">{label}</span>
          <span className="block text-12 text-ink-muted">{setting.description}</span>
        </label>
        <Switch id={id} checked={value === "true"} disabled={disabled} onCheckedChange={(on) => onChange(on ? "true" : "false")} />
      </div>
    )
  }

  return (
    <div className="grid gap-0.5">
      <label htmlFor={id} className="text-14 font-medium text-ink">
        {label}
      </label>
      <div className="flex items-center gap-1">
        <Input
          id={id}
          inputMode="numeric"
          value={value}
          disabled={disabled}
          onChange={(event) => onChange(event.target.value)}
          aria-invalid={invalid}
          aria-describedby={`${id}-hint`}
          className="w-12 font-mono"
        />
        <span className="text-13 text-ink-muted">{t("minutes")}</span>
      </div>
      <p id={`${id}-hint`} role={invalid ? "alert" : undefined} className={invalid ? "text-12 text-danger" : "text-12 text-ink-muted"}>
        {invalid ? t("range", { min: setting.min ?? 0, max: setting.max ?? 0 }) : `${setting.description} ${hint}`}
      </p>
    </div>
  )
}
