import { isIP } from "node:net"

import { bffConfig } from "./config"

/** Who is calling, as the API needs it for rate limiting and session metadata (§2.5). */
export type ClientInfo = { ip: string; userAgent: string | null }

const MAX_USER_AGENT = 400 // RefreshTokens.UserAgent is NVARCHAR(400)

/**
 * The client's address and user agent.
 *
 * Next.js fills X-Forwarded-For from the socket only when the header is missing, so whatever a client
 * sends itself arrives untouched. The address is therefore read `trustedProxyHops` places from the
 * right, the entry the nearest trusted proxy appended, and must be a literal IP address; anything else
 * is "unknown". With 0 hops the right-most entry is used, which is only safe when the edge in front of
 * Next.js overwrites the header (Vercel does). **Next.js reached directly lets a client choose its own
 * address** (security audit SA-02): deploy it behind a proxy that sets the header and count that proxy
 * in TRUSTED_PROXY_HOPS.
 */
export function clientInfo(headers: Headers, trustedProxyHops: number = bffConfig.trustedProxyHops): ClientInfo {
  const forwarded = (headers.get("x-forwarded-for") ?? "")
    .split(",")
    .map((entry) => entry.trim())
    .filter(Boolean)

  // Too few entries means the request skipped a proxy we count on: trust none of it.
  const index = forwarded.length - 1 - trustedProxyHops
  const candidate = index >= 0 ? forwarded[index] : undefined
  const ip = candidate && isIP(candidate) !== 0 ? candidate : "unknown"

  const userAgent = headers.get("user-agent")
  return { ip, userAgent: userAgent ? userAgent.slice(0, MAX_USER_AGENT) : null }
}
