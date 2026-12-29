<template>
  <div class="fragment-map">
    <!-- Page header -->
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Dependency graph
        </div>
        <h1 class="page-title">Fragment Map</h1>
        <p class="page-says">Who includes which policy fragment — global, products, APIs, operations and other fragments. Spot unused and missing fragments before a PR.</p>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <span v-if="workspace?.loaded" class="inline-flex items-center gap-2 rounded-full border border-emerald-200 bg-emerald-50 px-3 py-1.5 text-xs font-bold text-emerald-700">
          <span class="h-1.5 w-1.5 rounded-full bg-emerald-500"></span> {{ workspace.name }}
        </span>
        <button class="btn btn-secondary gap-2" :disabled="loading" @click="load"><ArrowPathIcon class="h-4 w-4" :class="loading ? 'animate-spin' : ''" /> Refresh</button>
      </div>
    </div>

    <p v-if="error" class="mb-4 rounded-xl border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-700">{{ error }}</p>

    <div v-if="!loading && !workspace?.loaded" class="card flex flex-col items-center gap-4 py-14 text-center">
      <PorterMark class="porter-quiet" />
      <div>
        <h2 class="text-xl font-extrabold text-slate-900">No workspace loaded</h2>
        <p class="mt-1 max-w-md text-sm text-slate-500">Load an APIOps folder in the Local Gateway to map its policy fragments.</p>
      </div>
      <router-link to="/gateway" class="btn btn-primary gap-2"><ArrowRightIcon class="h-4 w-4" /> Open Local Gateway</router-link>
    </div>

    <template v-else-if="workspace?.loaded">
      <!-- Summary cards -->
      <div class="mb-5 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <div class="stat">
          <p class="stat-label">Fragments <span class="info" title="Fragments defined in the workspace plus any referenced by include-fragment but not defined.">i</span></p>
          <p class="stat-value text-slate-900">{{ usage.length }}</p>
          <p class="mt-1 text-xs text-slate-500">{{ totalLinks }} include{{ totalLinks === 1 ? '' : 's' }} across {{ consumerCount }} consumers</p>
        </div>
        <div class="stat">
          <p class="stat-label">Unused <span class="info" title="Defined but never included anywhere. Safe to delete, or a sign an include was removed by mistake.">i</span></p>
          <p class="stat-value" :class="unused.length ? 'text-slate-500' : 'text-emerald-600'">{{ unused.length }}</p>
          <div class="mt-1 flex flex-wrap gap-1">
            <button v-for="f in unused.slice(0, 6)" :key="f.fragment" class="chip border-dashed border-slate-300 text-slate-600" @click="selectFragment(f.fragment)">{{ f.fragment }}</button>
            <span v-if="unused.length > 6" class="text-[11px] text-slate-400">+{{ unused.length - 6 }}</span>
          </div>
        </div>
        <div class="stat" :class="missing.length ? '!border-rose-300 !bg-rose-50' : ''">
          <p class="stat-label">Missing <span class="info" title="Referenced by include-fragment but not present in the workspace. APIM rejects the publish of any policy that includes a missing fragment.">i</span></p>
          <p class="stat-value" :class="missing.length ? 'text-rose-600' : 'text-emerald-600'">{{ missing.length }}</p>
          <div class="mt-1 flex flex-wrap gap-1">
            <button v-for="f in missing" :key="f.fragment" class="chip border-rose-300 bg-white text-rose-700" @click="selectFragment(f.fragment)">{{ f.fragment }}</button>
          </div>
        </div>
        <div class="stat">
          <p class="stat-label">Most used <span class="info" title="Fragment with the most direct consumers. Changes here have the widest blast radius.">i</span></p>
          <template v-if="mostUsed">
            <button class="mt-1 block max-w-full truncate text-left font-mono text-lg font-extrabold text-blue-700 hover:underline" :title="mostUsed.fragment" @click="selectFragment(mostUsed.fragment)">{{ mostUsed.fragment }}</button>
            <p class="text-xs text-slate-500">used by {{ mostUsed.usedBy.length }} consumer{{ mostUsed.usedBy.length === 1 ? '' : 's' }}</p>
          </template>
          <p v-else class="stat-value text-slate-300">—</p>
        </div>
      </div>

      <div class="grid grid-cols-1 gap-5 xl:grid-cols-[minmax(0,1fr)_22rem]">
        <!-- Graph -->
        <div class="card !p-0 overflow-hidden">
          <div class="flex flex-wrap items-center gap-3 border-b border-slate-100 px-4 py-3">
            <div class="relative min-w-[14rem] flex-1">
              <MagnifyingGlassIcon class="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
              <input v-model="filter" class="input !py-2 pl-9" placeholder="Highlight by name (fragment, api, product, operation)…" />
            </div>
            <span v-if="filter" class="text-xs font-semibold text-slate-500">{{ matchCount }} match{{ matchCount === 1 ? '' : 'es' }}</span>
            <button class="btn btn-secondary !min-h-9 gap-1 !px-3 text-xs" @click="resetZoom"><ArrowsPointingOutIcon class="h-4 w-4" /> Fit</button>
            <span class="info" title="Drag nodes to rearrange, scroll to zoom, drag the background to pan. Hover to highlight neighbours; click a fragment for details. Arrows point from consumer to fragment.">i</span>
          </div>
          <div ref="graphWrap" class="relative h-[640px] w-full bg-white">
            <svg ref="svgEl" class="h-full w-full"></svg>
            <div v-if="tooltip" class="pointer-events-none absolute z-20 max-w-xs rounded-lg border border-slate-200 bg-white px-3 py-2 text-xs shadow-lg"
              :style="{ left: tooltip.x + 'px', top: tooltip.y + 'px' }">
              <p class="font-mono font-bold text-slate-900">{{ tooltip.title }}</p>
              <p v-for="(l, i) in tooltip.lines" :key="i" class="text-slate-500">{{ l }}</p>
            </div>
            <div v-if="!usage.length && !loading" class="absolute inset-0 flex items-center justify-center text-sm text-slate-400">No policy fragments in this workspace.</div>
            <!-- Legend -->
            <div class="absolute bottom-3 left-3 rounded-xl border border-slate-200 bg-white/95 px-3 py-2 text-[11px] text-slate-600 shadow-sm">
              <p class="mb-1 font-extrabold uppercase tracking-wider text-slate-400">Legend</p>
              <div class="grid grid-cols-2 gap-x-4 gap-y-1">
                <span class="flex items-center gap-1.5"><svg width="12" height="12"><circle cx="6" cy="6" r="5" fill="rgb(var(--g-500))" /></svg>Fragment</span>
                <span class="flex items-center gap-1.5"><svg width="12" height="12"><circle cx="6" cy="6" r="5" fill="rgb(var(--r-400))" /></svg>Missing fragment</span>
                <span class="flex items-center gap-1.5"><svg width="12" height="12"><circle cx="6" cy="6" r="4.5" fill="rgb(var(--n-50))" stroke="rgb(var(--n-400))" stroke-dasharray="2 2" /></svg>Unused fragment</span>
                <span v-for="k in consumerKinds" :key="k" class="flex items-center gap-1.5"><svg width="12" height="12"><rect x="1" y="1" width="10" height="10" rx="2" :fill="KIND_COLORS[k]" /></svg>{{ KIND_LABELS[k] }}</span>
              </div>
              <p class="mt-1 text-slate-400">Circle size = number of consumers</p>
            </div>
          </div>
        </div>

        <!-- Side panel -->
        <div class="space-y-5">
          <div v-if="selectedUsage" class="card">
            <div class="mb-3 flex items-start justify-between gap-2">
              <div class="min-w-0">
                <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Fragment</p>
                <h3 class="mt-0.5 break-all font-mono text-lg font-extrabold text-slate-900">{{ selectedUsage.fragment }}</h3>
              </div>
              <button class="text-slate-400 hover:text-slate-700" @click="selected = null"><XMarkIcon class="h-5 w-5" /></button>
            </div>
            <div class="mb-3 flex flex-wrap gap-1.5">
              <span v-if="!selectedUsage.exists" class="chip border-rose-300 bg-rose-50 text-rose-700">missing — not in workspace</span>
              <span v-if="!selectedUsage.usedBy.length" class="chip border-dashed border-slate-300 text-slate-500">unused</span>
              <span class="chip border-blue-200 bg-blue-50 text-blue-700">{{ selectedUsage.usedBy.length }} consumer{{ selectedUsage.usedBy.length === 1 ? '' : 's' }}</span>
            </div>
            <p v-if="selectedDescription" class="mb-3 text-sm text-slate-600">{{ selectedDescription }}</p>

            <p class="mb-1 text-xs font-extrabold uppercase tracking-wider text-slate-500">Used by</p>
            <div v-if="selectedUsage.usedBy.length" class="mb-4 max-h-72 space-y-1 overflow-y-auto">
              <div v-for="c in selectedConsumers" :key="c.raw" class="flex items-center gap-2 rounded-lg border border-slate-100 px-2 py-1.5 text-xs">
                <span class="h-2.5 w-2.5 flex-none rounded-sm" :style="{ background: KIND_COLORS[c.kind] }"></span>
                <span class="rounded bg-slate-100 px-1.5 py-0.5 text-xs font-bold uppercase text-slate-500">{{ c.kind }}</span>
                <span class="min-w-0 flex-1 truncate font-mono text-slate-700" :title="c.raw">{{ c.label }}</span>
                <button v-if="c.kind === 'operation' && c.api && c.operation" class="flex-none rounded-md border border-blue-200 bg-blue-50 px-1.5 py-0.5 text-[11px] font-bold text-blue-700 hover:bg-blue-600 hover:text-white"
                  title="Open the effective policy for this operation" @click="openEffective(c.api, c.operation)">
                  effective ↗
                </button>
                <button v-else-if="c.kind === 'fragment'" class="flex-none text-[11px] font-bold text-blue-600 hover:underline" @click="selectFragment(c.label)">open</button>
              </div>
            </div>
            <p v-else class="mb-4 text-xs text-slate-400">Nothing includes this fragment.</p>

            <p class="mb-1 text-xs font-extrabold uppercase tracking-wider text-slate-500">Includes</p>
            <div v-if="selectedUsage.includes.length" class="flex flex-wrap gap-1">
              <button v-for="f in selectedUsage.includes" :key="f" class="chip font-mono" :class="usageByName.get(f)?.exists === false ? 'border-rose-300 bg-rose-50 text-rose-700' : 'border-blue-200 bg-white text-blue-700'" @click="selectFragment(f)">{{ f }}</button>
            </div>
            <p v-else class="text-xs text-slate-400">No nested fragments.</p>
          </div>

          <div class="card">
            <p class="mb-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
              All fragments <span class="info" title="Sorted by number of consumers. Click to select it in the graph.">i</span>
            </p>
            <div class="max-h-[26rem] space-y-0.5 overflow-y-auto">
              <button v-for="f in sortedUsage" :key="f.fragment" class="flex w-full items-center gap-2 rounded-lg px-2 py-1 text-left text-xs hover:bg-blue-50"
                :class="selected === f.fragment ? 'bg-blue-50' : ''" @click="selectFragment(f.fragment)">
                <span class="h-2.5 w-2.5 flex-none rounded-full" :class="!f.exists ? 'bg-rose-500' : f.usedBy.length ? 'bg-blue-600' : 'border border-dashed border-slate-400 bg-slate-100'"></span>
                <span class="min-w-0 flex-1 truncate font-mono" :class="!f.exists ? 'text-rose-700' : 'text-slate-700'">{{ f.fragment }}</span>
                <span class="h-1.5 rounded-full bg-blue-200" :style="{ width: Math.max(2, (f.usedBy.length / maxUses) * 60) + 'px' }"></span>
                <span class="w-6 text-right font-mono font-bold text-slate-500">{{ f.usedBy.length }}</span>
              </button>
            </div>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>

<script setup lang="ts">
import PorterMark from '@/components/PorterMark.vue'
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import * as d3 from 'd3'
import { ArrowPathIcon, ArrowRightIcon, ArrowsPointingOutIcon, MagnifyingGlassIcon, XMarkIcon } from '@heroicons/vue/24/outline'
import { gatewayApi, type FragmentUsage, type Workspace } from '../services/gateway'

type ConsumerKind = 'global' | 'product' | 'api' | 'operation' | 'fragment' | 'other'
const KIND_COLORS: Record<ConsumerKind, string> = {
  global: 'rgb(var(--n-800))', product: 'rgb(var(--v-500))', api: 'rgb(var(--i-500))', operation: 'rgb(var(--a-500))', fragment: 'rgb(var(--g-500))', other: 'rgb(var(--n-400))'
}
const KIND_LABELS: Record<ConsumerKind, string> = {
  global: 'Global', product: 'Product', api: 'API', operation: 'Operation', fragment: 'Fragment', other: 'Other'
}

interface Consumer { raw: string; kind: ConsumerKind; label: string; api?: string; operation?: string }
function parseConsumer(raw: string): Consumer {
  if (raw === 'global') return { raw, kind: 'global', label: 'global' }
  const idx = raw.indexOf(':')
  if (idx < 0) return { raw, kind: 'other', label: raw }
  const prefix = raw.slice(0, idx), rest = raw.slice(idx + 1)
  if (prefix === 'operation') {
    const slash = rest.indexOf('/')
    return { raw, kind: 'operation', label: rest, api: slash >= 0 ? rest.slice(0, slash) : rest, operation: slash >= 0 ? rest.slice(slash + 1) : undefined }
  }
  if (prefix === 'product' || prefix === 'api' || prefix === 'fragment' || prefix === 'global') return { raw, kind: prefix as ConsumerKind, label: rest || prefix }
  return { raw, kind: 'other', label: raw }
}

interface GNode extends d3.SimulationNodeDatum {
  id: string
  label: string
  type: 'fragment' | 'consumer'
  kind: ConsumerKind
  r: number
  exists: boolean
  uses: number
  consumer?: Consumer
}
interface GLink extends d3.SimulationLinkDatum<GNode> { source: string | GNode; target: string | GNode }

const router = useRouter()
const workspace = ref<Workspace | null>(null)
const usage = ref<FragmentUsage[]>([])
const loading = ref(true)
const error = ref('')
const filter = ref('')
const selected = ref<string | null>(null)
const tooltip = ref<{ x: number; y: number; title: string; lines: string[] } | null>(null)
const graphWrap = ref<HTMLDivElement | null>(null)
const svgEl = ref<SVGSVGElement | null>(null)

const usageByName = computed(() => new Map(usage.value.map(u => [u.fragment, u])))
const unused = computed(() => usage.value.filter(u => u.exists && !u.usedBy.length))
const missing = computed(() => usage.value.filter(u => !u.exists))
const sortedUsage = computed(() => [...usage.value].sort((a, b) => b.usedBy.length - a.usedBy.length || a.fragment.localeCompare(b.fragment)))
const mostUsed = computed(() => sortedUsage.value[0]?.usedBy.length ? sortedUsage.value[0] : null)
const maxUses = computed(() => Math.max(1, ...usage.value.map(u => u.usedBy.length)))
const totalLinks = computed(() => usage.value.reduce((s, u) => s + u.usedBy.length, 0))
const consumerCount = computed(() => new Set(usage.value.flatMap(u => u.usedBy)).size)
const consumerKinds = computed<ConsumerKind[]>(() => {
  const s = new Set<ConsumerKind>(usage.value.flatMap(u => u.usedBy.map(c => parseConsumer(c).kind)).filter(k => k !== 'fragment'))
  return (['global', 'product', 'api', 'operation', 'other'] as ConsumerKind[]).filter(k => s.has(k))
})
const selectedUsage = computed(() => (selected.value ? usageByName.value.get(selected.value) ?? null : null))
const selectedConsumers = computed(() => (selectedUsage.value?.usedBy ?? []).map(parseConsumer)
  .sort((a, b) => a.kind.localeCompare(b.kind) || a.label.localeCompare(b.label)))
const selectedDescription = computed(() => workspace.value?.fragments.find(f => f.name === selected.value)?.description ?? '')

function selectFragment(name: string) { selected.value = name; applyHighlight() }
function openEffective(api: string, operation: string) { router.push({ path: '/effective-policy', query: { api, operation } }) }

// ---------------------------------------------------------------- graph model
function buildGraph(): { nodes: GNode[]; links: GLink[] } {
  const nodes = new Map<string, GNode>()
  const links: GLink[] = []
  const fragId = (n: string) => `f:${n}`
  const radius = (uses: number) => 7 + Math.sqrt(uses) * 4.5
  const ensureFragment = (name: string) => {
    const id = fragId(name)
    if (!nodes.has(id)) {
      const u = usageByName.value.get(name)
      nodes.set(id, { id, label: name, type: 'fragment', kind: 'fragment', exists: u?.exists ?? false, uses: u?.usedBy.length ?? 0, r: radius(u?.usedBy.length ?? 0) })
    }
    return id
  }
  usage.value.forEach(u => ensureFragment(u.fragment))
  const seen = new Set<string>()
  const addLink = (s: string, t: string) => {
    const k = `${s}->${t}`
    if (s === t || seen.has(k)) return
    seen.add(k); links.push({ source: s, target: t })
  }
  for (const u of usage.value) {
    const t = fragId(u.fragment)
    for (const raw of u.usedBy) {
      const c = parseConsumer(raw)
      if (c.kind === 'fragment') { addLink(ensureFragment(c.label), t); continue }
      const id = `c:${raw}`
      if (!nodes.has(id)) nodes.set(id, { id, label: c.label, type: 'consumer', kind: c.kind, exists: true, uses: 0, r: c.kind === 'global' ? 10 : 6, consumer: c })
      addLink(id, t)
    }
    for (const inc of u.includes) addLink(t, ensureFragment(inc))
  }
  return { nodes: [...nodes.values()], links }
}

// ---------------------------------------------------------------- D3
let simulation: d3.Simulation<GNode, GLink> | null = null
let zoomBehavior: d3.ZoomBehavior<SVGSVGElement, unknown> | null = null
let resizeObserver: ResizeObserver | null = null
let nodeSel: d3.Selection<SVGGElement, GNode, SVGGElement, unknown> | null = null
let linkSel: d3.Selection<SVGLineElement, GLink, SVGGElement, unknown> | null = null
let adjacency = new Map<string, Set<string>>()
let hovered: string | null = null
let width = 800
const height = 640

const linkId = (e: string | GNode) => (typeof e === 'string' ? e : e.id)
const matchCount = computed(() => {
  const q = filter.value.trim().toLowerCase()
  if (!q) return 0
  return buildNodeLabels().filter(l => l.includes(q)).length
})
function buildNodeLabels() {
  const labels = new Set<string>()
  for (const u of usage.value) { labels.add(u.fragment.toLowerCase()); u.usedBy.forEach(c => { const p = parseConsumer(c); if (p.kind !== 'fragment') labels.add(c.toLowerCase()) }) }
  return [...labels]
}

function nodeFill(d: GNode) {
  if (d.type === 'consumer') return KIND_COLORS[d.kind]
  if (!d.exists) return 'rgb(var(--r-400))'
  if (!d.uses) return 'rgb(var(--n-50))'
  return 'rgb(var(--g-500))'
}

function render() {
  const svgNode = svgEl.value
  if (!svgNode) return
  simulation?.stop()
  const svg = d3.select<SVGSVGElement, unknown>(svgNode)
  svg.selectAll('*').remove()
  tooltip.value = null
  if (!usage.value.length) return

  const { nodes, links } = buildGraph()
  adjacency = new Map()
  for (const n of nodes) adjacency.set(n.id, new Set([n.id]))
  for (const l of links) { adjacency.get(linkId(l.source))?.add(linkId(l.target)); adjacency.get(linkId(l.target))?.add(linkId(l.source)) }

  svg.attr('viewBox', `0 0 ${width} ${height}`)
  const defs = svg.append('defs')
  defs.append('marker').attr('id', 'fm-arrow').attr('viewBox', '0 -4 8 8').attr('refX', 8).attr('refY', 0)
    .attr('markerWidth', 6).attr('markerHeight', 6).attr('orient', 'auto')
    .append('path').attr('d', 'M0,-4L8,0L0,4').attr('fill', 'rgb(var(--n-400))')

  const root = svg.append('g')
  zoomBehavior = d3.zoom<SVGSVGElement, unknown>().scaleExtent([0.2, 4]).on('zoom', ev => root.attr('transform', ev.transform.toString()))
  svg.call(zoomBehavior).on('dblclick.zoom', null)
  svg.on('click', (ev: MouseEvent) => { if (ev.target === svgNode) { selected.value = null; applyHighlight() } })

  linkSel = root.append('g').attr('class', 'links').selectAll<SVGLineElement, GLink>('line').data(links).enter().append('line')
    .attr('stroke', 'rgb(var(--n-200))').attr('stroke-width', 1.3).attr('marker-end', 'url(#fm-arrow)')

  nodeSel = root.append('g').attr('class', 'nodes').selectAll<SVGGElement, GNode>('g').data(nodes, d => d.id).enter().append('g')
    .style('cursor', 'pointer')

  nodeSel.filter(d => d.type === 'fragment').append('circle')
    .attr('r', d => d.r).attr('fill', nodeFill)
    .attr('stroke', d => (!d.exists ? 'rgb(var(--r-700))' : !d.uses ? 'rgb(var(--n-400))' : 'rgb(var(--g-700))'))
    .attr('stroke-width', 1.5).attr('stroke-dasharray', d => (d.exists && !d.uses ? '3 2' : null))
  nodeSel.filter(d => d.type === 'consumer').append('rect')
    .attr('x', d => -d.r).attr('y', d => -d.r).attr('width', d => d.r * 2).attr('height', d => d.r * 2).attr('rx', 2.5)
    .attr('fill', nodeFill).attr('stroke', 'rgb(var(--card))').attr('stroke-width', 1)
  nodeSel.append('text')
    .attr('x', d => d.r + 4).attr('dy', '0.35em')
    .style('font', d => (d.type === 'fragment' ? '600 11px ui-monospace, monospace' : '10px ui-monospace, monospace'))
    .attr('fill', d => (d.type === 'fragment' ? (!d.exists ? 'rgb(var(--r-600))' : 'rgb(var(--n-900))') : 'rgb(var(--n-600))'))
    .attr('paint-order', 'stroke').attr('stroke', 'rgb(var(--card))').attr('stroke-width', 3)
    .text(d => (d.label.length > 32 ? d.label.slice(0, 31) + '…' : d.label))

  nodeSel
    .on('mouseenter', (ev: MouseEvent, d) => {
      hovered = d.id
      applyHighlight()
      const rect = graphWrap.value?.getBoundingClientRect()
      const lines: string[] = []
      if (d.type === 'fragment') {
        const u = usageByName.value.get(d.label)
        if (!d.exists) lines.push('Referenced but MISSING from the workspace')
        lines.push(`used by ${u?.usedBy.length ?? 0} consumer(s)`)
        if (u?.includes.length) lines.push(`includes: ${u.includes.join(', ')}`)
        lines.push('click for details')
      } else {
        lines.push(KIND_LABELS[d.kind])
        const n = (adjacency.get(d.id)?.size ?? 1) - 1
        lines.push(`includes ${n} fragment(s)`)
      }
      tooltip.value = { x: ev.clientX - (rect?.left ?? 0) + 14, y: ev.clientY - (rect?.top ?? 0) + 10, title: d.type === 'consumer' ? d.consumer?.raw ?? d.label : d.label, lines }
    })
    .on('mousemove', (ev: MouseEvent) => {
      const rect = graphWrap.value?.getBoundingClientRect()
      if (tooltip.value) tooltip.value = { ...tooltip.value, x: ev.clientX - (rect?.left ?? 0) + 14, y: ev.clientY - (rect?.top ?? 0) + 10 }
    })
    .on('mouseleave', () => { hovered = null; tooltip.value = null; applyHighlight() })
    .on('click', (ev: MouseEvent, d) => {
      ev.stopPropagation()
      if (d.type === 'fragment') selectFragment(d.label)
      else if (d.kind === 'operation' && d.consumer?.api && d.consumer.operation) openEffective(d.consumer.api, d.consumer.operation)
    })
    .call(d3.drag<SVGGElement, GNode>()
      .on('start', (ev, d) => { if (!ev.active) simulation?.alphaTarget(0.3).restart(); d.fx = d.x; d.fy = d.y })
      .on('drag', (ev, d) => { d.fx = ev.x; d.fy = ev.y })
      .on('end', (ev, d) => { if (!ev.active) simulation?.alphaTarget(0); d.fx = null; d.fy = null }))

  simulation = d3.forceSimulation<GNode, GLink>(nodes)
    .force('link', d3.forceLink<GNode, GLink>(links).id(d => d.id).distance(l => 40 + (l.target as GNode).r * 2).strength(0.6))
    .force('charge', d3.forceManyBody<GNode>().strength(d => (d.type === 'fragment' ? -260 : -90)))
    .force('collide', d3.forceCollide<GNode>().radius(d => d.r + 6))
    .force('x', d3.forceX(width / 2).strength(0.05))
    .force('y', d3.forceY(height / 2).strength(0.07))
    .on('tick', () => {
      linkSel?.each(function (l) {
        const s = l.source as GNode, t = l.target as GNode
        const dx = (t.x ?? 0) - (s.x ?? 0), dy = (t.y ?? 0) - (s.y ?? 0)
        const dist = Math.sqrt(dx * dx + dy * dy) || 1
        d3.select(this)
          .attr('x1', s.x ?? 0).attr('y1', s.y ?? 0)
          .attr('x2', (t.x ?? 0) - (dx / dist) * (t.r + 2)).attr('y2', (t.y ?? 0) - (dy / dist) * (t.r + 2))
      })
      nodeSel?.attr('transform', d => `translate(${d.x ?? 0},${d.y ?? 0})`)
    })
  applyHighlight()
}

function applyHighlight() {
  if (!nodeSel || !linkSel) return
  const q = filter.value.trim().toLowerCase()
  const focus = hovered ?? (selected.value ? `f:${selected.value}` : null)
  const neigh = focus ? adjacency.get(focus) ?? new Set<string>([focus]) : null
  const matches = (d: GNode) => !q || d.label.toLowerCase().includes(q) || (d.consumer?.raw.toLowerCase().includes(q) ?? false)
  nodeSel.attr('opacity', d => {
    if (neigh) return neigh.has(d.id) ? 1 : 0.12
    return matches(d) ? 1 : 0.15
  })
  nodeSel.select<SVGCircleElement>('circle')
    .attr('stroke-width', d => (selected.value && d.id === `f:${selected.value}` ? 4 : q && matches(d) ? 3 : 1.5))
    .attr('stroke', d => (selected.value && d.id === `f:${selected.value}` ? 'rgb(var(--o-500))' : q && matches(d) ? 'rgb(var(--o-500))' : !d.exists ? 'rgb(var(--r-700))' : !d.uses ? 'rgb(var(--n-400))' : 'rgb(var(--g-700))'))
  linkSel
    .attr('opacity', l => {
      const s = linkId(l.source), t = linkId(l.target)
      if (focus) return s === focus || t === focus ? 1 : 0.06
      return q ? 0.25 : 0.8
    })
    .attr('stroke', l => (focus && (linkId(l.source) === focus || linkId(l.target) === focus) ? 'rgb(var(--o-500))' : 'rgb(var(--n-200))'))
}

function resetZoom() {
  if (svgEl.value && zoomBehavior) d3.select<SVGSVGElement, unknown>(svgEl.value).transition().duration(400).call(zoomBehavior.transform, d3.zoomIdentity)
}

watch(filter, applyHighlight)
watch(selected, applyHighlight)

async function load() {
  loading.value = true
  error.value = ''
  try {
    const [ws, fu] = await Promise.all([gatewayApi.workspace(), gatewayApi.fragmentUsage().catch(() => [] as FragmentUsage[])])
    workspace.value = ws
    usage.value = fu
    if (selected.value && !fu.some(f => f.fragment === selected.value)) selected.value = null
  } catch (e) {
    const err = e as { response?: { data?: { error?: string } }; message?: string }
    error.value = err.response?.data?.error ?? err.message ?? 'Failed to load fragment usage'
  } finally {
    loading.value = false
  }
  await nextTick()
  attachObserver()
  render()
}

function attachObserver() {
  if (!graphWrap.value || resizeObserver) return
  width = graphWrap.value.clientWidth || width
  let t: number | undefined
  resizeObserver = new ResizeObserver(entries => {
    const w = Math.round(entries[0]?.contentRect.width ?? width)
    if (w && Math.abs(w - width) > 4) {
      width = w
      window.clearTimeout(t)
      t = window.setTimeout(render, 150)
    }
  })
  resizeObserver.observe(graphWrap.value)
}

onMounted(load)
onBeforeUnmount(() => { simulation?.stop(); resizeObserver?.disconnect() })
</script>

<style scoped>
.info {
  @apply inline-flex h-4 w-4 flex-none cursor-help items-center justify-center rounded-full border border-slate-300 bg-white align-middle font-serif text-[10px] font-bold italic normal-case tracking-normal text-slate-500;
}
.stat {
  @apply rounded-2xl border border-slate-200 bg-white px-4 py-3 shadow-sm;
}
.stat-label {
  @apply flex items-center gap-1 text-[10px] font-extrabold uppercase tracking-[0.18em] text-slate-400;
}
.stat-value {
  @apply mt-1 text-3xl font-extrabold leading-none;
}
.chip {
  @apply inline-flex items-center rounded-md border px-1.5 py-0.5 text-[11px] font-semibold;
}
</style>
