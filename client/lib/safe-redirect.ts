/** Any origin works: the value is resolved against it and must stay on it. `.invalid` never resolves. */
const BASE = "https://nordwin.invalid"

/**
 * The `next` parameter after sign-in, accepted only as a path on this site. Anything else (another
 * origin, `//evil.example`, `/\evil.example`, an API route) falls back to the home page, so the login
 * link can't be turned into an open redirect.
 *
 * The value is resolved the way the browser will resolve it, and must stay on this origin. Control
 * characters, whitespace and backslashes are refused outright: URL parsing drops a tab or newline, so
 * `/\t/evil.example` would otherwise turn into `//evil.example` (security audit SA-05).
 */
export function safeNextPath(next: string | null | undefined): string {
  if (!next || !next.startsWith("/") || /[\u0000-\u001f\u007f\s\\]/u.test(next)) return "/"

  let url: URL
  try {
    url = new URL(next, BASE)
  } catch {
    return "/"
  }

  if (url.origin !== BASE) return "/"
  if (url.pathname === "/login" || url.pathname === "/api" || url.pathname.startsWith("/api/")) return "/"
  return url.pathname + url.search + url.hash
}
