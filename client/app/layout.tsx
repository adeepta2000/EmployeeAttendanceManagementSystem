import type { Metadata, Viewport } from "next"
import { Inter, JetBrains_Mono, Outfit } from "next/font/google"
import { connection } from "next/server"
import { NextIntlClientProvider } from "next-intl"
import { getLocale, getTranslations } from "next-intl/server"

import { Providers } from "@/components/providers"

import "./globals.css"

// Inter for the interface, Outfit for titles, JetBrains Mono for times, durations and employee codes. All
// are self-hosted by next/font, so the CSP needs no third-party font origin.
const inter = Inter({ subsets: ["latin"], variable: "--font-inter", display: "swap" })
const outfit = Outfit({ subsets: ["latin"], variable: "--font-outfit", display: "swap" })
const jetBrainsMono = JetBrains_Mono({ subsets: ["latin"], variable: "--font-jetbrains-mono", display: "swap" })

export async function generateMetadata(): Promise<Metadata> {
  const t = await getTranslations("app")
  return {
    title: { default: t("name"), template: `%s · ${t("name")}` },
    description: t("description"),
    // An internal tool: keep it out of search engines.
    robots: { index: false, follow: false },
  }
}

export const viewport: Viewport = { themeColor: "#0b3b44" }

export default async function RootLayout({ children }: LayoutProps<"/">) {
  // Every page renders per request: the CSP nonce from proxy.ts only reaches dynamically rendered HTML.
  await connection()
  const locale = await getLocale()

  return (
    <html lang={locale} className={`${inter.variable} ${outfit.variable} ${jetBrainsMono.variable}`}>
      {/* Browser extensions (Grammarly's data-gr-* attributes, for one) write to <body> before React
          hydrates. This ignores mismatches in body's own attributes only, not in anything inside it. */}
      <body suppressHydrationWarning>
        <NextIntlClientProvider>
          <Providers>{children}</Providers>
        </NextIntlClientProvider>
      </body>
    </html>
  )
}
