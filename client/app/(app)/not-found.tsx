import Link from "next/link"
import { getTranslations } from "next-intl/server"

import { PageBody, PageHeader } from "@/components/page-header"
import { Button } from "@/components/ui/button"

export default async function NotFound() {
  const t = await getTranslations("notFound")
  return (
    <div className="flex flex-col">
      <PageHeader title={t("title")} description={t("body")} />
      <PageBody>
        <div className="max-w-form rounded-card bg-surface p-3 shadow-card">
          <Button asChild>
            <Link href="/">{t("home")}</Link>
          </Button>
        </div>
      </PageBody>
    </div>
  )
}
