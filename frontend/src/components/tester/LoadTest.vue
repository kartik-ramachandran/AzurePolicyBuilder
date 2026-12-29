<template>
  <div class="space-y-5">
    <section class="card">
      <h3 class="text-lg font-extrabold text-slate-900">Load test</h3>
      <p class="mt-1 text-sm text-slate-500">Each user sends the request again as soon as the last answer is in. Use it only on APIs you’re allowed to load.</p>

      <form class="mt-4 grid gap-4 sm:grid-cols-3" @submit.prevent="start">
        <label class="block text-sm font-medium sm:col-span-3">Request
          <select v-model="picked" class="input mt-1 w-full" :disabled="running">
            <option value="">{{ current.url ? `The one on the Request tab: ${current.method} ${current.url}` : 'The one on the Request tab (empty)' }}</option>
            <optgroup v-for="c in collections.filter(c => c.requests.length)" :key="c.id" :label="c.name">
              <option v-for="r in c.requests" :key="r.id" :value="r.id">{{ r.method }} {{ r.name }}</option>
            </optgroup>
          </select>
        </label>
        <label class="block text-sm font-medium">Users at once
          <input v-model.number="users" type="number" min="1" max="200" required class="input mt-1 w-full" :disabled="running" />
        </label>
        <label class="block text-sm font-medium">Length in seconds
          <input v-model.number="seconds" type="number" min="1" max="600" required class="input mt-1 w-full" :disabled="running" />
        </label>
        <label class="block text-sm font-medium">Build up over (seconds)
          <input v-model.number="ramp" type="number" min="0" max="599" required class="input mt-1 w-full" :disabled="running" />
        </label>
        <div class="flex flex-wrap items-center gap-3 sm:col-span-3">
          <button v-if="!running" type="submit" class="btn btn-primary" :disabled="starting">Start load test</button>
          <button v-else type="button" class="btn btn-secondary" :disabled="stopping" @click="stop">{{ stopping ? 'Stopping' : 'Stop' }}</button>
          <span v-if="running" class="text-sm text-slate-500" role="status">
            {{ report!.elapsedSeconds >= report!.seconds ? 'Waiting for the last answers' : `${Math.floor(report!.elapsedSeconds)} of ${report!.seconds} seconds` }}
          </span>
        </div>
      </form>
      <div v-if="running" class="mt-4 h-1.5 rounded-full bg-slate-100"><div class="h-full rounded-full bg-primary-500 transition-[width]" :style="{ width: `${Math.min(100, report!.elapsedSeconds / report!.seconds * 100)}%` }"></div></div>
      <p v-if="error" class="mt-4 rounded-xl border border-red-200 bg-red-50 px-3 py-2 text-sm font-semibold text-red-700" role="alert">{{ error }}</p>
    </section>

    <section v-if="report" class="card load-report">
      <div class="flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <span :class="['text-xs font-bold', methodClass(report.method)]">{{ report.method }}</span>
        <h3 class="min-w-0 truncate font-extrabold text-slate-900" :title="report.url">{{ report.name || report.url }}</h3>
        <span class="text-sm text-slate-500">{{ describe(report) }}{{ report.stopped ? ', stopped early' : '' }}</span>
      </div>
      <div class="mt-4 grid grid-cols-2 gap-x-4 gap-y-5 sm:grid-cols-4">
        <div v-for="t in tiles" :key="t.label">
          <div class="text-sm text-slate-500">{{ t.label }}</div>
          <div class="text-2xl font-semibold text-slate-900">{{ t.value }}</div>
          <div class="text-xs text-slate-500">{{ t.note }}</div>
        </div>
      </div>
      <div v-if="report.timeline.length" class="mt-6 grid gap-6 lg:grid-cols-2">
        <LoadChart title="Requests a second" kind="count" :timeline="report.timeline" :seconds="report.seconds" />
        <LoadChart title="Average response time (ms)" kind="time" :timeline="report.timeline" :seconds="report.seconds" />
      </div>
      <div class="mt-6 grid gap-6 text-sm lg:grid-cols-2">
        <div>
          <h4 class="font-bold text-slate-900">Response times</h4>
          <dl class="mt-2 divide-y divide-slate-100">
            <div v-for="[k, v] in times" :key="k" class="flex justify-between py-1.5"><dt class="text-slate-600">{{ k }}</dt><dd class="font-semibold tabular-nums">{{ time(v) }}</dd></div>
          </dl>
        </div>
        <div>
          <h4 class="font-bold text-slate-900">Answers</h4>
          <dl class="mt-2 divide-y divide-slate-100">
            <div v-for="[k, v] in answers" :key="k" class="flex justify-between gap-4 py-1.5"><dt class="min-w-0 break-words text-slate-600">{{ k }}</dt><dd class="font-semibold tabular-nums">{{ v.toLocaleString() }}</dd></div>
          </dl>
        </div>
      </div>
      <details v-if="report.timeline.length && !report.running" class="mt-5 text-sm">
        <summary class="cursor-pointer font-bold text-primary-600">Every second as a table</summary>
        <div class="mt-3 max-h-80 overflow-auto">
          <table class="w-full text-right tabular-nums">
            <thead><tr class="text-slate-500"><th class="py-1 text-left font-medium">Second</th><th class="font-medium">Passed</th><th class="font-medium">Failed</th><th class="font-medium">Average</th></tr></thead>
            <tbody><tr v-for="s in report.timeline" :key="s.second" class="border-t border-slate-100"><td class="py-1 text-left">{{ s.second }}</td><td>{{ s.passed.toLocaleString() }}</td><td>{{ s.failed.toLocaleString() }}</td><td>{{ s.passed + s.failed ? formatMs(s.averageMs) : '–' }}</td></tr></tbody>
          </table>
        </div>
      </details>
    </section>

    <section v-if="finished.length" class="card">
      <div class="flex items-center justify-between gap-3">
        <h3 class="font-extrabold text-slate-900">Earlier load tests</h3>
        <button type="button" class="btn btn-secondary text-sm" @click="clear">Clear</button>
      </div>
      <ul class="mt-2 divide-y divide-slate-100">
        <li v-for="l in finished" :key="l.id">
          <button type="button" class="flex w-full flex-wrap items-center gap-x-4 gap-y-1 py-2.5 text-left text-sm disabled:opacity-60" :disabled="running" :aria-pressed="report?.id === l.id" @click="report = l">
            <span class="min-w-0 flex-1 basis-60 truncate"><span :class="['mr-1.5 text-xs font-bold', methodClass(l.method)]">{{ l.method }}</span><span class="text-slate-800">{{ l.name || l.url }}</span></span>
            <span class="text-slate-500">{{ describe(l) }}</span>
            <span class="tabular-nums text-slate-700">{{ l.perSecond.toLocaleString() }}/s, p95 {{ time(l.p95Ms) }}, {{ l.failed.toLocaleString() }} failed</span>
            <span class="text-xs text-slate-500">{{ when(l.at) }}</span>
          </button>
        </li>
      </ul>
    </section>
  </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import LoadChart from './LoadChart.vue'
import { checkJobs, usePageJobs } from '@/services/jobs'
import { completeRequest, formatMs, methodClass, testerApi, testerError, when, type Collection, type LoadReport, type TesterRequest } from '@/services/tester'

const props = defineProps<{ current: TesterRequest; collections: Collection[] }>()

const picked = ref('')
const users = ref(5)
const seconds = ref(20)
const ramp = ref(0)
const report = ref<LoadReport | null>(null)
const finished = ref<LoadReport[]>([])
const error = ref('')
const starting = ref(false)
const stopping = ref(false)
const running = computed(() => !!report.value?.running)
let timer = 0
let gone = false

const describe = (l: LoadReport) => `${l.users} user${l.users === 1 ? '' : 's'}, ${l.seconds} s${l.rampSeconds ? `, built up over ${l.rampSeconds} s` : ''}`

/** 0 means nothing answered, not an instant answer. */
const time = (ms: number) => ms ? formatMs(ms) : '–'

const tiles = computed(() => {
  const r = report.value!
  const share = r.total ? r.failed / r.total * 100 : 0
  return [
    { label: 'Requests a second', value: r.perSecond.toLocaleString(), note: `${r.total.toLocaleString()} finished` },
    { label: 'Failed', value: r.failed.toLocaleString(), note: share ? `${share < 0.1 ? 'under 0.1' : Math.round(share * 10) / 10}% of all` : r.running ? 'none so far' : 'none' },
    { label: '95th percentile', value: time(r.p95Ms), note: '95% were this fast or faster' },
    { label: '99th percentile', value: time(r.p99Ms), note: '99% were this fast or faster' }
  ]
})
const times = computed((): Array<[string, number]> => {
  const r = report.value!
  return [['Fastest', r.minMs], ['Average', r.averageMs], ['Median', r.medianMs], ['Slowest', r.maxMs]]
})
const answers = computed((): Array<[string, number]> => {
  const r = report.value!
  const rows: Array<[string, number]> = Object.entries(r.statuses).map(([k, v]) => [`Status ${k}`, v])
  if (r.timedOut) rows.push(['Timed out', r.timedOut])
  if (r.noResponse) rows.push(['No answer', r.noResponse])
  if (r.unfinished) rows.push([r.running ? 'Waiting for an answer' : 'Cut off when stopped', r.unfinished])
  for (const [k, v] of Object.entries(r.errors)) if (!k.startsWith('No full response')) rows.push([k, v])
  return rows
})

async function start() {
  error.value = ''
  const saved = props.collections.flatMap(c => c.requests).find(r => r.id === picked.value)
  const request = completeRequest(saved ?? props.current)
  if (!request.url.trim()) { error.value = 'The Request tab has no URL yet. Enter one there or pick a saved request.'; return }
  let host = ''
  try { host = new URL(request.url).hostname } catch { /* gateway path, or the server says what's wrong */ }
  const local = ['localhost', '127.0.0.1', '[::1]'].includes(host)
  if (request.mode === 'gateway' || (host && !local)) {
    const where = request.mode === 'gateway' ? 'the local gateway, which calls the real API behind it' : host
    if (!confirm(`Send real traffic to ${where}?\n\n${users.value} users, ${seconds.value} seconds, ${request.method} requests one after another.`)) return
  }
  starting.value = true
  try {
    report.value = await testerApi.startLoad(request, users.value, seconds.value, ramp.value)
    poll()
    checkJobs()
  } catch (e) { error.value = testerError(e) }
  starting.value = false
}

function poll() {
  window.clearTimeout(timer)
  timer = window.setTimeout(async () => {
    if (!report.value || gone) return
    try {
      report.value = await testerApi.load(report.value.id)
      error.value = ''
    } catch (e: any) {
      error.value = testerError(e)
      // The server restarted and the test went with it
      if (e?.response?.status === 404) { report.value = null; return }
    }
    if (gone) return
    if (report.value?.running) poll()
    else { stopping.value = false; await refresh() }
  }, 500)
}

async function stop() {
  stopping.value = true
  try { await testerApi.stopLoad(report.value!.id) } catch (e) { error.value = testerError(e); stopping.value = false }
}

async function refresh() {
  try {
    const l = await testerApi.loads()
    finished.value = l.finished
    return l
  } catch (e) { error.value = testerError(e) }
}

async function clear() {
  if (!confirm(`Delete all ${finished.value.length} earlier load tests?`)) return
  try { await testerApi.clearLoads() } catch (e) { error.value = testerError(e); return }
  if (!running.value) report.value = null
  await refresh()
}

onMounted(async () => {
  const l = await refresh()
  if (gone || !l) return
  // It keeps going on the server when this page is left
  report.value = l.current ?? l.finished[0] ?? null
  if (!l.current) return
  users.value = l.current.users
  seconds.value = l.current.seconds
  ramp.value = l.current.rampSeconds
  poll()
})
usePageJobs(['load-test'])
onBeforeUnmount(() => { gone = true; window.clearTimeout(timer) })
</script>
