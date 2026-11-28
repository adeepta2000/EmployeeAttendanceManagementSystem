"use client"

import { format, parseISO } from "date-fns"
import { useTranslations } from "next-intl"

import { FormAlert } from "@/components/forms/form-alert"
import { PageBody, PageHeader } from "@/components/page-header"
import { Button } from "@/components/ui/button"
import { usePunchStatus } from "@/lib/api/attendance-queries"
import { ApiError } from "@/lib/api/client"
import { useErrorText } from "@/lib/api/errors"

import { MonthSummary } from "./month-summary"
import { PunchControl, PunchControlSkeleton } from "./punch-control"

/**
 * Screen 6, the punch screen (§4.4): used on a phone, standing up, in a hurry, so it has one job. Mobile-first
 * down to 360px (§4.6): one centred column, the button in thumb reach.
 */
export function PunchScreen() {
  const t = useTranslations("attendance.punch")
  const status = usePunchStatus()

  return (
    <div className="flex min-h-full flex-col">
      <PageHeader
        title={t("title")}
        description={status.data ? format(parseISO(status.data.today), "EEEE, d MMMM") : " "}
      />
      <PageBody>
        <div className="mx-auto w-full max-w-[480px] rounded-card bg-surface px-2 py-3 shadow-card sm:px-3">
          <PunchStatusContent status={status} />
        </div>
      </PageBody>
    </div>
  )
}

/** The control and the month below it, with the loading, error and no-employee states around them. */
export function PunchStatusContent({ status }: { status: ReturnType<typeof usePunchStatus> }) {
  const t = useTranslations("attendance.punch")
  const errorText = useErrorText()

  if (status.isPending) return <PunchControlSkeleton />
  if (status.isError) {
    if (status.error instanceof ApiError && status.error.status === 403) {
      return <p className="text-center text-14 text-ink-muted">{t("noEmployee")}</p>
    }
    return (
      <FormAlert>
        <p>{errorText(status.error)}</p>
        <Button variant="outline" size="sm" className="mt-1" onClick={() => void status.refetch()}>
          {t("retry")}
        </Button>
      </FormAlert>
    )
  }

  return (
    <>
      <PunchControl status={status.data} />
      <MonthSummary employeeId={status.data.employee.publicId} today={status.data.today} className="mt-4" />
    </>
  )
}
