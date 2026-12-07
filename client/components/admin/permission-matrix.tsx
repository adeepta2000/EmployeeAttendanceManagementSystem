"use client"

import { PencilIcon, PlusIcon, SaveIcon, Undo2Icon } from "lucide-react"
import { useTranslations } from "next-intl"
import { Fragment, useMemo, useState } from "react"
import { toast } from "sonner"

import { FormAlert, FormNotice } from "@/components/forms/form-alert"
import { ReasonBox } from "@/components/leave/leave-dialogs"
import { PagePanel, panelToolbarClass } from "@/components/page-header"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Input } from "@/components/ui/input"
import { Skeleton } from "@/components/ui/skeleton"
import { Textarea } from "@/components/ui/textarea"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { usePermissionCatalog, useRoleMutations, useRoles, useUser } from "@/lib/api/admin-queries"
import type { PermissionInfo, Role } from "@/lib/api/admin-types"
import { useErrorText, useMessageText } from "@/lib/api/errors"
import { SelfServicePermissions } from "@/lib/permissions"
import { ADMIN_REASON_MAX, roleSchema, ROLE_DESCRIPTION_MAX, ROLE_NAME_MAX } from "@/lib/schemas/admin"
import { cn } from "@/lib/utils"

type Draft = Record<string, string[]>

/**
 * The Roles tab of screen 33: the permission matrix (FR-8.2). A row per permission, grouped by module, a
 * column per role; ticking changes a draft, and one Save sends each changed role. Taking a permission away
 * needs a reason (§4.5), kept in the audit log. A role you hold can lose permissions here but never gain
 * them (separation of duties), and nobody adds a permission they don't hold themselves, self-service ones
 * aside (hold-to-grant, SA-01): such unticked boxes are disabled and say why. The API refuses both anyway.
 */
export function PermissionMatrix() {
  const t = useTranslations("admin.roles")
  const errorText = useErrorText()
  const session = useSession()
  const roles = useRoles()
  const catalog = usePermissionCatalog()
  const me = useUser(session.userId)
  const [draft, setDraft] = useState<Draft>({})
  const [confirming, setConfirming] = useState(false)
  const [editing, setEditing] = useState<Role | "new" | null>(null)

  const heldRoleIds = useMemo(() => new Set(me.data?.roles.map((r) => r.id) ?? []), [me.data])
  const modules = useMemo(() => groupByModule(catalog.data ?? []), [catalog.data])
  const list = roles.data ?? []

  const granted = (role: Role) => draft[role.id] ?? role.permissions
  const changes = list
    .map((role) => {
      const next = granted(role)
      return {
        role,
        added: next.filter((code) => !role.permissions.includes(code)),
        removed: role.permissions.filter((code) => !next.includes(code)),
        next,
      }
    })
    .filter((change) => change.added.length + change.removed.length > 0)

  const toggle = (role: Role, code: string, on: boolean) => {
    const current = granted(role)
    setDraft((d) => ({ ...d, [role.id]: on ? [...current, code] : current.filter((c) => c !== code) }))
  }

  if (roles.isError || catalog.isError) {
    return (
      <PagePanel className="p-2">
        <FormAlert>
          <p>{errorText(roles.error ?? catalog.error)}</p>
        </FormAlert>
      </PagePanel>
    )
  }

  return (
    <PagePanel>
      <div className={panelToolbarClass}>
        <p className="text-13 text-ink-muted">{t("intro")}</p>
        <Button variant="outline" className="ml-auto" onClick={() => setEditing("new")}>
          <PlusIcon aria-hidden="true" />
          {t("add")}
        </Button>
      </div>

      <div className="relative min-h-0 flex-1 overflow-auto">
        {roles.isPending || catalog.isPending ? (
          <div className="grid gap-1 p-2">
            {Array.from({ length: 10 }, (_, i) => (
              <Skeleton key={i} className="h-4 rounded-md" />
            ))}
          </div>
        ) : (
          <table className="w-full border-separate border-spacing-0 text-13">
            <caption className="sr-only">{t("caption")}</caption>
            <thead>
              <tr>
                <th scope="col" className="sticky top-0 left-0 z-30 min-w-[280px] border-b border-rule bg-surface-muted px-2 py-1 text-left font-medium text-ink-muted">
                  {t("permission")}
                </th>
                {list.map((role) => (
                  <th
                    key={role.id}
                    scope="col"
                    className={cn(
                      "sticky top-0 z-20 min-w-[112px] border-b border-l border-rule border-l-rule-soft bg-surface-muted px-1 py-1 text-center align-bottom font-medium text-ink",
                      draft[role.id] && changes.some((c) => c.role.id === role.id) && "bg-brand-soft",
                    )}
                  >
                    <span className="flex items-center justify-center gap-0.25">
                      <span className="truncate" title={role.description ?? role.name}>
                        {role.name}
                      </span>
                      <Button variant="ghost" size="icon-sm" aria-label={t("edit", { name: role.name })} onClick={() => setEditing(role)}>
                        <PencilIcon aria-hidden="true" />
                      </Button>
                    </span>
                    <span className="block text-12 font-normal text-ink-muted">
                      {t("holders", { count: role.userCount })}
                      {heldRoleIds.has(role.id) && ` · ${t("yours")}`}
                    </span>
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {modules.map(([module, permissions]) => (
                <Fragment key={module}>
                  <tr>
                    <th
                      scope="colgroup"
                      colSpan={list.length + 1}
                      className="sticky left-0 border-b border-rule-soft bg-surface px-2 pt-1.5 pb-0.5 text-left text-12 font-semibold tracking-wide text-ink-muted uppercase"
                    >
                      {t(`modules.${module}`)}
                    </th>
                  </tr>
                  {permissions.map((permission) => (
                    <tr key={permission.code} className="group">
                      <th scope="row" className="sticky left-0 z-10 border-b border-rule-soft bg-surface px-2 py-0.75 text-left font-normal group-hover:bg-surface-muted">
                        <span className="block font-mono text-12 text-ink">{permission.code}</span>
                        <span className="block text-12 text-ink-muted">{permission.description}</span>
                      </th>
                      {list.map((role) => {
                        const on = granted(role).includes(permission.code)
                        const changed = on !== role.permissions.includes(permission.code)
                        // A role you hold may lose permissions but never gain them, and you add only what you hold
                        // yourself (self-service permissions aside); the API refuses both too.
                        const adding = !on && !role.permissions.includes(permission.code)
                        const lockReason = !adding
                          ? null
                          : heldRoleIds.has(role.id)
                            ? t("selfGrant")
                            : !SelfServicePermissions.has(permission.code) && !session.permissions.includes(permission.code)
                              ? t("notDelegable")
                              : null
                        const locked = lockReason !== null
                        const box = (
                          <Checkbox
                            checked={on}
                            disabled={locked}
                            onCheckedChange={(next) => toggle(role, permission.code, next === true)}
                            aria-label={t("cell", { role: role.name, permission: permission.code })}
                          />
                        )
                        return (
                          <td
                            key={role.id}
                            className={cn(
                              "border-b border-l border-rule-soft text-center group-hover:bg-surface-muted",
                              changed && "bg-brand-soft group-hover:bg-brand-soft",
                            )}
                          >
                            {locked ? (
                              <Tooltip>
                                <TooltipTrigger asChild>
                                  <span className="inline-flex" tabIndex={0}>
                                    {box}
                                  </span>
                                </TooltipTrigger>
                                <TooltipContent>{lockReason}</TooltipContent>
                              </Tooltip>
                            ) : (
                              box
                            )}
                          </td>
                        )
                      })}
                    </tr>
                  ))}
                </Fragment>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {changes.length > 0 && (
        <div className="flex flex-wrap items-center gap-1 border-t border-rule-soft bg-band px-2 py-1.25" data-surface="dark" role="region" aria-label={t("pending")}>
          <p className="text-14 text-on-band">
            {t("pendingSummary", {
              roles: changes.length,
              added: changes.reduce((n, c) => n + c.added.length, 0),
              removed: changes.reduce((n, c) => n + c.removed.length, 0),
            })}
          </p>
          <Button variant="outline" size="sm" className="ml-auto" onClick={() => setDraft({})}>
            <Undo2Icon aria-hidden="true" />
            {t("discard")}
          </Button>
          <Button size="sm" onClick={() => setConfirming(true)}>
            <SaveIcon aria-hidden="true" />
            {t("review")}
          </Button>
        </div>
      )}

      {confirming && (
        <ConfirmMatrixDialog
          changes={changes}
          onClose={() => setConfirming(false)}
          onSaved={(roleIds) => {
            setDraft((d) => Object.fromEntries(Object.entries(d).filter(([id]) => !roleIds.includes(id))))
            setConfirming(false)
          }}
        />
      )}
      {editing && <RoleDialog role={editing === "new" ? null : editing} onClose={() => setEditing(null)} />}
    </PagePanel>
  )
}

function groupByModule(catalog: PermissionInfo[]): [string, PermissionInfo[]][] {
  const groups = new Map<string, PermissionInfo[]>()
  for (const permission of catalog) groups.set(permission.module, [...(groups.get(permission.module) ?? []), permission])
  return [...groups.entries()]
}

type Change = { role: Role; added: string[]; removed: string[]; next: string[] }

/** Lists every change role by role before it is sent; a reason is required when anything is taken away. */
function ConfirmMatrixDialog({ changes, onClose, onSaved }: { changes: Change[]; onClose: () => void; onSaved: (roleIds: string[]) => void }) {
  const t = useTranslations("admin.roles.confirm")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { setPermissions } = useRoleMutations()
  const [reason, setReason] = useState("")
  const [touched, setTouched] = useState(false)
  const [failure, setFailure] = useState<{ role: string; error: unknown } | null>(null)
  const removing = changes.some((c) => c.removed.length > 0)
  const missing = removing && !reason.trim()

  const submit = async () => {
    setTouched(true)
    if (missing) return
    setFailure(null)
    const saved: string[] = []
    // One role at a time, so a refusal names its role and the ones before it stay saved.
    for (const change of changes) {
      try {
        await setPermissions.mutateAsync({ id: change.role.id, permissions: change.next, reason: change.removed.length ? reason.trim() : null })
        saved.push(change.role.id)
      } catch (error) {
        setFailure({ role: change.role.name, error })
        if (saved.length) onSaved(saved)
        return
      }
    }
    toast.success(t("done", { count: saved.length }))
    onSaved(saved)
  }

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="sm:max-w-[600px]">
        <DialogHeader>
          <DialogTitle>{t("title")}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
        <ul className="grid max-h-[280px] gap-1 overflow-y-auto">
          {changes.map((change) => (
            <li key={change.role.id} className="rounded-md border border-rule-soft p-1 text-13">
              <p className="font-medium text-ink">{t("role", { name: change.role.name, count: change.role.userCount })}</p>
              {change.added.length > 0 && (
                <p className="text-ink">
                  <span className="font-medium">{t("adds")}</span> <span className="font-mono">{change.added.join(", ")}</span>
                </p>
              )}
              {change.removed.length > 0 && (
                <p className="text-danger">
                  <span className="font-medium">{t("removes")}</span> <span className="font-mono">{change.removed.join(", ")}</span>
                </p>
              )}
            </li>
          ))}
        </ul>
        <FormNotice>{t("nextRefresh")}</FormNotice>
        {removing && (
          <ReasonBox
            label={t("reason")}
            value={reason}
            onChange={setReason}
            required
            autoFocus
            maxLength={ADMIN_REASON_MAX}
            error={touched && missing ? messageText("validation.reasonRequired") : undefined}
            onSubmitShortcut={submit}
          />
        )}
        {failure && (
          <FormAlert>
            <p>{t("failed", { role: failure.role, message: errorText(failure.error) })}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button onClick={submit} disabled={setPermissions.isPending}>
            {t("confirm", { count: changes.length })}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Adds a role (with no permissions; tick them in the matrix) or renames one. A built-in role keeps its name. */
function RoleDialog({ role, onClose }: { role: Role | null; onClose: () => void }) {
  const t = useTranslations("admin.roles.dialog")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { create, update } = useRoleMutations()
  const [name, setName] = useState(role?.name ?? "")
  const [description, setDescription] = useState(role?.description ?? "")
  const [errors, setErrors] = useState<Record<string, string>>({})
  const mutation = role ? update : create

  const submit = async () => {
    const parsed = roleSchema.safeParse({ name, description })
    if (!parsed.success) {
      const next: Record<string, string> = {}
      for (const issue of parsed.error.issues) next[String(issue.path[0])] ??= messageText(issue.message) ?? issue.message
      setErrors(next)
      return
    }
    setErrors({})
    try {
      if (role) await update.mutateAsync({ id: role.id, ...parsed.data })
      else await create.mutateAsync({ ...parsed.data, permissions: [] })
      toast.success(role ? t("saved") : t("created", { name: parsed.data.name }))
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="sm:max-w-[480px]">
        <DialogHeader>
          <DialogTitle>{role ? t("editTitle", { name: role.name }) : t("addTitle")}</DialogTitle>
          <DialogDescription>{role?.isSystem ? t("systemNote") : role ? t("editDescription") : t("addDescription")}</DialogDescription>
        </DialogHeader>
        <div className="grid gap-1.5">
          <label className="grid gap-0.5 text-14 font-medium">
            {t("name")}
            <Input
              value={name}
              onChange={(event) => setName(event.target.value)}
              maxLength={ROLE_NAME_MAX}
              disabled={role?.isSystem}
              aria-invalid={!!errors.name}
              autoFocus={!role?.isSystem}
            />
            {errors.name && (
              <span role="alert" className="text-13 font-normal text-danger">
                {errors.name}
              </span>
            )}
          </label>
          <label className="grid gap-0.5 text-14 font-medium">
            {t("descriptionLabel")}
            <Textarea value={description} onChange={(event) => setDescription(event.target.value)} maxLength={ROLE_DESCRIPTION_MAX} rows={3} />
            {errors.description && (
              <span role="alert" className="text-13 font-normal text-danger">
                {errors.description}
              </span>
            )}
          </label>
          {mutation.isError && (
            <FormAlert>
              <p>{errorText(mutation.error)}</p>
            </FormAlert>
          )}
        </div>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button onClick={submit} disabled={mutation.isPending}>
            {role ? t("save") : t("create")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
