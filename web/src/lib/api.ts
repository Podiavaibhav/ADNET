import type { LoginResponse } from '@/types'
import { daysAgoUtc, todayUtc } from '@/lib/format'

const BASE = '/api/v1'

let accessToken: string | null = null
let refreshPromise: Promise<LoginResponse | null> | null = null

export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly field?: string,
    readonly traceId?: string,
  ) {
    super(message)
    this.name = 'ApiError'
  }
}

export function setAccessToken(token: string | null) {
  accessToken = token
  if (import.meta.env.VITE_DEMO_MODE === 'true') {
    if (token) {
      localStorage.setItem('adpilot_access_token', token)
    } else {
      localStorage.removeItem('adpilot_access_token')
    }
  }
}

export function getAccessToken(): string | null {
  return accessToken ?? localStorage.getItem('adpilot_access_token')
}

interface ProblemDetails {
  title?: string
  detail?: string
  status?: number
  traceId?: string
  errors?: Record<string, string[]>
}

async function toError(response: Response): Promise<ApiError> {
  let problem: ProblemDetails = {}
  try {
    problem = (await response.json()) as ProblemDetails
  } catch {
    // A proxy error page is not JSON; keep the status text.
  }
  const field = problem.errors ? Object.keys(problem.errors)[0] : undefined
  return new ApiError(
    problem.detail ?? problem.title ?? response.statusText ?? 'Request failed',
    response.status,
    field,
    problem.traceId,
  )
}

async function send(path: string, init: RequestInit): Promise<Response> {
  const headers = new Headers(init.headers)
  if (init.body !== undefined && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json')
  }
  if (accessToken) {
    headers.set('Authorization', `Bearer ${accessToken}`)
  }
  return fetch(`${BASE}${path}`, {
    ...init,
    headers,
    credentials: 'include',
  })
}

/** One refresh at a time; every 401 waits on the same rotation. */
export async function refreshSession(): Promise<LoginResponse | null> {
  if (!refreshPromise) {
    refreshPromise = (async () => {
      const response = await send('/auth/refresh', { method: 'POST' })
      if (!response.ok) {
        accessToken = null
        return null
      }
      const body = (await response.json()) as LoginResponse
      accessToken = body.accessToken
      return body
    })().finally(() => {
      refreshPromise = null
    })
  }
  return refreshPromise
}

export async function request<T>(path: string, init: RequestInit = {}, retry = true): Promise<T> {
  let response: Response
  try {
    response = await send(path, init)
  } catch {
    throw new ApiError('The API is unreachable. Check that the stack is running.', 0)
  }

  if (response.status === 401 && retry && !path.startsWith('/auth/')) {
    const refreshed = await refreshSession()
    if (refreshed) {
      return request<T>(path, init, false)
    }
  }

  if (!response.ok) {
    throw await toError(response)
  }

  if (response.status === 204) {
    return undefined as T
  }

  return (await response.json()) as T
}

const CACHE_PREFIX = 'vantage_cache_'
const CACHE_TTL = 1000 * 60 * 30 // 30 minutes

function cacheKey(path: string): string {
  return `${CACHE_PREFIX}${path}`
}

function readCache<T>(path: string): T | null {
  try {
    const raw = localStorage.getItem(cacheKey(path))
    if (!raw) return null
    const { data, ts } = JSON.parse(raw)
    if (Date.now() - ts > CACHE_TTL) {
      localStorage.removeItem(cacheKey(path))
      return null
    }
    return data as T
  } catch {
    return null
  }
}

function writeCache<T>(path: string, data: T): void {
  try {
    localStorage.setItem(cacheKey(path), JSON.stringify({ data, ts: Date.now() }))
  } catch {
    // quota exceeded — clear old cache entries
    for (let i = localStorage.length - 1; i >= 0; i--) {
      const k = localStorage.key(i)
      if (k?.startsWith(CACHE_PREFIX)) localStorage.removeItem(k)
    }
  }
}

export function clearApiCache(): void {
  // Do not let a request that started under the previous session be joined by
  // (or write its payload into) the next one.
  inflightRequests.clear()
  for (let i = localStorage.length - 1; i >= 0; i--) {
    const k = localStorage.key(i)
    if (k?.startsWith(CACHE_PREFIX)) localStorage.removeItem(k)
  }
}

const inflightRequests = new Map<string, Promise<unknown>>()

async function cachedGet<T>(path: string): Promise<T> {
  const existing = inflightRequests.get(path) as Promise<T> | undefined
  if (existing) return existing

  const cached = readCache<T>(path)
  const promise = request<T>(path).then((fresh) => {
    writeCache(path, fresh)
    return fresh
  }).finally(() => inflightRequests.delete(path))

  inflightRequests.set(path, promise)
  if (cached === null) {
    return promise
  }

  // Cache hit: the stored payload renders immediately and the request above
  // refreshes it in the background, so a failed refresh must stay silent.
  promise.catch(() => {})
  return cached
}

export const api = {
  get: <T>(path: string) => cachedGet<T>(path),
  getCached: <T>(path: string): T | null => readCache<T>(path),
  post: <T>(path: string, body?: unknown, headers?: Record<string, string>) =>
    request<T>(path, {
      method: 'POST',
      body: body === undefined ? undefined : JSON.stringify(body),
      headers,
    }),
  put: <T>(path: string, body: unknown) =>
    request<T>(path, { method: 'PUT', body: JSON.stringify(body) }),
  patch: <T>(path: string, body: unknown) =>
    request<T>(path, { method: 'PATCH', body: JSON.stringify(body) }),
  delete: <T>(path: string) => request<T>(path, { method: 'DELETE' }),
}

export function prefetchAll(advertiserId?: string): void {
  const today = todayUtc()
  const from90 = daysAgoUtc(89)

  // The dashboard's default range is the last 90 days, so prefetch that one:
  // a 30-day payload is stored under a key DashboardView never reads.
  cachedGet(`/dashboard?from=${from90}&to=${today}&model=last-touch`).catch(() => {})

  const prefetchForAdvertiser = (id: string) => {
    cachedGet(`/attribution/results?advertiserId=${id}&from=${from90}&to=${today}`).catch(() => {})
    cachedGet(`/attribution/conversions?advertiserId=${id}&from=${from90}&to=${today}&model=last-touch`).catch(() => {})
    cachedGet(`/budget-suggestions?advertiserId=${id}&model=last-touch`).catch(() => {})
  }

  cachedGet<{ id: string }[]>('/advertisers')
    .then((list) => {
      const id = advertiserId ?? list[0]?.id
      if (id) prefetchForAdvertiser(id)
    })
    .catch(() => {})
}

export const prefetchDashboard = prefetchAll

export function query(params: Record<string, string | number | boolean | null | undefined>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value !== null && value !== undefined && value !== '') {
      search.set(key, String(value))
    }
  }
  const text = search.toString()
  return text ? `?${text}` : ''
}
