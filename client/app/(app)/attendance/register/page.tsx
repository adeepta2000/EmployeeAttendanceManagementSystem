import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"
import { Suspense } from "react"

import { AttendanceRegister } from "@/components/attendance/attendance-register"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("attendance.register")
  return { title: t("title") }
}

/** Screen 19, the Attendance Register: desktop-first, with a card per employee-day on a phone (§4.6). */
export default function Page() {
  // Filters live in the URL (useSearchParams), which needs a Suspense boundary.
  return (
    <Suspense>
      <AttendanceRegister />
    </Suspense>
  )
}
