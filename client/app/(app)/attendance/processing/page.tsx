import type { Metadata } from "next"
import { getTranslations } from "next-intl/server"

import { DesktopOnly } from "@/components/desktop-only"
import { AttendanceProcessing } from "@/components/attendance/attendance-processing"

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("attendance.processing")
  return { title: t("title") }
}

/** Screen 21, Attendance Processing: an HR desk task (§4.6). */
export default function Page() {
  return (
    <DesktopOnly>
      <AttendanceProcessing />
    </DesktopOnly>
  )
}
