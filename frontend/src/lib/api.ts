/** Thin wrappers around fetch for the Everest API (proxied to the backend in dev). */

export class ApiError extends Error {
  readonly status: number
  readonly code: string | undefined
  /** Field errors from a 400 ValidationProblem, keyed by field name. */
  readonly errors: Record<string, string[]>
  /** The whole ProblemDetails body, for errors that carry more (e.g. which student a passport belongs to). */
  readonly details: Record<string, unknown>

  constructor(
    status: number,
    code: string | undefined,
    message: string,
    errors: Record<string, string[]> = {},
    details: Record<string, unknown> = {},
  ) {
    super(message)
    this.status = status
    this.code = code
    this.errors = errors
    this.details = details
  }
}

async function request<T>(method: string, path: string, body?: unknown, init?: RequestInit): Promise<T> {
  const res = await send(method, path, body, init)
  if (res.status === 204) return undefined as T
  const type = res.headers.get('Content-Type') ?? ''
  return (type.includes('json') ? await res.json() : await res.text()) as T
}

/** Sends the request; throws ApiError (with the ProblemDetails code) when it fails. */
async function send(method: string, path: string, body?: unknown, init?: RequestInit): Promise<Response> {
  const isForm = body instanceof FormData
  const res = await fetch(`/api${path}`, {
    method,
    credentials: 'include',
    headers: body === undefined || isForm ? undefined : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
    ...init,
  })

  if (!res.ok) {
    let code: string | undefined
    let title = res.statusText
    let errors: Record<string, string[]> = {}
    let details: Record<string, unknown> = {}
    try {
      const problem = (await res.json()) as { code?: string; title?: string; errors?: Record<string, string[]> }
      code = problem.code
      title = problem.title ?? title
      errors = problem.errors ?? {}
      details = problem as Record<string, unknown>
    } catch {
      // Not a ProblemDetails body.
    }
    throw new ApiError(res.status, code, title, errors, details)
  }

  return res
}

export const api = {
  get: <T>(path: string, init?: RequestInit) => request<T>('GET', path, undefined, init),
  post: <T>(path: string, body?: unknown, init?: RequestInit) => request<T>('POST', path, body ?? {}, init),
  put: <T>(path: string, body: unknown, init?: RequestInit) => request<T>('PUT', path, body, init),
  delete: <T>(path: string, init?: RequestInit) => request<T>('DELETE', path, undefined, init),
  upload: <T>(path: string, form: FormData, init?: RequestInit) => request<T>('POST', path, form, init),
  /** A file (e.g. a PDF) as a Blob. */
  blob: async (path: string, init?: RequestInit) => (await send('GET', path, undefined, init)).blob(),
}
