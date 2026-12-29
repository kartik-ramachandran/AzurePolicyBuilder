<template>
  <div class="space-y-5">
    <p v-if="error" class="card !bg-red-50 text-sm font-semibold text-red-700">{{ error }}</p>

    <div v-else-if="summary && !summary.total" class="card text-center">
      <h3 class="text-lg font-extrabold text-slate-900">No results yet</h3>
      <p class="mt-1 text-sm text-slate-500">Send a request or run a collection, and how it went shows up here.</p>
    </div>

    <template v-else-if="summary">
      <div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <div v-for="t in tiles" :key="t.label" class="card !p-4">
          <div class="text-sm text-slate-500">{{ t.label }}</div>
          <div class="mt-1 text-2xl font-semibold text-slate-900">{{ t.value }}</div>
          <div class="text-xs text-slate-500">{{ t.note }}</div>
        </div>
      </div>

      <div class="grid gap-5 lg:grid-cols-2">
        <section class="card">
          <h3 class="font-extrabold text-slate-900">Slowest</h3>
          <ul class="mt-3 space-y-3">
            <li v-for="e in summary.slowest" :key="e.mode + e.method + e.url" class="text-sm">
              <div class="flex items-baseline gap-2">
                <span :class="['shrink-0 text-xs font-bold', methodClass(e.method)]">{{ e.method }}</span>
                <span class="min-w-0 flex-1 truncate text-slate-700" :title="e.url">{{ e.url }}</span>
                <span class="shrink-0 font-semibold tabular-nums text-slate-900" :title="`Slowest ${formatMs(e.maxMs)}, ${e.count} sent`">{{ formatMs(e.averageMs) }}</span>
              </div>
              <div class="mt-1 h-1.5 rounded-full bg-slate-100"><div class="h-full rounded-full bg-primary-500" :style="{ width: `${Math.max(1, e.averageMs / summary.slowest[0].averageMs * 100)}%` }"></div></div>
            </li>
          </ul>
        </section>

        <section class="card">
          <h3 class="font-extrabold text-slate-900">Failing most</h3>
          <p v-if="!summary.failing.length" class="mt-3 text-sm text-slate-500">Nothing has failed.</p>
          <ul v-else class="mt-3 space-y-3">
            <li v-for="e in summary.failing" :key="e.mode + e.method + e.url" class="text-sm">
              <div class="flex items-baseline gap-2">
                <span :class="['shrink-0 text-xs font-bold', methodClass(e.method)]">{{ e.method }}</span>
                <span class="min-w-0 flex-1 truncate text-slate-700" :title="e.url">{{ e.url }}</span>
                <span class="shrink-0 font-semibold tabular-nums text-slate-900">{{ e.failed }} of {{ e.count }}</span>
              </div>
              <div class="mt-1 h-1.5 rounded-full bg-slate-100"><div class="h-full rounded-full bg-red-500" :style="{ width: `${e.failed / e.count * 100}%` }"></div></div>
            </li>
          </ul>
        </section>
      </div>

      <section v-if="summary.runs.length" class="card">
        <h3 class="font-extrabold text-slate-900">Collection runs</h3>
        <ul class="mt-2 divide-y divide-slate-100">
          <li v-for="r in summary.runs" :key="r.id">
            <button type="button" class="flex w-full flex-wrap items-center gap-x-3 gap-y-1 py-2 text-left text-sm hover:text-primary-600" :aria-pressed="runId === r.id" @click="runId = runId === r.id ? '' : r.id">
              <PassChip :passed="r.passed === r.total" />
              <span class="font-bold text-slate-900">{{ r.name }}</span>
              <span class="text-slate-500">{{ r.passed }} of {{ r.total }} passed, {{ formatMs(r.timeMs) }}</span>
              <span class="ml-auto text-xs text-slate-500">{{ when(r.at) }}</span>
            </button>
          </li>
        </ul>
      </section>

      <section class="card">
        <div class="flex flex-wrap items-center gap-3">
          <h3 class="font-extrabold text-slate-900">{{ runId ? 'Results of this run' : 'All results' }}</h3>
          <button v-if="runId" type="button" class="text-xs font-bold text-primary-600 hover:underline" @click="runId = ''">Show all</button>
          <label class="ml-auto flex items-center gap-2 text-sm text-slate-600"><input v-model="failedOnly" type="checkbox" class="accent-current" /> Only failed</label>
          <button type="button" class="btn btn-secondary text-sm" @click="clear">Clear results</button>
        </div>
        <p v-if="!shown.length" class="mt-3 text-sm text-slate-500">Nothing to show here.</p>
        <ul class="mt-3 divide-y divide-slate-100">
          <li v-for="r in shown.slice(0, limit)" :key="r.id">
            <button type="button" class="flex w-full items-center gap-3 py-2.5 text-left text-sm" :aria-expanded="open?.id === r.id" @click="toggle(r)">
              <PassChip :passed="r.passed" />
              <span class="min-w-0 flex-1">
                <span class="block truncate"><span :class="['mr-1.5 text-xs font-bold', methodClass(r.method)]">{{ r.method }}</span><span class="text-slate-800">{{ r.name || r.url }}</span></span>
                <span class="block truncate text-xs text-slate-500">{{ r.passed ? (r.name ? r.url : r.mode === 'gateway' ? 'Through local gateway' : 'Direct') : r.reason }}</span>
              </span>
              <span class="hidden shrink-0 text-right text-xs tabular-nums text-slate-500 sm:block">{{ r.status || 'No answer' }}<br>{{ formatMs(r.timeMs) }}</span>
              <span class="hidden w-36 shrink-0 text-right text-xs text-slate-500 md:block">{{ when(r.at) }}</span>
            </button>
            <div v-if="open?.id === r.id" class="pb-4">
              <ResponseView :result="open" />
            </div>
          </li>
        </ul>
        <button v-if="shown.length > limit" type="button" class="btn btn-secondary mt-3 text-sm" @click="limit += 50">Show more</button>
      </section>
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import PassChip from './PassChip.vue'
import ResponseView from './ResponseView.vue'
import { formatMs, methodClass, testerApi, testerError, when, type TestResult, type TestSummary } from '@/services/tester'

const summary = ref<TestSummary | null>(null)
const results = ref<TestResult[]>([])
const open = ref<TestResult | null>(null)
const error = ref('')
const failedOnly = ref(false)
const runId = ref('')
const limit = ref(50)

const shown = computed(() => results.value.filter(r => (!failedOnly.value || !r.passed) && (!runId.value || r.runId === runId.value)))
watch([failedOnly, runId], () => { limit.value = 50 })

const tiles = computed(() => {
  const s = summary.value!
  const rate = s.passed / s.total * 100
  // 999 of 1000 must not read as 100%
  const shownRate = rate === 100 || rate === 0 ? rate : Math.min(99.9, Math.max(0.1, Math.round(rate * 10) / 10))
  return [
    { label: 'Success rate', value: `${shownRate}%`, note: `${s.passed.toLocaleString()} of ${s.total.toLocaleString()} passed` },
    { label: 'Failed', value: (s.total - s.passed).toLocaleString(), note: 'didn’t meet their checks' },
    { label: 'Average time', value: s.averageMs ? formatMs(s.averageMs) : '–', note: 'across all results' },
    { label: '95th percentile', value: s.p95Ms ? formatMs(s.p95Ms) : '–', note: '95% were this fast or faster' }
  ]
})

async function refresh() {
  try {
    const r = await testerApi.results()
    summary.value = r.summary
    results.value = r.results
    error.value = ''
  } catch (e) { error.value = testerError(e) }
}

async function toggle(r: TestResult) {
  if (open.value?.id === r.id) { open.value = null; return }
  try { open.value = await testerApi.result(r.id) } catch (e) { error.value = testerError(e) }
}

async function clear() {
  if (!confirm(`Delete all ${results.value.length} kept results? Your collections stay.`)) return
  try { await testerApi.clearResults() } catch (e) { error.value = testerError(e); return }
  open.value = null
  runId.value = ''
  await refresh()
}

onMounted(refresh)
</script>
