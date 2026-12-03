// The browser's only way to the API: same-origin calls to this app's Route Handlers (/api/auth/*,
// /api/backend/*). The session cookies ride along automatically and are invisible to this code.

import { CookieNames, readClientCookie } from "@/lib/cookie-names"

/** A failed call, in the RFC 9457 shape the API and the BFF both answer with. */
export class ApiError extends Error {
  readonly status: number
  /** The API's or BFF's error code (`employee.code_taken`), when it sent one. */
  readonly code: string | undefined
  /** The server's explanation, already phrased for the user; absent for network failures. */
  readonly detail: string | undefined
  /** Field name (as in the request JSON) to messages. */
  readonly fieldErrors: Record<string, string[]>
  readonly correlationId: string | undefined

  constructor(init: {
    status: number
    code?: string
    detail?: string
    fieldErrors?: Record<string, string[]>
    correlationId?: string
  }) {
    super(init.detail ?? init.code ?? `HTTP ${init.status}`)
    this.name = "ApiError"
    this.status = init.status
    this.code = init.code
    this.detail = init.detail
    this.fieldErrors = init.fieldErrors ?? {}
    this.correlationId = init.correlationId
  }

  /** The request never got an answer (offline, DNS, the dev server stopped). */
  get isNetworkError() {
    return this.status === 0
  }
}

type RequestOptions = {
  method?: "GET" | "POST" | "PUT" | "DELETE"
  /** JSON-serialized, or a FormData sent as multipart/form-data. */
  body?: unknown
  signal?: AbortSignal
  /** Lets the request finish after the page is closed (a decision flushed on leaving, §4.4's undo window). */
  keepalive?: boolean
}

let redirectingToLogin = false

export async function request<T>(url: string, options: RequestOptions = {}): Promise<T> {
  const method = options.method ?? "GET"
  const headers: Record<string, string> = { Accept: "application/json" }
  // A FormData goes as multipart/form-data; the browser writes that Content-Type with its boundary.
  const multipart = options.body instanceof FormData
  if (options.body !== undefined && !multipart) headers["Content-Type"] = "application/json"
  if (method !== "GET") {
    const csrf = readClientCookie(CookieNames.csrf)
    if (csrf) headers["X-CSRF-Token"] = csrf
  }

  let response: Response
  try {
    response = await fetch(url, {
      method,
      headers,
      body: options.body === undefined ? undefined : multipart ? (options.body as FormData) : JSON.stringify(options.body),
      signal: options.signal,
      keepalive: options.keepalive,
      credentials: "same-origin",
      cache: "no-store",
    })
  } catch (error) {
    if (options.signal?.aborted) throw error
    throw new ApiError({ status: 0, code: "network" })
  }

  if (!response.ok) {
    const error = await toApiError(response)
    // The BFF answers 401 only once it has failed to renew the session and cleared the cookies.
    if (error.status === 401 && url.startsWith("/api/backend/")) sendToLogin()
    throw error
  }

  if (response.status === 204) return undefined as T
  // A 202 may or may not have a body: forgot-password has none, a queued processing run returns its ID.
  const text = await response.text()
  return (text ? JSON.parse(text) : undefined) as T
}

async function toApiError(response: Response): Promise<ApiError> {
  let body: Record<string, unknown> = {}
  try {
    body = (await response.json()) as Record<string, unknown>
  } catch {
    // An empty or non-JSON error body: the status says enough.
  }
  const errors = body.errors
  return new ApiError({
    status: response.status,
    code: typeof body.code === "string" ? body.code : undefined,
    detail: typeof body.detail === "string" ? body.detail : undefined,
    fieldErrors: errors && typeof errors === "object" ? (errors as Record<string, string[]>) : undefined,
    correlationId:
      (typeof body.correlationId === "string" ? body.correlationId : undefined) ??
      response.headers.get("x-correlation-id") ??
      undefined,
  })
}

function sendToLogin() {
  if (redirectingToLogin || typeof window === "undefined") return
  redirectingToLogin = true
  const next = `${window.location.pathname}${window.location.search}`
  // A full page load: the expired session's cached data must not outlive it.
  // eslint-disable-next-line @next/next/no-location-assign-relative-destination
  window.location.assign(`/login?reason=expired&next=${encodeURIComponent(next)}`)
}

function withQuery(path: string, query?: Record<string, string | number | boolean | undefined | null>) {
  if (!query) return path
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== null && value !== "") params.set(key, String(value))
  }
  const qs = params.toString()
  return qs ? `${path}?${qs}` : path
}

/** Calls an API route through the BFF proxy: `backend.get("employees", { page: 2 })`. */
export const backend = {
  get: <T>(path: string, query?: Record<string, string | number | boolean | undefined | null>, signal?: AbortSignal) =>
    request<T>(withQuery(`/api/backend/${path}`, query), { signal }),
  post: <T>(path: string, body?: unknown, options: { keepalive?: boolean } = {}) =>
    request<T>(`/api/backend/${path}`, { method: "POST", body, keepalive: options.keepalive }),
  /** A multipart/form-data POST, e.g. a leave application with its attachment. */
  postForm: <T>(path: string, form: FormData) => request<T>(`/api/backend/${path}`, { method: "POST", body: form }),
  put: <T>(path: string, body: unknown) => request<T>(`/api/backend/${path}`, { method: "PUT", body }),
  delete: <T = void>(path: string) => request<T>(`/api/backend/${path}`, { method: "DELETE" }),
}

/**
 * A report export (FR-9.7): the API answers 200 with the file when it is small enough to build in the
 * request, else 202 with the background export to wait for. A file is handed to the browser as a download
 * under the name the API chose; nothing is kept in memory afterwards.
 */
export async function exportReport<Q>(path: string, body: unknown): Promise<{ kind: "file"; fileName: string } | { kind: "queued"; export: Q }> {
  const csrf = readClientCookie(CookieNames.csrf)
  let response: Response
  try {
    response = await fetch(`/api/backend/${path}`, {
      method: "POST",
      headers: { Accept: "application/json", "Content-Type": "application/json", ...(csrf ? { "X-CSRF-Token": csrf } : {}) },
      body: JSON.stringify(body),
      credentials: "same-origin",
      cache: "no-store",
    })
  } catch {
    throw new ApiError({ status: 0, code: "network" })
  }

  if (!response.ok) {
    const error = await toApiError(response)
    if (error.status === 401) sendToLogin()
    throw error
  }

  if (response.status === 202) return { kind: "queued", export: (await response.json()) as Q }

  const fileName = fileNameFrom(response.headers.get("content-disposition")) ?? "report"
  saveBlob(await response.blob(), fileName)
  return { kind: "file", fileName }
}

/** The file name of a Content-Disposition header, preferring the RFC 5987 `filename*` form. */
function fileNameFrom(header: string | null): string | null {
  if (!header) return null
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(header)
  if (encoded) {
    try {
      return decodeURIComponent(encoded[1])
    } catch {
      // Fall through to the plain form.
    }
  }
  const plain = /filename="?([^";]+)"?/i.exec(header)
  return plain ? plain[1] : null
}

function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement("a")
  link.href = url
  link.download = fileName
  document.body.append(link)
  link.click()
  link.remove()
  // Give the download a moment to start before the object URL goes.
  setTimeout(() => URL.revokeObjectURL(url), 10_000)
}

/** Calls one of the auth Route Handlers: `auth("login", { email, password })`. */
export const auth = <T = void>(action: string, body?: unknown) =>
  request<T>(`/api/auth/${action}`, { method: "POST", body })
