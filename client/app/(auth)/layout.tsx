import { getTranslations } from "next-intl/server"
import type { ReactNode } from "react"

import { BrandMark } from "@/components/brand-mark"

/**
 * Screens 1 to 4 on the teal band: the form in a white card and, from 1024px, the product's promise beside
 * it. One column on a phone, usable from 360px up. The card stays a light surface (no data-surface), so
 * its fields and buttons keep the normal colours.
 */
export default async function AuthLayout({ children }: { children: ReactNode }) {
  const t = await getTranslations("app")
  return (
    <div className="flex min-h-dvh flex-col bg-band px-2 py-3 sm:px-6 sm:py-4">
      <header data-surface="dark">
        <BrandMark name={t("name")} />
      </header>

      <div className="flex flex-1 items-center justify-center gap-10 py-4 lg:justify-between">
        <div data-surface="dark" className="hidden max-w-[600px] flex-col gap-3 lg:flex">
          <p className="font-heading text-[60px] leading-[64px] font-semibold tracking-[-0.03em] text-on-band">
            {t("welcome.line1")}
            <br />
            {t("welcome.line2")}
            <br />
            <span className="text-lime">{t("welcome.line3")}</span>
          </p>
          <p className="max-w-[480px] text-16 text-on-band-soft">{t("welcome.body")}</p>
          <ul className="flex flex-wrap gap-1">
            {(["punch", "rosters", "leave", "overtime"] as const).map((key) => (
              <li
                key={key}
                className="flex h-4.5 items-center rounded-full border border-band-line px-1.75 text-13 font-medium text-on-band-soft"
              >
                {t(`welcome.features.${key}`)}
              </li>
            ))}
          </ul>
        </div>

        <main className="w-full max-w-[440px] rounded-[22px] bg-surface p-3 shadow-card sm:p-4">{children}</main>
      </div>

      <footer data-surface="dark" className="text-12 text-on-band-muted">
        {t("company")}
      </footer>
    </div>
  )
}
