<template>
  <figure ref="box" class="load-chart">
    <figcaption class="flex flex-wrap items-center gap-x-4 gap-y-1 text-sm">
      <span class="font-bold text-slate-900">{{ title }}</span>
      <span v-if="kind === 'count' && anyFailed" class="flex gap-3 text-xs text-slate-600">
        <span class="flex items-center gap-1.5"><i class="key key--ok"></i>Passed</span>
        <span class="flex items-center gap-1.5"><i class="key key--bad"></i>Failed</span>
      </span>
    </figcaption>
    <svg
      :width="width" :height="H" role="img" tabindex="0" :aria-label="`${title}. ${readout || 'Use the arrow keys to read values.'}`"
      @pointermove="point" @pointerleave="at = -1" @blur="at = -1" @keydown.left.prevent="step(-1)" @keydown.right.prevent="step(1)"
    >
      <g v-for="t in ticks" :key="t">
        <line :x1="L" :x2="width - R" :y1="y(t)" :y2="y(t)" class="grid" />
        <text :x="L - 8" :y="y(t) + 4" text-anchor="end">{{ t.toLocaleString() }}</text>
      </g>
      <text v-for="b in xLabels" :key="b.i" :x="x(b.i)" :y="H - 4" text-anchor="middle">{{ b.text }}</text>
      <template v-if="kind === 'count'">
        <g v-for="(p, i) in points" :key="i" :class="{ dim: at >= 0 && at !== i }">
          <path v-if="p.passed" :d="bar(i, 0, p.passed, !p.failed)" class="ok" />
          <path v-if="p.failed" :d="bar(i, p.passed, p.passed + p.failed, true)" class="bad" />
        </g>
      </template>
      <template v-else>
        <path :d="line" class="line" />
        <line v-if="at >= 0" :x1="x(at)" :x2="x(at)" :y1="T" :y2="H - B" class="cross" />
        <circle v-if="at >= 0 && points[at].count" :cx="x(at)" :cy="y(points[at].averageMs)" r="5" class="dot" />
      </template>
    </svg>
    <div v-if="at >= 0" class="tip" :style="{ left: `${Math.min(Math.max(x(at), 80), width - 80)}px` }">{{ readout }}</div>
  </figure>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { formatMs, type LoadSecond } from '@/services/tester'

const props = defineProps<{ title: string; kind: 'count' | 'time'; timeline: LoadSecond[]; seconds: number }>()

const H = 190, L = 56, R = 12, T = 12, B = 24
const box = ref<HTMLElement>()
const width = ref(600)
const at = ref(-1)

let watcher: ResizeObserver | undefined
onMounted(() => { watcher = new ResizeObserver(([e]) => { width.value = Math.max(240, Math.floor(e.contentRect.width)) }); watcher.observe(box.value!) })
onBeforeUnmount(() => watcher?.disconnect())

// Long tests are grouped so there are at most 60 points; counts stay per second
const span = computed(() => [1, 2, 5, 10, 20].find(s => Math.max(props.seconds, props.timeline.length) / s <= 60) ?? 30)
const slots = computed(() => Math.ceil(Math.max(props.seconds, props.timeline.length) / span.value))
const points = computed(() => {
  const out: Array<{ from: number; to: number; count: number; passed: number; failed: number; averageMs: number }> = []
  for (let i = 0; i < props.timeline.length; i += span.value) {
    const part = props.timeline.slice(i, i + span.value)
    const passed = part.reduce((a, s) => a + s.passed, 0), failed = part.reduce((a, s) => a + s.failed, 0), count = passed + failed
    out.push({ from: i, to: i + part.length, count, passed: passed / part.length, failed: failed / part.length, averageMs: count ? part.reduce((a, s) => a + s.averageMs * (s.passed + s.failed), 0) / count : 0 })
  }
  return out
})
const anyFailed = computed(() => points.value.some(p => p.failed))

const top = computed(() => {
  const max = Math.max(1, ...points.value.map(p => props.kind === 'count' ? p.passed + p.failed : p.averageMs))
  const unit = 10 ** Math.floor(Math.log10(max / 3))
  const size = Math.max(1, [1, 2, 5, 10].map(m => m * unit).find(s => max / s <= 4)!)
  return { size, max: Math.ceil(max / size) * size }
})
const ticks = computed(() => Array.from({ length: Math.round(top.value.max / top.value.size) + 1 }, (_, i) => i * top.value.size))
const slot = computed(() => (width.value - L - R) / slots.value)
const x = (i: number) => L + slot.value * (i + 0.5)
const y = (v: number) => H - B - v / top.value.max * (H - B - T)
const xLabels = computed(() => {
  const every = Math.ceil(slots.value / Math.max(2, Math.floor((width.value - L - R) / 70)))
  return Array.from({ length: Math.ceil(slots.value / every) }, (_, k) => ({ i: k * every, text: `${k * every * span.value} s` }))
})

function bar(i: number, from: number, to: number, end: boolean): string {
  const w = Math.max(1, Math.min(24, slot.value - 2)), left = x(i) - w / 2
  // 2px of background between passed and failed
  const bottom = y(from) - (from ? 2 : 0), height = Math.max(1, bottom - y(to))
  const r = end ? Math.min(4, w / 2, height) : 0
  return `M${left},${bottom}v${-(height - r)}q0,${-r} ${r},${-r}h${w - 2 * r}q${r},0 ${r},${r}v${height - r}z`
}

const line = computed(() => {
  let d = '', pen = false
  points.value.forEach((p, i) => {
    if (!p.count) { pen = false; return } // nothing finished: a gap, not zero
    d += `${pen ? 'L' : 'M'}${x(i)},${y(p.averageMs)}${pen ? '' : 'h.01'}`
    pen = true
  })
  return d
})

const rate = (n: number) => (Math.round(n * 10) / 10).toLocaleString()
const readout = computed(() => {
  const p = points.value[at.value]
  if (!p) return ''
  const time = p.to - p.from > 1 ? `${p.from}–${p.to} s` : `${p.from} s`
  if (props.kind === 'time') return p.count ? `${formatMs(p.averageMs)} at ${time}` : `Nothing finished at ${time}`
  return `${rate(p.passed)} passed${p.failed ? `, ${rate(p.failed)} failed` : ''} a second at ${time}`
})

function point(e: PointerEvent) {
  const i = Math.floor((e.offsetX - L) / slot.value)
  at.value = i >= 0 && i < points.value.length ? i : -1
}
function step(by: number) { at.value = Math.min(points.value.length - 1, Math.max(0, at.value + by)) }
</script>

<style scoped>
.load-chart { position: relative; min-width: 0; }
svg { display: block; margin-top: .5rem; max-width: 100%; border-radius: .5rem; }
text { fill: rgb(var(--n-500)); font-size: 12px; font-variant-numeric: tabular-nums; }
.grid { stroke: rgb(var(--n-200)); }
.load-chart { --ok: #3f9169; --bad: #c63618; }
[data-theme="dark"] .load-chart { --bad: #e8603f; }
.ok { fill: var(--ok); }
.bad { fill: var(--bad); }
.dim { opacity: .55; }
.line { fill: none; stroke: var(--ok); stroke-width: 2; stroke-linejoin: round; stroke-linecap: round; }
.cross { stroke: rgb(var(--n-400)); }
.dot { fill: var(--ok); stroke: rgb(var(--card)); stroke-width: 2; }
.key { width: 10px; height: 10px; border-radius: 3px; }
.key--ok { background: var(--ok); }
.key--bad { background: var(--bad); }
.tip { position: absolute; top: 1.6rem; transform: translateX(-50%); border-radius: .6rem; padding: .3rem .6rem; background: var(--solid); color: #fff; font-size: 12px; font-weight: 600; white-space: nowrap; pointer-events: none; }
</style>
