<template>
  <div class="gateway-traces">
    <!-- Header -->
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Local gateway diagnostics
        </div>
        <h1 class="page-title">Gateway Traces</h1>
        <p class="page-says">
          Every call through the local gateway, policy by policy — timings, outbound HTTP calls, variables and the effective policy that ran.
        </p>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <span class="inline-flex items-center gap-2 rounded-full border border-slate-200 bg-white px-3 py-1.5 text-xs font-bold text-slate-600">
          <LockClosedIcon class="h-3.5 w-3.5" /> Secrets masked
          <span class="info" title="Named values marked secret (and Key Vault values) are replaced with •••• everywhere in traces: headers, bodies, variables and messages. The effective policy keeps {{references}} instead of values.">i</span>
        </span>
        <router-link to="/gateway" class="btn btn-secondary gap-2"><ServerStackIcon class="h-4 w-4" /> Local Gateway</router-link>
      </div>
    </div>

    <div v-if="error" class="mb-5 flex items-start gap-3 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-700">
      <ExclamationTriangleIcon class="mt-0.5 h-5 w-5 flex-none" />
      <div class="flex-1 break-words">{{ error }}</div>
      <button class="text-rose-500 hover:text-rose-700" @click="error = ''"><XMarkIcon class="h-4 w-4" /></button>
    </div>

    <div class="grid grid-cols-1 gap-5 xl:grid-cols-[22rem_minmax(0,1fr)]">
      <!-- Left: trace list -->
      <div>
        <div class="card xl:sticky xl:top-24">
          <div class="mb-3 flex items-center justify-between">
            <div>
              <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Recent</p>
              <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
                Traces <span class="text-slate-400">({{ list.length }})</span>
                <span class="info" title="Most recent calls made to /gateway/… on this machine. Traces live in memory and are cleared when the backend restarts.">i</span>
              </h3>
            </div>
            <button class="btn btn-secondary !min-h-9 gap-1 !px-3 text-xs" :disabled="loadingList" @click="loadList">
              <ArrowPathIcon class="h-4 w-4" :class="{ 'animate-spin': loadingList }" /> Refresh
            </button>
          </div>
          <div class="mb-3 flex items-center justify-between gap-2">
            <label class="flex cursor-pointer items-center gap-2 text-xs font-semibold text-slate-700">
              <input v-model="autoRefresh" type="checkbox" class="h-4 w-4 rounded border-slate-300 text-blue-600" />
              Auto-refresh (3s)
              <span v-if="autoRefresh" class="h-1.5 w-1.5 animate-pulse rounded-full bg-emerald-500"></span>
            </label>
            <input v-model="listFilter" class="input !w-36 !py-1.5 text-xs" placeholder="Filter…" />
          </div>
          <div class="max-h-[70vh] space-y-1.5 overflow-y-auto pr-1">
            <button
              v-for="t in filteredList"
              :key="t.id"
              class="w-full rounded-xl border px-3 py-2 text-left transition"
              :class="t.id === selectedId ? 'border-blue-300 bg-blue-50 ring-2 ring-blue-100' : 'border-slate-100 bg-white hover:border-blue-200 hover:bg-blue-50/40'"
              @click="select(t.id)"
            >
              <div class="flex items-center gap-2">
                <span class="method" :class="methodClass(t.method)">{{ t.method }}</span>
                <span class="font-mono text-xs font-extrabold" :class="statusText(t.status)">{{ t.status ?? '—' }}</span>
                <span class="ml-auto font-mono text-[11px] text-slate-500">{{ fmtMs(t.totalMs) }}</span>
              </div>
              <div class="mt-1 truncate font-mono text-[11px] text-slate-700" :title="t.url">{{ shortUrl(t.url) }}</div>
              <div class="mt-1 flex items-center gap-2 text-[11px]">
                <span v-if="t.api" class="truncate text-slate-500">{{ t.api }}<template v-if="t.operation"> · {{ t.operation }}</template></span>
                <span class="ml-auto flex items-center gap-1.5 whitespace-nowrap">
                  <span v-if="t.errors" class="rounded bg-rose-100 px-1 font-bold text-rose-700">{{ t.errors }} err</span>
                  <span v-if="t.warnings" class="rounded bg-amber-100 px-1 font-bold text-amber-700">{{ t.warnings }} warn</span>
                  <span class="text-slate-400">{{ relTime(t.startedAt) }}</span>
                </span>
              </div>
            </button>
            <div v-if="!list.length && !loadingList" class="rounded-xl border border-dashed border-slate-200 p-5 text-center text-xs text-slate-500">
              No traces yet. Call an API through
              <router-link to="/api-tester" class="font-bold text-blue-600 hover:underline">API Tester</router-link>
              with the local gateway, or load a repo on
              <router-link to="/gateway" class="font-bold text-blue-600 hover:underline">Local Gateway</router-link>.
            </div>
          </div>
        </div>
      </div>

      <!-- Right: selected trace -->
      <div class="min-w-0 space-y-5">
        <div v-if="!trace && !loadingTrace" class="card py-16 text-center text-slate-500">
          <PorterMark class="porter-quiet mx-auto mb-4" />
          Select a trace on the left to see its policy waterfall.
        </div>
        <div v-if="loadingTrace && !trace" class="card py-16 text-center text-slate-500">Loading trace…</div>

        <template v-if="trace">
          <!-- Header -->
          <div class="card">
            <div class="flex flex-wrap items-start justify-between gap-4">
              <div class="min-w-0">
                <div class="flex items-center gap-2">
                  <span class="method" :class="methodClass(trace.incomingRequest.method)">{{ trace.incomingRequest.method }}</span>
                  <span class="truncate font-mono text-sm text-slate-800" :title="trace.incomingRequest.url">{{ trace.incomingRequest.url }}</span>
                </div>
                <div class="mt-3 grid grid-cols-2 gap-x-6 gap-y-1 text-xs sm:grid-cols-4">
                  <div><span class="k">API</span><div class="v">{{ trace.api ?? '—' }}</div></div>
                  <div><span class="k">Operation</span><div class="v">{{ trace.operation ?? '—' }}</div></div>
                  <div><span class="k">Product</span><div class="v">{{ trace.product ?? '—' }}</div></div>
                  <div><span class="k">Subscription</span><div class="v">{{ trace.subscription ?? '—' }}</div></div>
                </div>
              </div>
              <div class="flex items-stretch gap-3">
                <div class="hstat" :class="statusBox(trace.finalResponse.statusCode)">
                  <div class="k">Status</div>
                  <div class="text-2xl font-extrabold">{{ trace.finalResponse.statusCode ?? '—' }}</div>
                  <div class="text-[11px]">{{ trace.finalResponse.statusReason ?? '' }}</div>
                </div>
                <div class="hstat border-slate-200 bg-white text-slate-900">
                  <div class="k">Total</div>
                  <div class="text-2xl font-extrabold">{{ fmtMs(trace.totalMs) }}</div>
                  <div class="text-[11px] text-slate-500">{{ trace.outboundCalls.length }} outbound · {{ policyEntries.length }} steps</div>
                </div>
              </div>
            </div>
            <div class="mt-3 flex flex-wrap items-center gap-3 text-[11px] text-slate-500">
              <span class="font-mono">id {{ trace.id }}</span>
              <span>{{ fmtDate(trace.startedAt) }}</span>
              <span v-if="statusCounts.error" class="font-bold text-rose-600">{{ statusCounts.error }} errors</span>
              <span v-if="statusCounts.warning" class="font-bold text-amber-600">{{ statusCounts.warning }} warnings</span>
              <span v-if="statusCounts.skipped" class="text-slate-500">{{ statusCounts.skipped }} skipped</span>
            </div>
            <div v-if="trace.error" class="mt-3 rounded-xl border border-rose-200 bg-rose-50 px-3 py-2 font-mono text-xs text-rose-700">{{ trace.error }}</div>
          </div>

          <!-- Waterfall -->
          <div class="card">
            <div class="mb-3 flex flex-wrap items-center justify-between gap-3">
              <div>
                <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Timeline</p>
                <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
                  Policy waterfall
                  <span class="info" title="One row per policy executed, in order. Bar position = when it started relative to the request, bar length = how long it took. Rows are indented by nesting depth (choose/when, fragments). Bands group inbound / backend / outbound / on-error. Thick outlined bars are outbound HTTP calls (send-request / forward-request) — usually where the time goes.">i</span>
                </h3>
              </div>
              <div class="flex flex-wrap items-center gap-3 text-[11px] font-semibold text-slate-600">
                <span v-for="(c, s) in statusColors" :key="s" class="flex items-center gap-1">
                  <span class="h-2.5 w-2.5 rounded-sm" :style="{ background: c }"></span>{{ s }}
                </span>
                <span class="flex items-center gap-1"><span class="h-2.5 w-4 rounded-sm border-2 border-slate-800 bg-blue-200"></span>HTTP call</span>
              </div>
            </div>
            <div ref="chartWrap" class="relative w-full bg-white">
              <svg ref="svgEl" class="block w-full"></svg>
              <div
                v-if="tip"
                class="pointer-events-none absolute z-20 max-w-sm rounded-xl border border-slate-200 bg-white px-3 py-2 text-xs shadow-xl"
                :style="{ left: tip.x + 'px', top: tip.y + 'px' }"
              >
                <div class="flex items-center gap-2">
                  <span class="h-2 w-2 rounded-full" :style="{ background: statusColors[tip.e.status] }"></span>
                  <span class="font-mono font-extrabold text-slate-900">{{ tip.e.policy }}</span>
                  <span class="ml-auto font-mono text-slate-500">{{ fmtMs(tip.e.durationMs) }}</span>
                </div>
                <div class="mt-1 text-slate-500">
                  {{ tip.e.section }} · {{ tip.e.scope }}<template v-if="tip.e.fragment"> · fragment {{ tip.e.fragment }}</template>
                  · @{{ fmtMs(tip.e.startMs) }}
                </div>
                <div v-if="tip.e.message" class="mt-1 break-words text-slate-800">{{ tip.e.message }}</div>
              </div>
            </div>
          </div>

          <!-- Steps table -->
          <div class="card">
            <div class="mb-3">
              <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Execution</p>
              <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
                Steps
                <span class="info" title="Scope = where the policy came from (global, product, api, operation). The support badge says how faithfully the local gateway reproduces APIM for that policy — hover it for details.">i</span>
              </h3>
            </div>
            <div class="max-h-[36rem] overflow-auto">
              <table class="tbl">
                <thead class="sticky top-0 z-10 bg-white">
                  <tr><th>Section</th><th>Policy</th><th>Scope</th><th>Status</th><th class="text-right">ms</th><th>Message</th><th>Details</th><th>Support</th></tr>
                </thead>
                <tbody>
                  <template v-for="(e, i) in trace.entries" :key="i">
                    <tr v-if="isSeparator(e)" class="bg-slate-50">
                      <td colspan="8" class="!py-1 text-xs font-extrabold uppercase tracking-[0.15em] text-slate-500">{{ e.section }} <span v-if="e.message" class="normal-case tracking-normal text-slate-400">— {{ e.message }}</span></td>
                    </tr>
                    <tr v-else :class="rowTone(e.status)">
                      <td class="text-xs font-bold uppercase text-slate-500">{{ e.section }}</td>
                      <td class="whitespace-nowrap font-mono text-xs font-bold text-slate-900" :style="{ paddingLeft: 8 + e.depth * 14 + 'px' }">
                        <span v-if="e.depth" class="text-slate-400">└ </span>{{ e.policy }}
                        <span v-if="isHttp(e)" class="ml-1 rounded bg-blue-100 px-1 text-[11px] text-blue-700">HTTP</span>
                      </td>
                      <td class="text-xs text-slate-600">
                        {{ e.scope }}<span v-if="e.fragment" class="ml-1 rounded bg-violet-50 px-1 text-[11px] text-violet-700">fragment {{ e.fragment }}</span>
                        <span v-if="e.line" class="ml-1 text-[11px] text-slate-400">L{{ e.line }}</span>
                      </td>
                      <td><span class="spill" :class="statusPill(e.status)">{{ e.status }}</span></td>
                      <td class="text-right font-mono text-xs">{{ e.durationMs.toFixed(1) }}</td>
                      <td class="max-w-[22rem] break-words text-xs text-slate-700">{{ e.message }}</td>
                      <td class="text-[11px]">
                        <div v-for="(v, k) in e.details" :key="k" class="max-w-[18rem] truncate" :title="k + ': ' + v">
                          <span class="font-semibold text-slate-500">{{ k }}:</span> <span class="font-mono text-slate-800">{{ v }}</span>
                        </div>
                      </td>
                      <td>
                        <span v-if="e.support" class="spill whitespace-nowrap border" :class="supportMeta[e.support].tone" :title="supportMeta[e.support].explain">{{ supportMeta[e.support].label }}</span>
                      </td>
                    </tr>
                  </template>
                </tbody>
              </table>
            </div>
          </div>

          <!-- Tabs -->
          <div class="card">
            <div class="mb-4 flex flex-wrap gap-1 border-b border-slate-100 pb-2">
              <button
                v-for="t in tabs"
                :key="t.id"
                class="rounded-lg px-3 py-1.5 text-xs font-bold transition"
                :class="tab === t.id ? 'bg-blue-600 text-white' : 'text-slate-600 hover:bg-blue-50 hover:text-blue-700'"
                @click="tab = t.id"
              >
                {{ t.label }}<span v-if="t.count !== undefined" class="ml-1 opacity-70">({{ t.count }})</span>
              </button>
            </div>

            <div v-if="tab === 'incoming'">
              <HttpPanel :snap="trace.incomingRequest" />
            </div>
            <div v-else-if="tab === 'outbound'" class="space-y-4">
              <div v-if="!trace.outboundCalls.length" class="text-sm text-slate-500">No outbound HTTP calls were made (mock-response, return-response or an error before forward-request).</div>
              <div v-for="(c, i) in trace.outboundCalls" :key="i" class="rounded-xl border border-slate-100 p-3">
                <div class="mb-2 text-xs font-extrabold uppercase tracking-[0.15em] text-slate-400">Call {{ i + 1 }}</div>
                <HttpPanel :snap="c" />
              </div>
            </div>
            <div v-else-if="tab === 'response'">
              <HttpPanel :snap="trace.finalResponse" />
            </div>
            <div v-else-if="tab === 'variables'">
              <table v-if="varRows.length" class="tbl">
                <thead><tr><th>Variable</th><th>Value</th></tr></thead>
                <tbody>
                  <tr v-for="[k, v] in varRows" :key="k">
                    <td class="whitespace-nowrap font-mono text-xs font-bold text-slate-900">{{ k }}</td>
                    <td class="break-all font-mono text-xs text-slate-700">{{ v }}</td>
                  </tr>
                </tbody>
              </table>
              <div v-else class="text-sm text-slate-500">No context variables were set (set-variable).</div>
            </div>
            <div v-else-if="tab === 'warnings'">
              <ul v-if="trace.warnings.length" class="space-y-1.5">
                <li v-for="(w, i) in trace.warnings" :key="i" class="flex items-start gap-2 rounded-lg border border-amber-200 bg-amber-50 px-3 py-2 text-xs text-amber-800">
                  <ExclamationTriangleIcon class="mt-0.5 h-4 w-4 flex-none" /> {{ w }}
                </li>
              </ul>
              <div v-else class="text-sm text-slate-500">No warnings.</div>
            </div>
            <div v-else-if="tab === 'policy'">
              <div class="mb-2 flex items-center gap-2 text-xs text-slate-500">
                Effective policy after merging global → product → API → operation and expanding fragments.
                <span class="info" title="<!-- from scope --> comments mark where each block came from. Secrets stay as {{references}} — values are never included.">i</span>
              </div>
              <pre v-if="trace.effectivePolicyXml" class="max-h-[36rem] overflow-auto rounded-xl border border-slate-200 bg-slate-50 p-4 font-mono text-xs leading-relaxed text-slate-800">{{ trace.effectivePolicyXml }}</pre>
              <div v-else class="text-sm text-slate-500">No effective policy recorded for this trace.</div>
            </div>
          </div>
        </template>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import PorterMark from '@/components/PorterMark.vue'
import { computed, defineComponent, h, nextTick, onBeforeUnmount, onMounted, ref, watch, type PropType } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import * as d3 from 'd3'
import {
  ArrowPathIcon,
  ExclamationTriangleIcon,
  LockClosedIcon,
  ServerStackIcon,
  XMarkIcon
} from '@heroicons/vue/24/outline'
import { gatewayApi, supportMeta, type GatewayTrace, type HttpSnapshot, type TraceEntry, type TraceSummary } from '../services/gateway'

type Status = TraceEntry['status']

const route = useRoute()
const router = useRouter()

const list = ref<TraceSummary[]>([])
const listFilter = ref('')
const loadingList = ref(false)
const autoRefresh = ref(false)
const selectedId = ref<string | null>(null)
const trace = ref<GatewayTrace | null>(null)
const loadingTrace = ref(false)
const error = ref('')
const tab = ref<'incoming' | 'outbound' | 'response' | 'variables' | 'warnings' | 'policy'>('incoming')

const chartWrap = ref<HTMLDivElement | null>(null)
const svgEl = ref<SVGSVGElement | null>(null)
const tip = ref<{ x: number; y: number; e: TraceEntry } | null>(null)

const statusColors: Record<Status, string> = {
  ok: 'rgb(var(--e-600))',
  error: 'rgb(var(--r-400))',
  warning: 'rgb(var(--a-500))',
  skipped: 'rgb(var(--n-400))',
  info: 'rgb(var(--i-500))'
}
const sectionFill: Record<string, string> = {
  inbound: 'rgb(var(--n-50))',
  backend: 'rgb(var(--n-50))',
  outbound: 'rgb(var(--e-50))',
  'on-error': 'rgb(var(--r-50))'
}

// --- Small HTTP snapshot panel (render function — no extra file) ---
const HttpPanel = defineComponent({
  props: { snap: { type: Object as PropType<HttpSnapshot>, required: true } },
  setup(props) {
    return () => {
      const s = props.snap
      const headers = Object.entries(s.headers ?? {})
      const code = s.statusCode
      const tone = code == null ? 'text-slate-500' : code >= 500 ? 'text-rose-600' : code >= 400 ? 'text-amber-600' : 'text-emerald-600'
      return h('div', { class: 'space-y-3' }, [
        h('div', { class: 'flex flex-wrap items-center gap-3' }, [
          h('span', { class: 'rounded-md border border-slate-200 bg-slate-50 px-1.5 py-0.5 font-mono text-[11px] font-extrabold' }, s.method || '—'),
          h('span', { class: 'min-w-0 flex-1 break-all font-mono text-xs text-slate-800' }, s.url || '—'),
          code != null ? h('span', { class: `font-mono text-xs font-extrabold ${tone}` }, `${code} ${s.statusReason ?? ''}`) : null,
          s.durationMs != null ? h('span', { class: 'font-mono text-xs text-slate-500' }, `${s.durationMs.toFixed(1)} ms`) : null
        ]),
        headers.length
          ? h('table', { class: 'w-full text-left text-xs' }, [
              h('thead', [h('tr', [
                h('th', { class: 'border-b border-slate-200 px-2 py-1 text-xs font-extrabold uppercase tracking-wider text-slate-500' }, 'Header'),
                h('th', { class: 'border-b border-slate-200 px-2 py-1 text-xs font-extrabold uppercase tracking-wider text-slate-500' }, 'Value')
              ])]),
              h('tbody', headers.map(([k, v]) => h('tr', { key: k }, [
                h('td', { class: 'whitespace-nowrap border-b border-slate-100 px-2 py-1 font-mono font-bold text-slate-700' }, k),
                h('td', { class: 'break-all border-b border-slate-100 px-2 py-1 font-mono text-slate-600' }, v)
              ])))
            ])
          : h('div', { class: 'text-xs text-slate-400' }, 'No headers'),
        s.body
          ? h('pre', { class: 'max-h-80 overflow-auto rounded-xl border border-slate-200 bg-slate-50 p-3 font-mono text-xs text-slate-800' }, prettyBody(s.body))
          : h('div', { class: 'text-xs text-slate-400' }, 'No body')
      ])
    }
  }
})

function prettyBody(b: string): string {
  try { return JSON.stringify(JSON.parse(b), null, 2) } catch { return b }
}

function errMsg(err: any): string {
  return err?.response?.data?.error ?? err?.message ?? String(err)
}

// --- Data ---
async function loadList() {
  loadingList.value = true
  try {
    list.value = await gatewayApi.traces()
    if (!selectedId.value && list.value.length && !route.query.id) select(list.value[0].id)
  } catch (err) {
    error.value = errMsg(err)
  } finally {
    loadingList.value = false
  }
}

async function loadTrace(id: string) {
  loadingTrace.value = true
  try {
    trace.value = await gatewayApi.trace(id)
    tip.value = null
    await nextTick()
    draw()
  } catch (err) {
    error.value = errMsg(err)
    trace.value = null
  } finally {
    loadingTrace.value = false
  }
}

function select(id: string) {
  selectedId.value = id
  if (route.query.id !== id) router.replace({ query: { ...route.query, id } })
  loadTrace(id)
}

watch(() => route.query.id, (id) => {
  if (typeof id === 'string' && id && id !== selectedId.value) {
    selectedId.value = id
    loadTrace(id)
  }
})

let poll: ReturnType<typeof setInterval> | null = null
watch(autoRefresh, (on) => {
  if (poll) { clearInterval(poll); poll = null }
  if (on) poll = setInterval(loadList, 3000)
})

const filteredList = computed(() => {
  const q = listFilter.value.trim().toLowerCase()
  if (!q) return list.value
  return list.value.filter(t => [t.url, t.method, t.api ?? '', t.operation ?? '', String(t.status ?? '')].some(s => s.toLowerCase().includes(q)))
})

function isSeparator(e: TraceEntry) { return e.policy === '·' }
function isHttp(e: TraceEntry) { return /^(send-request|forward-request|send-one-way-request)$/.test(e.policy) }

const policyEntries = computed(() => trace.value?.entries.filter(e => !isSeparator(e)) ?? [])
const statusCounts = computed(() => {
  const c: Record<Status, number> = { ok: 0, error: 0, warning: 0, skipped: 0, info: 0 }
  for (const e of policyEntries.value) c[e.status] = (c[e.status] ?? 0) + 1
  return c
})
const varRows = computed(() => Object.entries(trace.value?.finalVariables ?? {}))

const tabs = computed(() => {
  const t = trace.value
  return [
    { id: 'incoming' as const, label: 'Incoming request', count: undefined as number | undefined },
    { id: 'outbound' as const, label: 'Outbound calls', count: t?.outboundCalls.length },
    { id: 'response' as const, label: 'Final response', count: undefined },
    { id: 'variables' as const, label: 'Variables', count: varRows.value.length },
    { id: 'warnings' as const, label: 'Warnings', count: t?.warnings.length },
    { id: 'policy' as const, label: 'Effective policy', count: undefined }
  ]
})

// --- D3 waterfall ---
function draw() {
  const svgNode = svgEl.value
  const wrap = chartWrap.value
  const t = trace.value
  if (!svgNode || !wrap || !t) return
  const svg = d3.select(svgNode)
  svg.selectAll('*').remove()

  const rows = policyEntries.value
  const width = Math.max(480, wrap.clientWidth)
  const rowH = 22
  const labelW = Math.min(300, Math.max(180, width * 0.3))
  const margin = { top: 28, right: 56, bottom: 10, left: 8 }
  const height = margin.top + Math.max(1, rows.length) * rowH + margin.bottom
  svg.attr('width', width).attr('height', height).attr('viewBox', `0 0 ${width} ${height}`)

  if (!rows.length) {
    svg.append('text').attr('x', width / 2).attr('y', 40).attr('text-anchor', 'middle')
      .attr('fill', 'rgb(var(--n-600))').attr('font-size', 12).text('No policy steps recorded.')
    return
  }

  const maxEnd = d3.max(rows, e => e.startMs + e.durationMs) ?? 0
  const domainMax = Math.max(t.totalMs, maxEnd, 1)
  const x = d3.scaleLinear().domain([0, domainMax]).range([margin.left + labelW, width - margin.right]).nice()
  const y = (i: number) => margin.top + i * rowH

  // Axis + grid
  const ticks = x.ticks(Math.max(2, Math.floor((width - labelW) / 90)))
  const g = svg.append('g')
  g.selectAll('line.grid').data(ticks).join('line')
    .attr('x1', d => x(d)).attr('x2', d => x(d)).attr('y1', margin.top - 4).attr('y2', height - margin.bottom)
    .attr('stroke', 'rgb(var(--n-50))')
  g.selectAll('text.tick').data(ticks).join('text')
    .attr('x', d => x(d)).attr('y', 14).attr('text-anchor', 'middle')
    .attr('font-size', 10).attr('fill', 'rgb(var(--n-500))').attr('font-family', 'ui-monospace, monospace')
    .text(d => `${d}ms`)

  // Section bands
  const bands: Array<{ section: string; start: number; end: number }> = []
  rows.forEach((e, i) => {
    const last = bands[bands.length - 1]
    if (last && last.section === e.section) last.end = i
    else bands.push({ section: e.section, start: i, end: i })
  })
  const bandG = svg.append('g')
  bandG.selectAll('rect').data(bands).join('rect')
    .attr('x', 0).attr('width', width)
    .attr('y', b => y(b.start)).attr('height', b => (b.end - b.start + 1) * rowH)
    .attr('fill', b => sectionFill[b.section] ?? 'rgb(var(--n-50))').attr('opacity', 0.7)
  bandG.selectAll('line').data(bands).join('line')
    .attr('x1', 0).attr('x2', width).attr('y1', b => y(b.start)).attr('y2', b => y(b.start))
    .attr('stroke', 'rgb(var(--n-100))')
  bandG.selectAll('text').data(bands).join('text')
    .attr('x', width - 6).attr('y', b => y(b.start) + 12).attr('text-anchor', 'end')
    .attr('font-size', 9).attr('font-weight', 800).attr('letter-spacing', '0.12em')
    .attr('fill', 'rgb(var(--n-500))').text(b => b.section.toUpperCase())

  // Total marker
  svg.append('line').attr('x1', x(t.totalMs)).attr('x2', x(t.totalMs))
    .attr('y1', margin.top - 6).attr('y2', height - margin.bottom)
    .attr('stroke', 'rgb(var(--n-800))').attr('stroke-dasharray', '3 3').attr('opacity', 0.5)

  // Rows
  const rowG = svg.append('g').selectAll<SVGGElement, TraceEntry>('g').data(rows).join('g')
    .attr('transform', (_d, i) => `translate(0, ${y(i)})`)
    .style('cursor', 'default')

  rowG.append('rect').attr('class', 'hover-bg').attr('x', 0).attr('width', width).attr('height', rowH)
    .attr('fill', 'transparent')

  rowG.append('text')
    .attr('x', d => margin.left + d.depth * 12)
    .attr('y', rowH / 2 + 4)
    .attr('font-size', 11)
    .attr('font-family', 'ui-monospace, monospace')
    .attr('font-weight', d => (isHttp(d) ? 800 : 600))
    .attr('fill', d => (d.status === 'skipped' ? 'rgb(var(--n-400))' : isHttp(d) ? 'rgb(var(--g-600))' : 'rgb(var(--n-900))'))
    .text(d => {
      const label = (d.depth ? '└ ' : '') + d.policy + (d.fragment ? ` ⟨${d.fragment}⟩` : '')
      const maxChars = Math.floor((labelW - d.depth * 12) / 6.6)
      return label.length > maxChars ? label.slice(0, Math.max(3, maxChars - 1)) + '…' : label
    })

  rowG.append('rect')
    .attr('x', d => x(d.startMs))
    .attr('y', d => (isHttp(d) ? 3 : 6))
    .attr('height', d => (isHttp(d) ? rowH - 6 : rowH - 12))
    .attr('width', d => Math.max(2, x(d.startMs + d.durationMs) - x(d.startMs)))
    .attr('rx', 3)
    .attr('fill', d => statusColors[d.status] ?? 'rgb(var(--g-500))')
    .attr('opacity', d => (d.status === 'skipped' ? 0.5 : 0.9))
    .attr('stroke', d => (isHttp(d) ? 'rgb(var(--n-900))' : 'none'))
    .attr('stroke-width', d => (isHttp(d) ? 1.5 : 0))

  rowG.append('text')
    .attr('x', d => x(d.startMs + d.durationMs) + 4)
    .attr('y', rowH / 2 + 4)
    .attr('font-size', 10)
    .attr('font-family', 'ui-monospace, monospace')
    .attr('fill', d => (isHttp(d) ? 'rgb(var(--n-900))' : 'rgb(var(--n-600))'))
    .attr('font-weight', d => (isHttp(d) ? 700 : 400))
    .text(d => (d.durationMs >= 0.05 || isHttp(d) ? fmtMs(d.durationMs) : ''))

  rowG
    .on('mouseenter', function (event: MouseEvent, d) {
      d3.select(this).select('rect.hover-bg').attr('fill', 'rgba(59,130,246,0.08)')
      moveTip(event, d)
    })
    .on('mousemove', (event: MouseEvent, d) => moveTip(event, d))
    .on('mouseleave', function () {
      d3.select(this).select('rect.hover-bg').attr('fill', 'transparent')
      tip.value = null
    })
}

function moveTip(event: MouseEvent, e: TraceEntry) {
  const wrap = chartWrap.value
  if (!wrap) return
  const r = wrap.getBoundingClientRect()
  let px = event.clientX - r.left + 14
  const py = event.clientY - r.top + 14
  if (px > r.width - 300) px = Math.max(0, event.clientX - r.left - 310)
  tip.value = { x: px, y: py, e }
}

let ro: ResizeObserver | null = null
let raf = 0

watch(chartWrap, (el, old) => {
  if (old && ro) ro.unobserve(old)
  if (el && ro) ro.observe(el)
})

// --- Formatting ---
function methodClass(m: string): string {
  switch ((m || '').toUpperCase()) {
    case 'GET': return 'bg-emerald-50 text-emerald-700 border-emerald-200'
    case 'POST': return 'bg-info-50 text-info-700 border-info-200'
    case 'PUT': return 'bg-amber-50 text-amber-700 border-amber-200'
    case 'PATCH': return 'bg-violet-50 text-violet-700 border-violet-200'
    case 'DELETE': return 'bg-rose-50 text-rose-700 border-rose-200'
    default: return 'bg-slate-50 text-slate-700 border-slate-200'
  }
}
function statusText(s: number | null) {
  if (s == null) return 'text-slate-400'
  if (s >= 500) return 'text-rose-600'
  if (s >= 400) return 'text-amber-600'
  if (s >= 200 && s < 300) return 'text-emerald-600'
  return 'text-slate-600'
}
function statusBox(s: number | null) {
  if (s == null) return 'border-slate-200 bg-slate-50 text-slate-600'
  if (s >= 500) return 'border-rose-200 bg-rose-50 text-rose-700'
  if (s >= 400) return 'border-amber-200 bg-amber-50 text-amber-700'
  return 'border-emerald-200 bg-emerald-50 text-emerald-700'
}
function statusPill(s: Status) {
  return {
    ok: 'bg-emerald-50 text-emerald-700 border-emerald-200',
    error: 'bg-rose-50 text-rose-700 border-rose-200',
    warning: 'bg-amber-50 text-amber-700 border-amber-200',
    skipped: 'bg-slate-50 text-slate-500 border-slate-200',
    info: 'bg-blue-50 text-blue-700 border-blue-200'
  }[s] + ' border'
}
function rowTone(s: Status) {
  if (s === 'error') return 'bg-rose-50/50'
  if (s === 'warning') return 'bg-amber-50/40'
  if (s === 'skipped') return 'opacity-60'
  return 'hover:bg-blue-50/40'
}
function fmtMs(ms: number | null | undefined): string {
  if (ms == null) return '—'
  if (ms >= 1000) return (ms / 1000).toFixed(2) + ' s'
  if (ms >= 10) return Math.round(ms) + ' ms'
  return ms.toFixed(1) + ' ms'
}
function shortUrl(u: string): string {
  try {
    const p = new URL(u, location.origin)
    return p.pathname + p.search
  } catch {
    return u
  }
}
function fmtDate(s: string): string {
  const d = new Date(s)
  return isNaN(d.getTime()) ? s : d.toLocaleString()
}
function relTime(s: string): string {
  const diff = (Date.now() - new Date(s).getTime()) / 1000
  if (!isFinite(diff)) return ''
  if (diff < 60) return `${Math.max(0, Math.round(diff))}s ago`
  if (diff < 3600) return `${Math.round(diff / 60)}m ago`
  if (diff < 86400) return `${Math.round(diff / 3600)}h ago`
  return `${Math.round(diff / 86400)}d ago`
}

onMounted(() => {
  ro = new ResizeObserver(() => {
    cancelAnimationFrame(raf)
    raf = requestAnimationFrame(draw)
  })
  if (chartWrap.value) ro.observe(chartWrap.value)
  const id = route.query.id
  if (typeof id === 'string' && id) {
    selectedId.value = id
    loadTrace(id)
  }
  loadList()
})

onBeforeUnmount(() => {
  if (poll) clearInterval(poll)
  ro?.disconnect()
  cancelAnimationFrame(raf)
})
</script>

<style scoped>
.info {
  @apply inline-flex h-4 w-4 flex-none cursor-help items-center justify-center rounded-full border border-slate-300 bg-white font-serif text-[10px] font-bold normal-case italic tracking-normal text-slate-500;
}
.method {
  @apply inline-block min-w-[3.5rem] rounded-md border px-1.5 py-0.5 text-center font-mono text-[10px] font-extrabold;
}
.k {
  @apply text-[10px] font-extrabold uppercase tracking-[0.15em] text-slate-400;
}
.v {
  @apply truncate font-mono text-slate-800;
}
.hstat {
  @apply min-w-[7rem] rounded-2xl border px-4 py-2 text-center;
}
.tbl {
  @apply w-full text-left text-sm;
}
.tbl th {
  @apply border-b border-slate-200 px-2 py-2 text-[11px] font-extrabold uppercase tracking-[0.1em] text-slate-500;
}
.tbl td {
  @apply border-b border-slate-100 px-2 py-1.5 align-top;
}
.spill {
  @apply inline-block rounded-md px-1.5 py-0.5 text-[10px] font-bold uppercase tracking-wide;
}
</style>
