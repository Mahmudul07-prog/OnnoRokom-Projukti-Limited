import { API_BASE_URL } from './config'
import type {
  Branch, BranchDueReport, CollectionReport, Course, Payment, Program, Reversal, StudentDetail, StudentSummary,
} from './types'

/** A failure from the API (or from reaching it) with a message that is safe to show to a cashier. */
export class ApiError extends Error {
  status: number
  code: string
  extras: Record<string, unknown>

  constructor(status: number, code: string, message: string, extras: Record<string, unknown> = {}) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.code = code
    this.extras = extras
  }
}

const taka = (n: unknown) => `৳${Number(n).toLocaleString('en-IN')}`

/** Turns a server problem response into plain English. Unknown codes fall back to the server's own message. */
function friendlyMessage(status: number, code: string, detail: string | undefined, extras: Record<string, unknown>): string {
  switch (code) {
    case 'AMOUNT_EXCEEDS_DUE': {
      const due = Number(extras.due ?? 0)
      return due > 0
        ? `The amount is too high. This student's current due is ${taka(due)}; you cannot collect more than that.`
        : 'This student has no due left, so no more money can be collected.'
    }
    case 'ALREADY_REVERSED':
      return 'This payment has already been reversed. A payment can only be reversed once.'
    case 'RECEIVED_AT_IN_FUTURE':
      return 'The time of payment cannot be in the future. Use the current time or an earlier one.'
    case 'TEMPORARILY_BUSY':
      return 'Another operation is running on the same student. Nothing was saved; please try again in a moment.'
    case 'DATABASE_UNAVAILABLE':
      return 'The database is not reachable right now. Nothing was saved; please try again in a moment.'
    case 'STUDENT_NOT_FOUND':
      return 'Student not found.'
    case 'PAYMENT_NOT_FOUND':
      return 'Payment not found.'
    case 'BRANCH_NOT_FOUND':
      return 'Branch not found. Refresh the page and try again.'
    case 'COURSE_NOT_FOUND':
      return 'Course not found.'
    case 'BRANCH_EXISTS':
      return 'A branch with this name already exists.'
    case 'PROGRAM_EXISTS':
      return 'A program with this name already exists.'
    case 'BRANCH_LIMIT_REACHED':
      return 'No more branches can be added (maximum 900).'
    case 'MALFORMED_REQUEST':
      return 'Some of the information sent is invalid. Please check the fields again.'
    case 'INTERNAL_ERROR':
      return 'A server error occurred. Nothing was saved; please try again.'
    default:
      if (detail) return detail
      if (status >= 500) return 'A server error occurred. Please try again in a moment.'
      return 'The action could not be completed.'
  }
}

export const NETWORK_ERROR_MESSAGE =
  'Cannot reach the server. Check that the server is running and your internet connection, then try again. Nothing was saved.'

interface RequestOptions {
  method?: 'GET' | 'POST' | 'PATCH'
  body?: unknown
  idempotencyKey?: string
  signal?: AbortSignal
}

async function request<T>(path: string, opts: RequestOptions = {}): Promise<{ data: T; headers: Headers }> {
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (opts.body !== undefined) headers['Content-Type'] = 'application/json'
  if (opts.idempotencyKey) headers['Idempotency-Key'] = opts.idempotencyKey

  let response: Response
  try {
    response = await fetch(`${API_BASE_URL}${path}`, {
      method: opts.method ?? 'GET',
      headers,
      body: opts.body !== undefined ? JSON.stringify(opts.body) : undefined,
      signal: opts.signal,
    })
  } catch (err) {
    if (err instanceof DOMException && err.name === 'AbortError') throw err
    throw new ApiError(0, 'NETWORK', NETWORK_ERROR_MESSAGE)
  }

  const text = await response.text()
  let payload: unknown = undefined
  if (text) {
    try {
      payload = JSON.parse(text)
    } catch {
      payload = undefined
    }
  }

  if (!response.ok) {
    const problem = (payload ?? {}) as Record<string, unknown>
    const code = typeof problem.code === 'string' ? problem.code : `HTTP_${response.status}`
    const detail = typeof problem.detail === 'string' ? problem.detail : undefined
    throw new ApiError(response.status, code, friendlyMessage(response.status, code, detail, problem), problem)
  }
  return { data: payload as T, headers: response.headers }
}

const body = <T>(path: string, method: 'POST' | 'PATCH', payload: unknown, idempotencyKey?: string) =>
  request<T>(path, { method, body: payload, idempotencyKey }).then((r) => r.data)

export interface StudentQuery {
  q?: string
  hasDue?: boolean
  limit?: number
  offset?: number
}

export const api = {
  health: () => request<{ status: string }>('/health').then((r) => r.data),

  branches: (signal?: AbortSignal) => request<Branch[]>('/branches', { signal }).then((r) => r.data),
  createBranch: (name: string, address?: string) => body<Branch>('/branches', 'POST', { name, address: address || null }),

  programs: (signal?: AbortSignal) => request<Program[]>('/programs', { signal }).then((r) => r.data),
  createProgram: (name: string, courses: { name: string; fee: number }[]) =>
    body<Program>('/programs', 'POST', { name, courses }),
  updateCourseFee: (courseId: string, fee: number) =>
    body<Course & { programId: string }>(`/courses/${courseId}`, 'PATCH', { fee }),

  enrol: (
    payload: { name: string; mobile: string; branchId: string; programId: string; courseIds: string[]; discountPercent: number },
    idempotencyKey: string,
  ) => body<StudentDetail>('/students', 'POST', payload, idempotencyKey),

  students: async (query: StudentQuery, signal?: AbortSignal) => {
    const params = new URLSearchParams()
    if (query.q) params.set('q', query.q)
    if (query.hasDue !== undefined) params.set('hasDue', String(query.hasDue))
    if (query.limit !== undefined) params.set('limit', String(query.limit))
    if (query.offset !== undefined) params.set('offset', String(query.offset))
    const qs = params.toString()
    const { data, headers } = await request<StudentSummary[]>(`/students${qs ? `?${qs}` : ''}`, { signal })
    return { items: data, total: Number(headers.get('X-Total-Count') ?? data.length) }
  },
  student: (id: string, signal?: AbortSignal) => request<StudentDetail>(`/students/${id}`, { signal }).then((r) => r.data),

  takePayment: (studentId: string, payload: { branchId: string; amount: number; receivedAt?: string }, idempotencyKey: string) =>
    body<Payment>(`/students/${studentId}/payments`, 'POST', payload, idempotencyKey),
  reversePayment: (paymentId: string, reason: string, idempotencyKey: string) =>
    body<Reversal>(`/payments/${paymentId}/reversal`, 'POST', { reason }, idempotencyKey),

  collections: (branchId: string, date: string, signal?: AbortSignal) =>
    request<CollectionReport>(`/branches/${branchId}/collections?date=${encodeURIComponent(date)}`, { signal }).then((r) => r.data),
  dueReport: (branchId: string, signal?: AbortSignal) =>
    request<BranchDueReport>(`/branches/${branchId}/due-report`, { signal }).then((r) => r.data),
}

/** Same message the user would see, whatever was thrown. */
export function errorMessage(err: unknown): string {
  if (err instanceof ApiError) return err.message
  return 'Something unexpected went wrong. Please try again.'
}
