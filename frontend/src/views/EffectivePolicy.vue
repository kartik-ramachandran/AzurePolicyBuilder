<template>
  <div class="effective-policy">
    <!-- Header -->
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Policy resolution
        </div>
        <h1 class="page-title">Effective Policy</h1>
        <p class="page-says">
          The policy APIM actually executes for an operation — global, product, API and operation scopes merged through
          <code class="rounded bg-slate-100 px-1 text-sm">&lt;base /&gt;</code>, with fragments inlined.
        </p>
      </div>
      <div v-if="workspace?.loaded" class="flex flex-wrap items-center gap-2">
        <span class="inline-flex items-center gap-2 rounded-full border border-emerald-200 bg-emerald-50 px-3 py-1.5 text-xs font-bold text-emerald-700">
          <span class="h-1.5 w-1.5 rounded-full bg-emerald-500"></span> {{ workspace.name }}
        </span>
        <span v-if="workspace.environment" class="rounded-full border border-blue-100 bg-blue-50 px-3 py-1.5 text-xs font-bold text-blue-700">
          env: {{ workspace.environment }}
        </span>
      </div>
    </div>

    <div v-if="loadingWorkspace" class="card text-sm text-slate-500">Loading workspace…</div>

    <div v-else-if="workspaceError" class="card border-rose-200 text-sm text-rose-700">
      Could not load workspace: {{ workspaceError }}
    </div>

    <!-- Empty state -->
    <div v-else-if="!workspace || !workspace.loaded" class="card flex flex-col items-center gap-4 py-14 text-center">
      <PorterMark class="porter-quiet" />
      <div>
        <h2 class="text-lg font-bold text-slate-800">No APIOps workspace loaded</h2>
        <p class="mt-1 max-w-md text-sm text-slate-500">Load an APIOps folder on the Local Gateway page, then come back to see the merged policy for any operation.</p>
      </div>
      <router-link to="/gateway" class="btn btn-primary">Open Local Gateway</router-link>
    </div>

    <template v-else>
      <!-- Selectors -->
      <div class="card mb-5">
        <div class="grid grid-cols-1 gap-4 md:grid-cols-[1fr_1.4fr_1fr_auto] md:items-end">
          <label class="block">
            <span class="mb-1 block text-xs font-bold uppercase tracking-wider text-slate-500">API</span>
            <select v-model="selectedApi" class="input" @change="onApiChange">
              <option v-for="a in workspace.apis" :key="a.name" :value="a.name">{{ a.displayName || a.name }} ({{ a.gatewayPath }})</option>
            </select>
          </label>
          <label class="block">
            <span class="mb-1 block text-xs font-bold uppercase tracking-wider text-slate-500">
              Operation
              <span class="info" title="Leave on '(API level only)' to see the policy without an operation scope.">i</span>
            </span>
            <select v-model="selectedOperation" class="input" @change="refresh">
              <option value="">(API level only)</option>
              <option v-for="o in operations" :key="o.name" :value="o.name">
                {{ o.method.toUpperCase() }} {{ o.urlTemplate }}{{ o.hasPolicy ? '  ●' : '' }}
              </option>
            </select>
          </label>
          <label class="block">
            <span class="mb-1 block text-xs font-bold uppercase tracking-wider text-slate-500">
              Product
              <span class="info" title="Product policy only applies when the call is made with a subscription to that product. Defaults to the first product that contains this API.">i</span>
            </span>
            <select v-model="selectedProduct" class="input" @change="refresh">
              <option value="none">none</option>
              <option v-for="p in productsForApi" :key="p.name" :value="p.name">{{ p.displayName || p.name }}{{ p.hasPolicy ? '  ●' : '' }}</option>
            </select>
          </label>
          <button class="btn btn-secondary gap-2" :disabled="loading || !selectedApi" @click="refresh">
            <ArrowPathIcon class="h-4 w-4" :class="loading ? 'animate-spin' : ''" /> Reload
          </button>
        </div>
        <p class="mt-2 text-xs text-slate-400">● = scope has its own policy file</p>
      </div>

      <div v-if="error" class="card mb-5 border-rose-200 text-sm text-rose-700">{{ error }}</div>

      <template v-if="result">
        <!-- Scope chain -->
        <div class="card mb-5">
          <div class="mb-3 flex items-center gap-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
            Scope chain
            <span class="info" title="Order APIM evaluates scopes in. Each scope's base element pulls in the scope before it. '(no policy)' means that scope has no policy file, so it just passes through.">i</span>
          </div>
          <div class="flex flex-wrap items-center gap-2">
            <template v-for="(s, i) in result.scopeChain" :key="s + i">
              <span
                class="inline-flex items-center gap-2 rounded-full border px-3 py-1.5 text-sm font-bold"
                :class="isNoPolicy(s) ? 'border-slate-200 bg-slate-50 text-slate-400' : ''"
                :style="isNoPolicy(s) ? {} : { borderColor: scopeColor(scopeKind(s)) + '66', background: scopeColor(scopeKind(s)) + '14', color: `color-mix(in srgb, ${scopeColor(scopeKind(s))} 60%, rgb(var(--n-950)))` }"
              >
                <span class="h-2 w-2 rounded-full" :style="{ background: isNoPolicy(s) ? 'rgb(var(--n-200))' : scopeColor(scopeKind(s)) }"></span>
                {{ chainLabel(s) }}
                <span v-if="isNoPolicy(s)" class="text-xs font-medium italic">(no policy)</span>
              </span>
              <ChevronRightIcon v-if="i < result.scopeChain.length - 1" class="h-4 w-4 text-slate-300" />
            </template>
          </div>
        </div>

        <!-- Stats -->
        <div class="mb-5 grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6">
          <div class="stat">
            <div class="stat-label">Policy steps <span class="info" title="Every policy element APIM will run, across all sections, after merging scopes and fragments.">i</span></div>
            <div class="stat-value text-slate-900">{{ result.steps.length }}</div>
          </div>
          <div class="stat">
            <div class="stat-label">Fragments used</div>
            <div class="stat-value text-blue-700">{{ result.usedFragments.length }}</div>
            <div class="stat-list">{{ result.usedFragments.join(', ') || '—' }}</div>
          </div>
          <div class="stat" :class="result.missingFragments.length ? 'border-rose-200 bg-rose-50/60' : ''">
            <div class="stat-label">Missing fragments <span class="info" title="include-fragment references a fragment that is not in the loaded workspace. APIM would reject this policy on publish.">i</span></div>
            <div class="stat-value" :class="result.missingFragments.length ? 'text-rose-600' : 'text-slate-300'">{{ result.missingFragments.length }}</div>
            <div class="stat-list text-rose-600">{{ result.missingFragments.join(', ') }}</div>
          </div>
          <div class="stat">
            <div class="stat-label">Named values used</div>
            <div class="stat-value text-blue-700">{{ result.usedNamedValues.length }}</div>
            <div class="stat-list">{{ result.usedNamedValues.join(', ') || '—' }}</div>
          </div>
          <div class="stat" :class="result.missingNamedValues.length ? 'border-amber-200 bg-amber-50/60' : ''">
            <div class="stat-label">No local value <span class="info" title="No local value — secrets are not in the repo; set them on Local Gateway.">i</span></div>
            <div class="stat-value" :class="result.missingNamedValues.length ? 'text-amber-600' : 'text-slate-300'">{{ result.missingNamedValues.length }}</div>
            <div class="stat-list text-amber-700">{{ result.missingNamedValues.join(', ') }}</div>
          </div>
          <div class="stat" :class="result.errors.length ? 'border-rose-200 bg-rose-50/60' : ''">
            <div class="stat-label">Resolver errors</div>
            <div class="stat-value" :class="result.errors.length ? 'text-rose-600' : 'text-slate-300'">{{ result.errors.length }}</div>
          </div>
        </div>
        <div v-if="result.errors.length" class="card mb-5 border-rose-200">
          <div class="mb-2 text-xs font-extrabold uppercase tracking-wider text-rose-600">Resolver errors</div>
          <ul class="space-y-1 text-sm text-rose-700">
            <li v-for="(e, i) in result.errors" :key="i" class="flex gap-2"><ExclamationTriangleIcon class="mt-0.5 h-4 w-4 flex-none" /> {{ e }}</li>
          </ul>
        </div>

        <!-- D3 flow -->
        <div class="card mb-5">
          <div class="mb-3 flex flex-wrap items-center justify-between gap-3">
            <div class="flex items-center gap-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
              Policy flow
              <span class="info" title="Each box is one policy element in execution order, grouped by section. Colour = scope it came from; dashed outline = inlined from a fragment; indent = nesting (e.g. inside choose/when). Dot = how the local gateway runs it.">i</span>
            </div>
            <div class="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs">
              <span v-for="k in scopeKinds" :key="k" class="inline-flex items-center gap-1.5 font-semibold text-slate-600">
                <span class="h-3 w-3 rounded" :style="{ background: scopeColor(k) + '26', border: '1.5px solid ' + scopeColor(k) }"></span>{{ k }}
              </span>
              <span class="inline-flex items-center gap-1.5 font-semibold text-slate-600">
                <span class="h-3 w-3 rounded border-[1.5px] border-dashed border-slate-500"></span>fragment
              </span>
            </div>
          </div>
          <div class="mb-3 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs">
            <span class="font-bold text-slate-400">Local support:</span>
            <span v-for="(m, k) in supportMeta" :key="k" class="inline-flex items-center gap-1.5 text-slate-600" :title="m.explain">
              <span class="h-2.5 w-2.5 rounded-full" :style="{ background: supportDot(k) }"></span>{{ m.label }}
            </span>
          </div>
          <div v-if="!result.steps.length" class="py-8 text-center text-sm text-slate-400">No policy steps — nothing runs for this operation.</div>
          <div v-else ref="chartWrap" class="relative w-full overflow-x-auto">
            <svg ref="svgEl"></svg>
            <div
              v-if="tip"
              class="pointer-events-none absolute z-20 max-w-xs rounded-xl border border-slate-200 bg-white p-3 text-xs shadow-xl"
              :style="{ left: tip.x + 'px', top: tip.y + 'px' }"
            >
              <div class="mb-1 font-mono text-sm font-bold text-slate-900">&lt;{{ tip.step.policy }}&gt;</div>
              <div class="grid grid-cols-[auto_1fr] gap-x-2 gap-y-0.5 text-slate-600">
                <span class="font-semibold text-slate-400">section</span><span>{{ tip.step.section }}</span>
                <span class="font-semibold text-slate-400">scope</span><span>{{ tip.step.scope ?? '—' }}</span>
                <span class="font-semibold text-slate-400">fragment</span><span>{{ tip.step.fragment ?? '—' }}</span>
                <span class="font-semibold text-slate-400">depth</span><span>{{ tip.step.depth }}</span>
                <span class="font-semibold text-slate-400">support</span>
                <span><span class="rounded border px-1.5 py-0.5 font-bold" :class="supportMeta[tip.step.support]?.tone">{{ supportMeta[tip.step.support]?.label ?? tip.step.support }}</span></span>
              </div>
              <p class="mt-1.5 text-slate-500">{{ supportMeta[tip.step.support]?.explain }}</p>
              <p v-if="tip.step.note" class="mt-1.5 rounded bg-amber-50 p-1.5 text-amber-800">{{ tip.step.note }}</p>
            </div>
          </div>
        </div>

        <!-- Code panes -->
        <div class="card mb-5">
          <div class="mb-3 flex flex-wrap items-center justify-between gap-3">
            <div class="inline-flex rounded-xl border border-slate-200 bg-slate-50 p-1">
              <button
                v-for="t in tabs" :key="t.id"
                class="rounded-lg px-3 py-1.5 text-sm font-bold transition"
                :class="tab === t.id ? 'bg-white text-blue-700 shadow-sm' : 'text-slate-500 hover:text-slate-700'"
                @click="tab = t.id"
              >{{ t.label }}</button>
              <span class="info ml-1 self-center" title="Annotated adds 'from scope' comment markers so you can see which file each line came from. Plain XML is what APIM executes; secrets stay as named-value references.">i</span>
            </div>
            <div class="flex items-center gap-2">
              <button class="btn btn-secondary gap-2" @click="copy">
                <ClipboardDocumentIcon class="h-4 w-4" /> {{ copied ? 'Copied' : 'Copy' }}
              </button>
              <button class="btn btn-primary gap-2" :disabled="validating" @click="validate">
                <ShieldCheckIcon class="h-4 w-4" /> {{ validating ? 'Validating…' : 'Validate effective policy' }}
              </button>
            </div>
          </div>
          <div class="overflow-hidden rounded-xl border border-slate-200" style="height: 520px">
            <MonacoEditor :key="tab" :model-value="codeText" language="xml" :readonly="true" class="!min-h-0" style="height: 520px" />
          </div>

          <div v-if="validation" class="mt-4">
            <div
              class="mb-2 inline-flex items-center gap-2 rounded-full border px-3 py-1 text-xs font-bold"
              :class="validation.isValid ? 'border-emerald-200 bg-emerald-50 text-emerald-700' : 'border-rose-200 bg-rose-50 text-rose-700'"
            >
              <CheckCircleIcon v-if="validation.isValid" class="h-4 w-4" />
              <XCircleIcon v-else class="h-4 w-4" />
              {{ validation.isValid ? 'Valid' : 'Invalid' }} · {{ validation.errors.length }} errors · {{ validation.warnings.length }} warnings
            </div>
            <ul class="space-y-1 text-sm">
              <li v-for="(e, i) in validation.errors" :key="'e' + i" class="flex gap-2 rounded-lg bg-rose-50 px-3 py-1.5 text-rose-700">
                <span class="font-mono text-xs font-bold">{{ e.line }}:{{ e.column }}</span> {{ e.message }}
              </li>
              <li v-for="(w, i) in validation.warnings" :key="'w' + i" class="flex gap-2 rounded-lg bg-amber-50 px-3 py-1.5 text-amber-800">
                <span class="font-mono text-xs font-bold">{{ w.line }}:{{ w.column }}</span> {{ w.message }}
              </li>
            </ul>
          </div>
          <div v-if="validationError" class="mt-3 text-sm text-rose-700">{{ validationError }}</div>
        </div>
      </template>
      <div v-else-if="loading" class="card text-sm text-slate-500">Resolving effective policy…</div>
    </template>
  </div>
</template>

<script setup lang="ts">
import PorterMark from '@/components/PorterMark.vue'
import { ref, computed, onMounted, onUnmounted, watch, nextTick } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import * as d3 from 'd3'
import {
  ArrowPathIcon,
  ChevronRightIcon,
  ClipboardDocumentIcon,
  ShieldCheckIcon,
  CheckCircleIcon,
  XCircleIcon,
  ExclamationTriangleIcon
} from '@heroicons/vue/24/outline'
import MonacoEditor from '../components/MonacoEditor.vue'
import {
  gatewayApi,
  supportMeta,
  type Workspace,
  type EffectivePolicyResult,
  type EffectivePolicyStep,
  type SupportLevel
} from '../services/gateway'

type ValidationResult = Awaited<ReturnType<typeof gatewayApi.validate>>
type ScopeKind = 'global' | 'product' | 'api' | 'operation' | 'other'

const route = useRoute()
const router = useRouter()

const workspace = ref<Workspace | null>(null)
const loadingWorkspace = ref(true)
const workspaceError = ref<string | null>(null)

const selectedApi = ref('')
const selectedOperation = ref('')
const selectedProduct = ref('none')

const result = ref<EffectivePolicyResult | null>(null)
const loading = ref(false)
const error = ref<string | null>(null)

const tabs = [
  { id: 'annotated', label: 'Annotated' },
  { id: 'plain', label: 'Plain XML' }
] as const
const tab = ref<'annotated' | 'plain'>('annotated')
const copied = ref(false)

const validation = ref<ValidationResult | null>(null)
const validating = ref(false)
const validationError = ref<string | null>(null)

const chartWrap = ref<HTMLDivElement | null>(null)
const svgEl = ref<SVGSVGElement | null>(null)
const tip = ref<{ x: number; y: number; step: EffectivePolicyStep } | null>(null)

const scopeKinds: ScopeKind[] = ['global', 'product', 'api', 'operation']
const SCOPE_COLORS: Record<ScopeKind, string> = {
  global: '#6f8277',
  product: '#7c5cd6',
  api: '#24935a',
  operation: '#d9702a',
  other: '#2f8fc4'
}
const SUPPORT_DOTS: Record<SupportLevel, string> = {
  Native: 'rgb(var(--e-600))',
  LocalState: 'rgb(var(--i-500))',
  Emulated: 'rgb(var(--a-500))',
  TraceOnly: 'rgb(var(--v-400))',
  Structural: 'rgb(var(--n-400))',
  Unsupported: 'rgb(var(--r-400))',
  Unknown: 'rgb(var(--r-500))'
}
const LANES = ['inbound', 'backend', 'outbound', 'on-error'] as const

function scopeColor(k: ScopeKind) { return SCOPE_COLORS[k] }
function supportDot(k: string) { return SUPPORT_DOTS[k as SupportLevel] ?? 'rgb(var(--n-400))' }

function scopeKind(scope: string | null | undefined): ScopeKind {
  if (!scope) return 'other'
  const s = scope.toLowerCase().trim()
  if (s.startsWith('global')) return 'global'
  if (s.startsWith('product')) return 'product'
  if (s.startsWith('api')) return 'api'
  if (s.startsWith('operation')) return 'operation'
  return 'other'
}
function isNoPolicy(s: string) { return /\(no policy\)/i.test(s) }
function chainLabel(s: string) { return s.replace(/\s*\(no policy\)\s*/i, '') }

const operations = computed(() => workspace.value?.apis.find(a => a.name === selectedApi.value)?.operations ?? [])
const productsForApi = computed(() => (workspace.value?.products ?? []).filter(p => p.apis.includes(selectedApi.value)))
const codeText = computed(() => (result.value ? (tab.value === 'annotated' ? result.value.annotated : result.value.xml) : ''))

function defaultProduct(apiName: string) {
  const p = (workspace.value?.products ?? []).find(pr => pr.apis.includes(apiName))
  return p ? p.name : 'none'
}

function onApiChange() {
  selectedOperation.value = operations.value[0]?.name ?? ''
  selectedProduct.value = defaultProduct(selectedApi.value)
  refresh()
}

let requestSeq = 0
async function refresh() {
  if (!selectedApi.value) return
  const seq = ++requestSeq
  loading.value = true
  error.value = null
  validation.value = null
  validationError.value = null
  router.replace({
    query: {
      api: selectedApi.value,
      ...(selectedOperation.value ? { operation: selectedOperation.value } : {}),
      product: selectedProduct.value
    }
  })
  try {
    const r = await gatewayApi.effectivePolicy(
      selectedApi.value,
      selectedOperation.value || undefined,
      selectedProduct.value === 'none' ? undefined : selectedProduct.value
    )
    if (seq !== requestSeq) return
    result.value = r
  } catch (e: any) {
    if (seq !== requestSeq) return
    result.value = null
    error.value = e?.response?.data?.error ?? e?.response?.data?.title ?? e?.message ?? String(e)
  } finally {
    if (seq === requestSeq) loading.value = false
  }
}

async function copy() {
  try {
    await navigator.clipboard.writeText(codeText.value)
    copied.value = true
    setTimeout(() => (copied.value = false), 1500)
  } catch { /* clipboard unavailable */ }
}

async function validate() {
  if (!result.value) return
  validating.value = true
  validationError.value = null
  try {
    validation.value = await gatewayApi.validate(result.value.xml)
  } catch (e: any) {
    validationError.value = e?.response?.data?.error ?? e?.message ?? String(e)
  } finally {
    validating.value = false
  }
}

// ---------- D3 policy flow ----------
function laneOf(section: string): (typeof LANES)[number] {
  const s = section.toLowerCase()
  if (s.startsWith('in')) return 'inbound'
  if (s.startsWith('back')) return 'backend'
  if (s.startsWith('out')) return 'outbound'
  return 'on-error'
}

function draw() {
  const svgNode = svgEl.value
  const wrap = chartWrap.value
  if (!svgNode || !wrap || !result.value) return
  const steps = result.value.steps
  const svg = d3.select(svgNode)
  svg.selectAll('*').remove()

  const width = Math.max(wrap.clientWidth, 880)
  const laneGap = 14
  const laneW = (width - laneGap * (LANES.length - 1)) / LANES.length
  const headerH = 34
  const rowH = 30
  const nodeH = 24
  const indent = 14

  const byLane = new Map<string, Array<{ step: EffectivePolicyStep; idx: number }>>()
  LANES.forEach(l => byLane.set(l, []))
  steps.forEach(st => byLane.get(laneOf(st.section))!.push({ step: st, idx: byLane.get(laneOf(st.section))!.length }))
  const maxRows = Math.max(1, ...LANES.map(l => byLane.get(l)!.length))
  const height = headerH + 10 + maxRows * rowH + 10

  svg.attr('width', width).attr('height', height).attr('viewBox', `0 0 ${width} ${height}`)

  const defs = svg.append('defs')
  defs.append('marker')
    .attr('id', 'ep-arrow').attr('viewBox', '0 0 10 10').attr('refX', 8).attr('refY', 5)
    .attr('markerWidth', 7).attr('markerHeight', 7).attr('orient', 'auto-start-reverse')
    .append('path').attr('d', 'M0,0 L10,5 L0,10 z').attr('fill', 'rgb(var(--n-200))')

  LANES.forEach((lane, li) => {
    const x0 = li * (laneW + laneGap)
    const g = svg.append('g').attr('transform', `translate(${x0},0)`)
    const items = byLane.get(lane)!
    g.append('rect')
      .attr('width', laneW).attr('height', height).attr('rx', 12)
      .attr('fill', lane === 'on-error' ? 'rgb(var(--r-50))' : 'rgb(var(--n-50))')
      .attr('stroke', lane === 'on-error' ? 'rgb(var(--r-200))' : 'rgb(var(--n-100))')
    g.append('text')
      .attr('x', 12).attr('y', 22)
      .attr('font-size', 11).attr('font-weight', 800).attr('letter-spacing', '0.12em')
      .attr('fill', lane === 'on-error' ? 'rgb(var(--r-500))' : 'rgb(var(--n-700))')
      .text(lane.toUpperCase())
    g.append('text')
      .attr('x', laneW - 12).attr('y', 22).attr('text-anchor', 'end')
      .attr('font-size', 11).attr('font-weight', 700).attr('fill', 'rgb(var(--n-500))')
      .text(`${items.length} step${items.length === 1 ? '' : 's'}`)

    if (!items.length) {
      g.append('text').attr('x', laneW / 2).attr('y', headerH + 28).attr('text-anchor', 'middle')
        .attr('font-size', 11).attr('font-style', 'italic').attr('fill', 'rgb(var(--n-400))').text('empty')
      return
    }

    if (li < LANES.length - 2) {
      svg.append('line')
        .attr('x1', x0 + laneW + 1).attr('y1', 17).attr('x2', x0 + laneW + laneGap - 1).attr('y2', 17)
        .attr('stroke', 'rgb(var(--n-200))').attr('stroke-width', 1.5).attr('marker-end', 'url(#ep-arrow)')
    }

    const node = g.selectAll<SVGGElement, { step: EffectivePolicyStep; idx: number }>('g.node')
      .data(items)
      .join('g')
      .attr('class', 'node')
      .attr('transform', d => `translate(${8 + Math.min(d.step.depth, 8) * indent},${headerH + 10 + d.idx * rowH})`)
      .style('cursor', 'default')

    const nodeW = (d: { step: EffectivePolicyStep }) => Math.max(60, laneW - 16 - Math.min(d.step.depth, 8) * indent)

    node.append('rect')
      .attr('width', nodeW).attr('height', nodeH).attr('rx', 6)
      .attr('fill', d => {
        const c = d3.color(scopeColor(scopeKind(d.step.scope)))!
        c.opacity = d.step.support === 'Structural' ? 0.06 : 0.13
        return c.formatRgb()
      })
      .attr('stroke', d => scopeColor(scopeKind(d.step.scope)))
      .attr('stroke-width', d => (d.step.fragment ? 1.5 : 1.2))
      .attr('stroke-dasharray', d => (d.step.fragment ? '4 3' : null))

    node.append('circle')
      .attr('cx', 11).attr('cy', nodeH / 2).attr('r', 4)
      .attr('fill', d => supportDot(d.step.support))

    node.append('text')
      .attr('x', 21).attr('y', nodeH / 2 + 4)
      .attr('font-size', 11.5).attr('font-weight', 700)
      .attr('font-family', 'ui-monospace, SFMono-Regular, Menlo, monospace')
      .attr('fill', 'rgb(var(--n-900))')
      .text(d => d.step.policy)
      .each(function (d) { fitText(this, nodeW(d) - 26 - (d.step.fragment ? 70 : 0)) })

    node.filter(d => !!d.step.fragment)
      .append('text')
      .attr('x', d => nodeW(d) - 6).attr('y', nodeH / 2 + 3.5).attr('text-anchor', 'end')
      .attr('font-size', 9.5).attr('font-weight', 600).attr('fill', 'rgb(var(--n-600))')
      .text(d => `fragment ${d.step.fragment}`)
      .each(function () { fitText(this, 68) })

    // Flag only steps that don't behave exactly like APIM locally (local state, emulated, trace-only, skipped)
    node.filter(d => !['Native', 'Structural'].includes(d.step.support))
      .append('text')
      .attr('x', d => nodeW(d) - (d.step.fragment ? 78 : 8)).attr('y', nodeH / 2 + 4).attr('text-anchor', 'end')
      .attr('font-size', 11).attr('font-weight', 800).attr('fill', 'rgb(var(--a-600))').text('!')

    node
      .on('mouseenter mousemove', (event: MouseEvent, d) => {
        const rect = wrap.getBoundingClientRect()
        let x = event.clientX - rect.left + wrap.scrollLeft + 14
        const y = event.clientY - rect.top + 14
        if (x > wrap.scrollLeft + wrap.clientWidth - 300) x -= 320
        tip.value = { x, y, step: d.step }
      })
      .on('mouseleave', () => { tip.value = null })
  })
}

function fitText(el: SVGTextElement, maxW: number) {
  const full = el.textContent ?? ''
  if (maxW <= 10) { el.textContent = ''; return }
  let t = full
  while (t.length > 1 && el.getComputedTextLength() > maxW) {
    t = t.slice(0, -1)
    el.textContent = t + '…'
  }
}

watch(result, async () => {
  tip.value = null
  await nextTick()
  draw()
})

let ro: ResizeObserver | null = null
watch(chartWrap, el => {
  ro?.disconnect()
  if (el) {
    ro = new ResizeObserver(() => draw())
    ro.observe(el)
  }
})

onMounted(async () => {
  try {
    workspace.value = await gatewayApi.workspace()
  } catch (e: any) {
    workspaceError.value = e?.message ?? String(e)
  } finally {
    loadingWorkspace.value = false
  }
  const ws = workspace.value
  if (!ws?.loaded || !ws.apis.length) return

  const qApi = typeof route.query.api === 'string' ? route.query.api : ''
  const qOp = typeof route.query.operation === 'string' ? route.query.operation : ''
  const qProd = typeof route.query.product === 'string' ? route.query.product : ''

  const api = ws.apis.find(a => a.name === qApi) ?? ws.apis[0]
  selectedApi.value = api.name
  if (api.name === qApi) {
    // API came from the query: honour an explicit operation, otherwise show the API-level policy
    selectedOperation.value = qOp && api.operations.some(o => o.name === qOp) ? qOp : ''
  } else {
    selectedOperation.value = api.operations[0]?.name ?? ''
  }
  selectedProduct.value = qProd && (qProd === 'none' || ws.products.some(p => p.name === qProd)) ? qProd : defaultProduct(api.name)
  await refresh()
})

onUnmounted(() => ro?.disconnect())
</script>

<style scoped>
.info {
  @apply ml-0.5 inline-flex h-3.5 w-3.5 cursor-help items-center justify-center rounded-full border border-slate-300 bg-white align-middle font-serif text-[9px] font-bold normal-case italic tracking-normal text-slate-500;
}
.stat {
  @apply rounded-2xl border border-blue-100/80 bg-white p-4 shadow-sm;
}
.stat-label {
  @apply flex items-center gap-1 text-[11px] font-extrabold uppercase tracking-wider text-slate-500;
}
.stat-value {
  @apply mt-1 text-3xl font-black tabular-nums;
}
.stat-list {
  @apply mt-1 break-words font-mono text-[11px] leading-snug text-slate-500;
}
</style>
