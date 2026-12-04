import type { NextRequest } from "next/server"

import { issuesByField, matchBackendRoute, toQueryString, type BackendRoute } from "@/lib/bff/backend-routes"
import { CookieNames } from "@/lib/bff/cookies"
import { isSameOriginRequest } from "@/lib/bff/csrf"
import { BffErrors, validationProblem } from "@/lib/bff/problem"
import { callWithSession } from "@/lib/bff/with-session"

// The BFF's proxy to the API for data calls (spec §2.5). The browser calls /api/backend/employees?…; this
// handler checks the route is on the allowlist, validates the input with the same Zod schema the form
// used, attaches the access token on the server and relays the API's answer.

type Context = RouteContext<"/api/backend/[...path]">

async function handle(request: NextRequest, context: Context): Promise<Response> {
  const { path } = await context.params
  const route = matchBackendRoute(request.method, path)
  if (!route) return BffErrors.notFound()

  if (request.method !== "GET" && !isSameOriginRequest(request)) return BffErrors.forbiddenOrigin()

  // Screen 4: until a forced password change is done, the account can do nothing else. The API refuses
  // such calls too (the pwd_change claim); answering here just saves the round trip.
  if (request.cookies.has(CookieNames.mustChangePassword)) return BffErrors.passwordChangeRequired()

  let query = ""
  if (route.query) {
    const parsed = route.query.safeParse(Object.fromEntries(request.nextUrl.searchParams))
    if (!parsed.success) return validationProblem(issuesByField(parsed.error))
    query = toQueryString(parsed.data)
  }

  let body: unknown
  if (route.multipart) {
    const parsed = await parseMultipart(request, route.multipart)
    if (parsed instanceof Response) return parsed
    body = parsed
  } else if (route.body) {
    let json: unknown
    try {
      json = await request.json()
    } catch {
      return BffErrors.invalidJson()
    }
    const parsed = route.body.safeParse(json)
    if (!parsed.success) return validationProblem(issuesByField(parsed.error))
    body = parsed.data
  }

  return callWithSession(request, {
    method: request.method,
    path: `/api/${path.map(encodeURIComponent).join("/")}${query}`,
    body,
  })
}

/** Room for the text fields and the multipart framing beyond the file itself. */
const MULTIPART_OVERHEAD_BYTES = 64 * 1024

/**
 * Checks a multipart upload (§2.6 file uploads) and rebuilds it from the parsed values: the text fields
 * through the route's schema, and at most one file, whitelisted by extension and MIME type and capped in
 * size. The API checks the file's magic bytes and stores it under a generated name.
 */
async function parseMultipart(
  request: NextRequest,
  spec: NonNullable<BackendRoute["multipart"]>,
): Promise<FormData | Response> {
  if (!request.headers.get("content-type")?.toLowerCase().startsWith("multipart/form-data")) return BffErrors.invalidForm()
  const length = Number(request.headers.get("content-length") ?? "0")
  if (length > spec.file.maxBytes + MULTIPART_OVERHEAD_BYTES) return BffErrors.tooLarge()

  let form: FormData
  try {
    form = await request.formData()
  } catch {
    return BffErrors.invalidForm()
  }

  const fields: Record<string, string> = {}
  let file: File | null = null
  for (const [key, value] of form.entries()) {
    if (typeof value === "string") fields[key] = value
    else if (key === spec.file.name && !file) file = value
    else return validationProblem({ [key]: ["Only one file can be attached."] })
  }

  const parsed = spec.fields.safeParse(fields)
  if (!parsed.success) return validationProblem(issuesByField(parsed.error))

  const out = new FormData()
  for (const [key, value] of Object.entries(parsed.data)) {
    if (value !== undefined && value !== null) out.set(key, String(value))
  }

  if (file && file.size > 0) {
    const dot = file.name.lastIndexOf(".")
    const extension = dot === -1 ? "" : file.name.slice(dot).toLowerCase()
    const types = spec.file.types[extension]
    if (!types || !types.includes(file.type.toLowerCase())) {
      return validationProblem({ [spec.file.name]: [spec.file.typeMessage ?? "Attach a PDF, PNG or JPEG file."] })
    }
    if (file.size > spec.file.maxBytes) {
      return validationProblem({ [spec.file.name]: [spec.file.sizeMessage ?? "Attach a file of at most 5 MB."] })
    }
    // Only the extension of the browser's file name goes on; the API stores the file under a generated name.
    out.set(spec.file.name, file, `${spec.file.storedName ?? "attachment"}${extension}`)
  }

  return out
}

export const GET = handle
export const POST = handle
export const PUT = handle
export const DELETE = handle
