import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { MyAttendance } from "@/components/attendance/my-attendance"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("attendance.mine")
  return { title: t("title") }
}

/** Screen 7, My Attendance: mobile-first (§4.6). */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <MyAttendance />
    </Suspense>
  )
}
