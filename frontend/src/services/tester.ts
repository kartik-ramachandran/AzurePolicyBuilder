import axios from 'axios'
import { JobError, jobPost, startJob, type Job } from '@/services/jobs'

// Server half of the API Tester (TesterController): sends requests, keeps results, runs load tests.
const api = axios.create({ baseURL: '/api/tester' })

export interface Pair { key: string; value: string }

export interface TesterRequest {
  name?: string
  mode: 'direct' | 'gateway'
  method: string
  url: string
  headers: Pair[]
  bodyType: 'none' | 'json' | 'xml' | 'text' | 'form'
  body: string
  formData: Pair[]
  authType: 'none' | 'bearer' | 'apikey' | 'basic'
  auth: { token?: string; key?: string; value?: string; username?: string; password?: string }
  /** Name of a local gateway subscription; the server adds its key */
  subscription: string
  origin: string
  timeoutSeconds: number
  followRedirects: boolean
  /** status: "200", "2xx", "200-204" or a list. Empty means any 2xx. */
  checks: { status: string; bodyContains: string; maxMs: number | null }
}

export interface SavedRequest extends TesterRequest { id: string; name: string }

export interface Collection { id: string; name: string; requests: SavedRequest[] }

export interface TestResult {
  id: string
  at: string
  runId: string | null
  runName: string | null
  name: string
  mode: 'direct' | 'gateway'
  method: string
  url: string
  /** 0 when no response came back */
  status: number
  statusText: string
  timeMs: number
  size: number
  passed: boolean
  reason: string
  traceId: string | null
  detail: { headers: Record<string, string>; body: string | null; binary: boolean; truncated: boolean } | null
}

export interface EndpointStats { method: string; url: string; mode: string; count: number; failed: number; averageMs: number; maxMs: number; lastStatus: number }

export interface TestSummary {
  total: number
  passed: number
  averageMs: number
  p95Ms: number
  slowest: EndpointStats[]
  failing: EndpointStats[]
  runs: Array<{ id: string; name: string; at: string; total: number; passed: number; timeMs: number }>
}

export interface LoadSecond { second: number; passed: number; failed: number; averageMs: number }

export interface LoadReport {
  id: string
  at: string
  name: string
  mode: string
  method: string
  url: string
  users: number
  seconds: number
  rampSeconds: number
  running: boolean
  stopped: boolean
  elapsedSeconds: number
  total: number
  passed: number
  failed: number
  unfinished: number
  perSecond: number
  minMs: number
  averageMs: number
  medianMs: number
  p95Ms: number
  p99Ms: number
  maxMs: number
  statuses: Record<string, number>
  timedOut: number
  noResponse: number
  errors: Record<string, number>
  timeline: LoadSecond[]
}

export const newRequest = (): TesterRequest => ({
  mode: 'direct',
  method: 'GET',
  url: '',
  headers: [{ key: 'Content-Type', value: 'application/json' }],
  bodyType: 'none',
  body: '',
  formData: [],
  authType: 'none',
  auth: {},
  subscription: '',
  origin: '',
  timeoutSeconds: 30,
  followRedirects: true,
  checks: { status: '', bodyContains: '', maxMs: null }
})

/** A separate copy with every field filled in; requests saved by older versions have fewer. */
export function completeRequest(saved: Partial<TesterRequest> & { url: string }): TesterRequest {
  const base = newRequest()
  const copy = JSON.parse(JSON.stringify(saved)) as Partial<TesterRequest>
  return {
    ...base,
    ...copy,
    mode: copy.mode ?? (/^https?:/i.test(saved.url) ? 'direct' : 'gateway'),
    headers: copy.headers ?? [],
    url: saved.url,
    checks: { ...base.checks, ...copy.checks }
  }
}

/** Number boxes hold '' when emptied; the server wants a number or nothing. */
function forServer(r: TesterRequest): TesterRequest {
  return { ...r, timeoutSeconds: Number(r.timeoutSeconds) || 30, checks: { ...r.checks, maxMs: Number(r.checks.maxMs) || null } }
}

export const testerApi = {
  send: (request: TesterRequest): Promise<TestResult> => jobPost<TestResult>(api, '/send', { request: forServer(request) }),
  /** Sends the requests one after another; runResults(job.id) has the answers so far. */
  run: (name: string, requests: TesterRequest[]): Promise<Job> => startJob(api, '/run', { name, requests: requests.map(forServer) }),
  async runResults(id: string): Promise<TestResult[]> { return (await api.get<TestResult[]>(`/runs/${id}`)).data },
  async results(): Promise<{ summary: TestSummary; results: TestResult[] }> { return (await api.get('/results')).data },
  async result(id: string): Promise<TestResult> { return (await api.get<TestResult>(`/results/${id}`)).data },
  async clearResults() { await api.delete('/results') },
  async startLoad(request: TesterRequest, users: number, seconds: number, rampSeconds: number): Promise<LoadReport> {
    return (await api.post<LoadReport>('/load', { request: forServer(request), users, seconds, rampSeconds })).data
  },
  async loads(): Promise<{ current: LoadReport | null; finished: LoadReport[] }> { return (await api.get('/load')).data },
  async load(id: string): Promise<LoadReport> { return (await api.get<LoadReport>(`/load/${id}`)).data },
  async stopLoad(id: string) { await api.post(`/load/${id}/stop`) },
  async clearLoads() { await api.delete('/load') }
}

export function testerError(e: any): string {
  if (e instanceof JobError) return e.message
  return e?.response?.data?.error ?? e?.response?.data?.title ?? (e?.response ? `The studio server answered ${e.response.status}.` : 'The studio server didn’t answer. Is it running?')
}

export function formatMs(ms: number): string {
  if (ms >= 10_000) return `${(ms / 1000).toFixed(1)} s`
  return `${ms >= 100 ? Math.round(ms).toLocaleString() : Math.round(ms * 10) / 10} ms`
}

export function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

export function formatBody(result: TestResult): string {
  const d = result.detail
  if (!d) return 'The response details can’t be read any more.'
  if (d.binary) return `Not text (${d.headers['Content-Type'] ?? 'unknown type'}, ${formatSize(result.size)})`
  if (!d.body) return 'The response has no body.'
  const cut = d.truncated ? '\n\n… cut off here, the response is longer.' : ''
  try { return JSON.stringify(JSON.parse(d.body), null, 2) + cut } catch { return d.body + cut }
}

export function methodClass(method: string): string {
  return ({ GET: 'text-emerald-600', POST: 'text-info-600', PUT: 'text-amber-600', DELETE: 'text-red-600', PATCH: 'text-purple-600' } as Record<string, string>)[method] || 'text-gray-600'
}

export function statusClass(status: number): string {
  if (status >= 200 && status < 300) return 'bg-green-100 text-green-700'
  if (status >= 300 && status < 400) return 'bg-blue-100 text-blue-700'
  if (status >= 400 && status < 500) return 'bg-orange-100 text-orange-700'
  return 'bg-red-100 text-red-700'
}

export const when = (iso: string) => new Date(iso).toLocaleString(undefined, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', second: '2-digit' })
