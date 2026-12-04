"use client"

import { getCoreRowModel, useReactTable, type ColumnDef } from "@tanstack/react-table"
import { UserPlusIcon } from "lucide-react"
import { useTranslations } from "next-intl"
import { useMemo, useState } from "react"

import { DataTable } from "@/components/data-table/data-table"
import { FilterSelect, SearchBox } from "@/components/data-table/filters"
import { Pagination } from "@/components/data-table/pagination"
import { FormAlert } from "@/components/forms/form-alert"
import { PagePanel, panelToolbarClass } from "@/components/page-header"
import { Button } from "@/components/ui/button"
import { useRoles, useUsers } from "@/lib/api/admin-queries"
import type { UserAccount } from "@/lib/api/admin-types"
import { useErrorText } from "@/lib/api/errors"
import { formatInstant } from "@/lib/attendance-format"
import type { UsersParams } from "@/lib/schemas/admin"

import { AccountStatusBadge } from "./account-status"
import { CreateUserDialog, UserSheet } from "./user-dialogs"

const PAGE_SIZES = [25, 50, 100] as const
const PAGE_SIZE = 50
const EMPTY: UserAccount[] = []

/** The Users tab of screen 33: every login account, searchable by email, code or name. */
export function UserList({ params, setParams }: { params: UsersParams; setParams: (patch: Partial<UsersParams>, options?: { replace?: boolean }) => void }) {
  const t = useTranslations("admin.users")
  const errorText = useErrorText()
  const [pageSize, setPageSize] = useState(PAGE_SIZE)
  const [creating, setCreating] = useState(false)
  const roles = useRoles()
  const users = useUsers({
    search: params.q || undefined,
    roleId: params.role,
    isActive: params.status === "all" ? undefined : params.status === "active",
    page: params.page,
    pageSize,
  })

  const columns = useMemo<ColumnDef<UserAccount>[]>(
    () => [
      {
        id: "account",
        header: t("columns.account"),
        meta: { className: "w-[34%]", skeletonWidth: "70%" },
        cell: ({ row }) => (
          <button
            type="button"
            onClick={() => setParams({ selected: row.original.id })}
            className="text-left focus-visible:outline-2 focus-visible:outline-focus"
          >
            <span className="block font-medium text-ink hover:underline">{row.original.employee?.fullName ?? row.original.email}</span>
            <span className="block text-12 text-ink-muted">
              {row.original.employee ? (
                <>
                  <span className="font-mono">{row.original.employee.employeeCode}</span> · {row.original.email}
                </>
              ) : (
                t("noEmployee")
              )}
            </span>
          </button>
        ),
      },
      {
        id: "roles",
        header: t("columns.roles"),
        meta: { skeletonWidth: "50%" },
        cell: ({ row }) => (
          <span className="flex flex-wrap gap-0.5">
            {row.original.roles.map((role) => (
              <span key={role.id} className="rounded-pill border border-rule bg-surface-muted px-0.5 text-12 text-ink">
                {role.name}
              </span>
            ))}
          </span>
        ),
      },
      {
        id: "status",
        header: t("columns.status"),
        meta: { className: "w-[160px]", skeletonWidth: "60%" },
        cell: ({ row }) => <AccountStatusBadge user={row.original} />,
      },
      {
        id: "lastLogin",
        header: t("columns.lastLogin"),
        meta: { className: "w-[180px]", skeletonWidth: "70%" },
        cell: ({ row }) => (
          <span className="text-13 text-ink-muted tabular-nums">{row.original.lastLoginUtc ? formatInstant(row.original.lastLoginUtc) : t("never")}</span>
        ),
      },
    ],
    [t, setParams],
  )

  // eslint-disable-next-line react-hooks/incompatible-library -- TanStack Table memoizes its own row models
  const table = useReactTable({
    data: users.data?.items ?? EMPTY,
    columns,
    getCoreRowModel: getCoreRowModel(),
    getRowId: (row) => row.id,
    manualPagination: true,
    pageCount: users.data?.totalPages ?? -1,
    state: { pagination: { pageIndex: params.page - 1, pageSize } },
  })

  const filtered = !!(params.q || params.role || params.status !== "all")

  return (
    <PagePanel>
      <div className={panelToolbarClass}>
        <SearchBox value={params.q} onChange={(q) => setParams({ q, page: 1 }, { replace: true })} label={t("search")} placeholder={t("searchPlaceholder")} />
        <FilterSelect
          label={t("statusFilter")}
          allLabel={t("status.all")}
          value={params.status === "all" ? undefined : params.status}
          onChange={(value) => setParams({ status: (value as UsersParams["status"]) ?? "all", page: 1 })}
          options={[
            { value: "active", label: t("status.active") },
            { value: "inactive", label: t("status.inactive") },
          ]}
        />
        <FilterSelect
          label={t("roleFilter")}
          allLabel={t("allRoles")}
          value={params.role}
          onChange={(role) => setParams({ role, page: 1 })}
          options={(roles.data ?? []).map((role) => ({ value: role.id, label: role.name }))}
        />
        <Button className="ml-auto" onClick={() => setCreating(true)}>
          <UserPlusIcon aria-hidden="true" />
          {t("add")}
        </Button>
      </div>
      {users.isError && !users.data ? (
        <div className="p-2">
          <FormAlert>
            <p>{errorText(users.error)}</p>
          </FormAlert>
        </div>
      ) : (
        <DataTable
          table={table}
          caption={t("caption")}
          isLoading={users.isPending}
          isRefreshing={users.isPlaceholderData}
          skeletonRows={10}
          className="min-h-0 flex-1"
          empty={<p className="py-4 text-center text-14 text-ink-muted">{filtered ? t("emptyFiltered") : t("empty")}</p>}
        />
      )}
      {users.data && users.data.totalCount > 0 && (
        <Pagination
          page={users.data.page}
          pageSize={users.data.pageSize}
          totalCount={users.data.totalCount}
          totalPages={users.data.totalPages}
          pageSizes={PAGE_SIZES}
          onPageChange={(page) => setParams({ page })}
          onPageSizeChange={(size) => {
            setPageSize(size)
            setParams({ page: 1 })
          }}
        />
      )}

      <UserSheet userId={params.selected} onClose={() => setParams({ selected: undefined }, { replace: true })} />
      {creating && (
        <CreateUserDialog
          onClose={() => setCreating(false)}
          onCreated={(user) => {
            setCreating(false)
            setParams({ selected: user.id })
          }}
        />
      )}
    </PagePanel>
  )
}
