"use client"

import { KeyRoundIcon, LockOpenIcon, MailIcon, UserCheckIcon, UserXIcon } from "lucide-react"
import Link from "next/link"
import { useTranslations } from "next-intl"
import { useEffect, useId, useState } from "react"
import { toast } from "sonner"

import { FormAlert, FormNotice } from "@/components/forms/form-alert"
import { ReasonBox } from "@/components/leave/leave-dialogs"
import { useSession } from "@/components/shell/session-context"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Input } from "@/components/ui/input"
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import { Skeleton } from "@/components/ui/skeleton"
import { useRoles, useUnlinkedEmployees, useUser, useUserMutations } from "@/lib/api/admin-queries"
import type { Role, UnlinkedEmployee, UserAccount } from "@/lib/api/admin-types"
import { useErrorText, useMessageText } from "@/lib/api/errors"
import { formatInstant } from "@/lib/attendance-format"
import { ADMIN_REASON_MAX, createUserSchema } from "@/lib/schemas/admin"
import { cn } from "@/lib/utils"

import { AccountStatusBadge } from "./account-status"

/**
 * One account in a drawer: who it is, its roles (changed here), and the actions an administrator takes on
 * it. On your own account the roles and status are read-only, as the API requires (separation of duties).
 */
export function UserSheet({ userId, onClose }: { userId: string | undefined; onClose: () => void }) {
  const t = useTranslations("admin.users.sheet")
  const errorText = useErrorText()
  const session = useSession()
  const user = useUser(userId)
  const roles = useRoles()
  const { setRoles, activate, unlock, sendResetLink } = useUserMutations()
  const [chosen, setChosen] = useState<string[] | null>(null)
  const [deactivating, setDeactivating] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const account = user.data
  const self = !!account && account.id === session.userId

  // A different account, or a fresh copy after a save, starts from what it holds now.
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the editor's draft resets when its source changes
    setChosen(null)
    setError(null)
  }, [userId, account?.roles])

  const held = account?.roles.map((r) => r.id) ?? []
  const draft = chosen ?? held
  const dirty = chosen !== null && (draft.length !== held.length || draft.some((id) => !held.includes(id)))

  const run = async (action: () => Promise<unknown>, success?: string) => {
    setError(null)
    try {
      await action()
      if (success) toast.success(success)
    } catch (caught) {
      setError(caught)
    }
  }

  return (
    <Sheet open={!!userId} onOpenChange={(next) => !next && onClose()}>
      <SheetContent closeLabel={t("close")}>
        <SheetHeader>
          <SheetTitle>{account ? (account.employee?.fullName ?? account.email) : t("loading")}</SheetTitle>
          <SheetDescription>{account ? account.email : " "}</SheetDescription>
        </SheetHeader>
        <SheetBody className="grid content-start gap-2">
          {user.isError ? (
            <FormAlert>
              <p>{errorText(user.error)}</p>
            </FormAlert>
          ) : !account ? (
            <Skeleton className="h-20 rounded-lg" />
          ) : (
            <>
              <dl className="grid grid-cols-[auto_1fr] gap-x-2 gap-y-0.75 text-14">
                <dt className="text-ink-muted">{t("status")}</dt>
                <dd>
                  <AccountStatusBadge user={account} />
                  {account.isLockedOut && account.lockoutEndUtc && (
                    <span className="ml-1 text-13 text-ink-muted">{t("lockedUntil", { time: formatInstant(account.lockoutEndUtc) })}</span>
                  )}
                </dd>
                <dt className="text-ink-muted">{t("employee")}</dt>
                <dd>
                  {account.employee ? (
                    <Link href={`/employees/${account.employee.id}`} className="text-ink underline-offset-2 hover:underline">
                      {account.employee.fullName} · <span className="font-mono">{account.employee.employeeCode}</span>
                      {account.employee.departmentName ? ` · ${account.employee.departmentName}` : ""}
                    </Link>
                  ) : (
                    <span className="text-ink-muted">{t("noEmployee")}</span>
                  )}
                </dd>
                <dt className="text-ink-muted">{t("lastLogin")}</dt>
                <dd className="tabular-nums">{account.lastLoginUtc ? formatInstant(account.lastLoginUtc) : t("never")}</dd>
                <dt className="text-ink-muted">{t("created")}</dt>
                <dd className="tabular-nums">{formatInstant(account.createdAt)}</dd>
                {account.mustChangePassword && (
                  <>
                    <dt className="text-ink-muted">{t("password")}</dt>
                    <dd>{t("mustChange")}</dd>
                  </>
                )}
              </dl>

              {self && <FormNotice>{t("selfNotice")}</FormNotice>}

              <fieldset className="grid gap-1" disabled={self || !account.isActive}>
                <legend className="mb-0.5 text-14 font-semibold text-ink">{t("roles")}</legend>
                {roles.data ? (
                  <RolePicker roles={roles.data} value={draft} onChange={setChosen} />
                ) : (
                  <Skeleton className="h-12 rounded-md" />
                )}
                <p className="text-12 text-ink-muted">{t("rolesNote")}</p>
                {dirty && (
                  <div className="flex gap-1">
                    <Button
                      size="sm"
                      disabled={draft.length === 0 || setRoles.isPending}
                      onClick={() => run(() => setRoles.mutateAsync({ id: account.id, roleIds: draft }), t("rolesSaved"))}
                    >
                      {t("saveRoles")}
                    </Button>
                    <Button size="sm" variant="outline" onClick={() => setChosen(null)}>
                      {t("undo")}
                    </Button>
                    {draft.length === 0 && <p className="self-center text-12 text-danger">{t("atLeastOne")}</p>}
                  </div>
                )}
              </fieldset>

              {error !== null && (
                <FormAlert>
                  <p>{errorText(error)}</p>
                </FormAlert>
              )}
            </>
          )}
        </SheetBody>
        {account && (
          <SheetFooter>
            {account.isActive && (
              <Button
                variant="outline"
                size="sm"
                disabled={sendResetLink.isPending}
                onClick={() => run(() => sendResetLink.mutateAsync(account.id), t("resetSent", { email: account.email }))}
              >
                <MailIcon aria-hidden="true" />
                {t("sendReset")}
              </Button>
            )}
            {account.isLockedOut && (
              <Button variant="outline" size="sm" disabled={unlock.isPending} onClick={() => run(() => unlock.mutateAsync(account.id), t("unlocked"))}>
                <LockOpenIcon aria-hidden="true" />
                {t("unlock")}
              </Button>
            )}
            {!self &&
              (account.isActive ? (
                <Button variant="destructive" size="sm" className="ml-auto" onClick={() => setDeactivating(true)}>
                  <UserXIcon aria-hidden="true" />
                  {t("deactivate")}
                </Button>
              ) : (
                <Button
                  size="sm"
                  className="ml-auto"
                  disabled={activate.isPending}
                  onClick={() => run(() => activate.mutateAsync(account.id), t("activated"))}
                >
                  <UserCheckIcon aria-hidden="true" />
                  {t("activate")}
                </Button>
              ))}
          </SheetFooter>
        )}
      </SheetContent>
      {deactivating && account && <DeactivateDialog user={account} onClose={() => setDeactivating(false)} />}
    </Sheet>
  )
}

function RolePicker({ roles, value, onChange }: { roles: Role[]; value: string[]; onChange: (value: string[]) => void }) {
  const id = useId()
  return (
    <ul className="grid gap-0.5">
      {roles.map((role) => {
        const checked = value.includes(role.id)
        return (
          <li key={role.id} className="flex items-start gap-1 rounded-md border border-rule-soft px-1 py-0.75">
            <Checkbox
              id={`${id}-${role.id}`}
              checked={checked}
              onCheckedChange={(next) => onChange(next ? [...value, role.id] : value.filter((v) => v !== role.id))}
              className="mt-0.25"
            />
            <label htmlFor={`${id}-${role.id}`} className="min-w-0 flex-1 text-14">
              <span className="font-medium text-ink">{role.name}</span>
              {role.description && <span className="block text-12 text-ink-muted">{role.description}</span>}
            </label>
          </li>
        )
      })}
    </ul>
  )
}

function DeactivateDialog({ user, onClose }: { user: UserAccount; onClose: () => void }) {
  const t = useTranslations("admin.users.deactivate")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const { deactivate } = useUserMutations()
  const [reason, setReason] = useState("")
  const [touched, setTouched] = useState(false)
  const missing = !reason.trim()

  const submit = async () => {
    setTouched(true)
    if (missing) return
    try {
      await deactivate.mutateAsync({ id: user.id, reason: reason.trim() })
      toast.success(t("done", { email: user.email }))
      onClose()
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="sm:max-w-[520px]">
        <DialogHeader>
          <DialogTitle>{t("title", { name: user.employee?.fullName ?? user.email })}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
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
        {deactivate.isError && (
          <FormAlert>
            <p>{errorText(deactivate.error)}</p>
          </FormAlert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button variant="destructive" onClick={submit} disabled={deactivate.isPending}>
            <UserXIcon aria-hidden="true" />
            {t("confirm")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/**
 * A new account: an email, the employee it signs in for (or none, for an IT admin) and its roles. Nobody types
 * a password: the account is emailed a link to choose one (valid three days).
 */
export function CreateUserDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (user: UserAccount) => void }) {
  const t = useTranslations("admin.users.create")
  const errorText = useErrorText()
  const messageText = useMessageText()
  const roles = useRoles()
  const { create } = useUserMutations()
  const [email, setEmail] = useState("")
  const [employee, setEmployee] = useState<UnlinkedEmployee | null>(null)
  const [noEmployee, setNoEmployee] = useState(false)
  const [search, setSearch] = useState("")
  const [roleIds, setRoleIds] = useState<string[]>([])
  const [errors, setErrors] = useState<Record<string, string>>({})
  const emailId = useId()
  const searchId = useId()
  const unlinked = useUnlinkedEmployees(search.trim(), !employee && !noEmployee)

  const submit = async () => {
    const parsed = createUserSchema.safeParse({ email, employeeId: employee?.id ?? null, roleIds })
    const next: Record<string, string> = {}
    if (!parsed.success) {
      for (const issue of parsed.error.issues) next[String(issue.path[0])] ??= messageText(issue.message) ?? issue.message
    }
    if (!employee && !noEmployee) next.employeeId = t("chooseEmployee")
    setErrors(next)
    if (!parsed.success || Object.keys(next).length > 0) return
    try {
      const user = await create.mutateAsync({ ...parsed.data })
      toast.success(t("done", { email: user.email }))
      onCreated(user)
    } catch {
      // Shown below.
    }
  }

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="sm:max-w-[560px]">
        <DialogHeader>
          <DialogTitle>{t("title")}</DialogTitle>
          <DialogDescription>{t("description")}</DialogDescription>
        </DialogHeader>
        <div className="grid gap-2">
          <div className="grid gap-0.5">
            <span id={searchId} className="text-14 font-medium">
              {t("employee")}
              <span aria-hidden="true" className="text-danger">
                {" "}
                *
              </span>
            </span>
            {employee ? (
              <div className="flex items-center justify-between gap-1 rounded-md border border-rule bg-surface-muted px-1.25 py-0.75 text-14">
                <span>
                  <span className="font-medium">{employee.fullName}</span> · <span className="font-mono">{employee.employeeCode}</span>
                  {employee.departmentName ? ` · ${employee.departmentName}` : ""}
                </span>
                <Button variant="ghost" size="sm" onClick={() => setEmployee(null)}>
                  {t("change")}
                </Button>
              </div>
            ) : noEmployee ? (
              <div className="flex items-center justify-between gap-1 rounded-md border border-rule bg-surface-muted px-1.25 py-0.75 text-14">
                <span>{t("noEmployeeChosen")}</span>
                <Button variant="ghost" size="sm" onClick={() => setNoEmployee(false)}>
                  {t("change")}
                </Button>
              </div>
            ) : (
              <>
                <Input
                  aria-labelledby={searchId}
                  value={search}
                  onChange={(event) => setSearch(event.target.value)}
                  placeholder={t("searchPlaceholder")}
                  aria-invalid={!!errors.employeeId}
                  autoFocus
                />
                <ul className="max-h-[168px] overflow-y-auto rounded-md border border-rule-soft" aria-label={t("results")}>
                  {(unlinked.data ?? []).map((candidate) => (
                    <li key={candidate.id}>
                      <button
                        type="button"
                        onClick={() => setEmployee(candidate)}
                        className="flex w-full items-center justify-between gap-1 px-1.25 py-0.75 text-left text-14 hover:bg-brand-soft focus-visible:bg-brand-soft focus-visible:outline-none"
                      >
                        <span>{candidate.fullName}</span>
                        <span className="text-12 text-ink-muted">
                          <span className="font-mono">{candidate.employeeCode}</span>
                          {candidate.departmentName ? ` · ${candidate.departmentName}` : ""}
                        </span>
                      </button>
                    </li>
                  ))}
                  {unlinked.data?.length === 0 && <li className="px-1.25 py-1 text-13 text-ink-muted">{t("noMatches")}</li>}
                </ul>
                <button type="button" onClick={() => setNoEmployee(true)} className="justify-self-start text-13 font-medium text-brand underline underline-offset-2">
                  {t("withoutEmployee")}
                </button>
              </>
            )}
            {errors.employeeId && (
              <p role="alert" className="text-13 text-danger">
                {errors.employeeId}
              </p>
            )}
          </div>

          <div className="grid gap-0.5">
            <label htmlFor={emailId} className="text-14 font-medium">
              {t("email")}
              <span aria-hidden="true" className="text-danger">
                {" "}
                *
              </span>
            </label>
            <Input
              id={emailId}
              type="email"
              autoComplete="off"
              value={email}
              onChange={(event) => setEmail(event.target.value)}
              aria-invalid={!!errors.email}
              aria-describedby={`${emailId}-hint`}
            />
            <p id={`${emailId}-hint`} className={cn("text-13", errors.email ? "text-danger" : "text-ink-muted")} role={errors.email ? "alert" : undefined}>
              {errors.email ?? t("emailHint")}
            </p>
          </div>

          <fieldset className="grid gap-0.5">
            <legend className="mb-0.5 text-14 font-medium">
              {t("roles")}
              <span aria-hidden="true" className="text-danger">
                {" "}
                *
              </span>
            </legend>
            {roles.data ? <RolePicker roles={roles.data} value={roleIds} onChange={setRoleIds} /> : <Skeleton className="h-12 rounded-md" />}
            {errors.roleIds && (
              <p role="alert" className="text-13 text-danger">
                {errors.roleIds}
              </p>
            )}
          </fieldset>

          {create.isError && (
            <FormAlert>
              <p>{errorText(create.error)}</p>
            </FormAlert>
          )}
        </div>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {t("cancel")}
          </Button>
          <Button onClick={submit} disabled={create.isPending}>
            <KeyRoundIcon aria-hidden="true" />
            {t("confirm")}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
