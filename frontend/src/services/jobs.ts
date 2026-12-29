import axios, { type AxiosInstance, type AxiosRequestConfig } from 'axios'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'

// Slow work runs on the studio's server (JobsController), so it doesn't matter whether the page that
// started it is still open. Pages start it with jobPost or startJob and pick it up again with usePageJobs.

export interface Job {
  id: string
  kind: string
  title: string
  page: string | null
  background: boolean
  user: string
  /** interrupted: the studio was closed while it ran */
  status: 'running' | 'done' | 'failed' | 'cancelled' | 'interrupted'
  startedAt: string
  finishedAt: string | null
  message: string | null
  progress: string | null
  canCancel: boolean
  hasResult: boolean
  seen: boolean
}

const api = axios.create({ baseURL: '/api/jobs' })

export const jobsApi = {
  list: async (show: string, search: string, skip: number, take: number) => (await api.get<{ jobs: Job[]; total: number }>('', { params: { show, search: search || undefined, skip, take } })).data,
  get: async (id: string) => (await api.get<Job>(`/${id}`)).data,
  latest: async (kinds: string[]) => (await api.get<{ job: Job | null }>('/latest', { params: { kinds: kinds.join(',') } })).data.job,
  cancel: async (id: string) => { await api.post(`/${id}/cancel`) },
  seen: async (id: string) => { await api.post(`/${id}/seen`) }
}

/** An outcome that isn't an answer from the server: stopped by hand, or cut off. */
export class JobError extends Error {
  constructor(message: string, readonly stopped = false) { super(message) }
}
export const wasStopped = (e: unknown) => e instanceof JobError && e.stopped

// ------------------------------------------------------------------ what is running

export const runningJobs = ref<Job[]>([])
export const notices = ref<Job[]>([])
export const jobsOf = (...kinds: string[]) => runningJobs.value.filter(j => kinds.includes(j.kind))

/** A page that shows the outcome of these kinds itself, so no notice is needed while it is open. */
interface Watcher { kinds: string[]; shown: () => boolean }
const watchers = new Set<Watcher>()

const waiting = new Map<string, { promise: Promise<Job>; settle: (job: Job) => void; fail: (e: Error) => void }>()
const announced = new Set<string>()
let timer = 0
let misses = 0

function finished(job: Job) {
  runningJobs.value = runningJobs.value.filter(j => j.id !== job.id)
  waiting.get(job.id)?.settle(job)
  waiting.delete(job.id)
  if (announced.has(job.id)) return
  announced.add(job.id)
  if (job.status === 'cancelled' || [...watchers].some(w => w.kinds.includes(job.kind) && w.shown())) return
  notices.value = [...notices.value.slice(-2), job]
}

export const dismissNotice = (id: string) => { notices.value = notices.value.filter(j => j.id !== id) }

/** Asks what is running now, and keeps asking for as long as something is. */
export async function checkJobs() {
  window.clearTimeout(timer)
  try {
    const now = (await api.get<Job[]>('/running')).data
    const gone = [...new Set([...runningJobs.value.map(j => j.id), ...waiting.keys()])].filter(id => !now.some(j => j.id === id))
    runningJobs.value = now
    for (const job of await Promise.all(gone.map(jobsApi.get))) if (job.status !== 'running') finished(job)
    misses = 0
  } catch {
    if (++misses >= 5) {
      waiting.forEach(w => w.fail(new JobError('The studio server didn’t answer. Is it running?')))
      waiting.clear()
      runningJobs.value = []
      misses = 0
    }
  }
  window.clearTimeout(timer)
  if (runningJobs.value.length || waiting.size) timer = window.setTimeout(checkJobs, 700)
}

/** Resolves when the job is over, however it went. */
export function jobEnded(job: Job): Promise<Job> {
  if (job.status !== 'running') { finished(job); return Promise.resolve(job) }
  const known = waiting.get(job.id)
  if (known) return known.promise
  let settle!: (job: Job) => void, fail!: (e: Error) => void
  const promise = new Promise<Job>((yes, no) => { settle = yes; fail = no })
  waiting.set(job.id, { promise, settle, fail })
  if (!runningJobs.value.some(j => j.id === job.id)) runningJobs.value = [...runningJobs.value, job]
  window.clearTimeout(timer)
  timer = window.setTimeout(checkJobs, 300)
  return promise
}

/** What the action answered. Throws what it would have thrown, so callers handle errors as before. */
export async function jobResult<T>(job: Job): Promise<T> {
  if (job.status === 'cancelled') throw new JobError('Stopped.', true)
  if (job.hasResult) return (await api.get<T>(`/${job.id}/result`)).data
  throw new JobError(job.status === 'done' ? 'The result of that job is no longer kept.' : job.message ?? 'It failed.')
}

/** Starts an action that carries on without this page. */
export async function startJob(client: AxiosInstance, path: string, body?: unknown, config: AxiosRequestConfig = {}): Promise<Job> {
  const job = (await client.post<Job>(path, body, { ...config, headers: { ...config.headers, 'X-Studio-Job': '1' } })).data
  void jobEnded(job).catch(() => { /* whoever waits for it hears about it */ })
  return job
}

/** The same, for callers that only want the answer. If their page is left meanwhile, nothing after this runs. */
export async function jobPost<T>(client: AxiosInstance, path: string, body?: unknown, config?: AxiosRequestConfig): Promise<T> {
  const open = [...watchers]
  const job = await startJob(client, path, body, config)
  return answer<T>(job, open.find(w => w.kinds.includes(job.kind)))
}

async function answer<T>(job: Job, owner?: Watcher): Promise<T> {
  const left = () => !!owner && !watchers.has(owner)
  const never = new Promise<T>(() => { /* the page is gone; the next visit picks the job up */ })
  try {
    const ended = await jobEnded(job)
    if (left()) return never
    const result = await jobResult<T>(ended)
    if (left()) return never
    if (!owner || owner.shown()) markSeen(job.id)
    return result
  } catch (e) {
    if (left()) return never
    if (!owner || owner.shown()) markSeen(job.id)
    throw e
  }
}

export const markSeen = (id: string) => { jobsApi.seen(id).catch(() => { /* only means it is offered once more */ }) }
export async function stopJob(id: string) { try { await jobsApi.cancel(id) } catch { /* it had just ended */ } await checkJobs() }

// ------------------------------------------------------------------ pages

/**
 * Call in setup of a page that shows these kinds. `back` gets the job that was running, or that finished
 * unseen, when the page is opened again, and any job opened from the Jobs page or a notice (asked = true).
 */
export function usePageJobs(kinds: string[], back?: (job: Job, result: <T>() => Promise<T>, asked: boolean) => void, options: { shown?: () => boolean; keepLast?: boolean } = {}) {
  const route = useRoute()
  const router = useRouter()
  const me: Watcher = { kinds, shown: options.shown ?? (() => true) }
  const askedFor = () => typeof route.query.job === 'string' ? route.query.job : ''

  async function look(id: string) {
    try {
      const job = id ? await jobsApi.get(id) : await jobsApi.latest(kinds)
      if (!job || !watchers.has(me) || !kinds.includes(job.kind)) return
      if (!id && job.status !== 'running' && (job.status === 'cancelled' || (job.seen && !(options.keepLast && job.status === 'done')))) return
      // Only whoever shows it may take it out of the address: the page it is meant for can still be on its way in
      if (id) await router.replace({ query: { ...route.query, job: undefined } })
      back!(job, <T>() => answer<T>(job, me), !!id)
    } catch { /* no server, or gone from the log: the page works without */ }
  }

  onMounted(() => {
    watchers.add(me)
    if (!back) return
    look(askedFor())
  })
  watch(askedFor, id => {
    if (id && back && watchers.has(me)) look(id)
  })
  onBeforeUnmount(() => { watchers.delete(me) })
}

/** Kinds shown by something that isn't a page (the assistant). */
export const openers: Record<string, (job: Job) => void> = {}

export const canOpen = (job: Job) => !!openers[job.kind] || !!job.page

export function jobLink(job: Job) {
  const url = new URL(job.page ?? '/', location.origin)
  if (job.background && (job.hasResult || job.status === 'running')) url.searchParams.set('job', job.id)
  return url.pathname + url.search
}

// ------------------------------------------------------------------ words

const clock = ref(Date.now())
let clockUsers = 0
let clockTimer = 0
/** Ticks once a second while a component that shows running time is open. */
export function useClock() {
  onMounted(() => { if (!clockUsers++) { clock.value = Date.now(); clockTimer = window.setInterval(() => { clock.value = Date.now() }, 1000) } })
  onBeforeUnmount(() => { if (!--clockUsers) window.clearInterval(clockTimer) })
  return computed(() => clock.value)
}

export function duration(job: Job, now = Date.now()) {
  const ms = Math.max(0, (job.finishedAt ? Date.parse(job.finishedAt) : now) - Date.parse(job.startedAt))
  if (ms < 1000) return job.finishedAt ? `${ms} ms` : '0 s'
  if (ms < 60_000) return job.finishedAt && ms < 10_000 ? `${(ms / 1000).toFixed(1)} s` : `${Math.floor(ms / 1000)} s`
  return `${Math.floor(ms / 60_000)} min ${Math.floor(ms / 1000) % 60} s`
}

export function ago(iso: string) {
  const minutes = Math.floor((Date.now() - Date.parse(iso)) / 60_000)
  if (minutes < 1) return 'just now'
  if (minutes < 60) return `${minutes} min ago`
  return new Date(iso).toLocaleString(undefined, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })
}

export const statusWord: Record<Job['status'], string> = { running: 'Running', done: 'Done', failed: 'Failed', cancelled: 'Stopped', interrupted: 'Cut off' }
