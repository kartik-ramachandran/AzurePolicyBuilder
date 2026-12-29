<template>
  <div class="stage" :style="{ height: height + 'px' }" aria-hidden="true"><canvas ref="canvas"></canvas></div>
</template>

<script setup lang="ts">
// The deep green backdrop behind the top of every page: drifting light and a ribbon of
// fine lines, drawn on the graphics card. Without WebGL the CSS gradient under it shows.
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { painter } from '@/services/painter'

const route = useRoute()
const canvas = ref<HTMLCanvasElement | null>(null)
const height = ref(320)

const PROGRAM = `
    precision highp float;
    uniform vec2 R, M;        // its size; where the pointer is
    uniform float T, E, H, W; // time; how lively; how far down the stage goes; how warm
    float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
    float noise(vec2 p) {
      vec2 i = floor(p), f = fract(p);
      f = f * f * (3. - 2. * f);
      return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
    }
    void main() {
      vec2 px = vec2(gl_FragCoord.x, R.y - gl_FragCoord.y);
      float x = px.x / R.x, y = px.y / (R.y * H), wide = R.x / (R.y * H);
      vec3 c = mix(vec3(.018, .058, .042), vec3(.030, .135, .094), clamp(x * .85 + (1. - y) * .25, 0., 1.));

      // Light, drifting.
      vec2 q = vec2(x * wide, y) * .95 + vec2(T * .025, T * .018);
      float n = noise(q + 1.5 * noise(q * 1.6 - T * .04));
      c += vec3(.016, .125, .088) * smoothstep(.42, 1., n) * (.25 + x);
      vec3 sun = mix(vec3(.17, .34, .11), vec3(.50, .20, .10), W);
      c += sun * exp(-2.5 * length(vec2((x - .83) * wide * .6, y - .30))) * .62;
      c += vec3(.10, .20, .05) * exp(-3.4 * length(vec2((x - M.x) * wide, (px.y / R.y - M.y) / H))) * .55;

      // The sound of it: many fine lines, moving together.
      float edge = smoothstep(.12, .72, x);
      float lift = .25 + .75 * sin(clamp(x * 1.05, 0., 1.) * 3.1416);
      vec3 silk = vec3(0.);
      for (int i = 0; i < 20; i++) {
        float k = float(i) / 19.;
        float at = .76 + (k - .5) * .12 - .10 * x
          + sin(x * 4.4 + T * .34 + k * 2.1) * (.085 + .03 * E) * lift
          + sin(x * 9.5 - T * .52 - k * 2.7) * (.030 + .045 * E) * lift
          + sin(x * 30. + T * 2.6 + k * 5.) * .018 * E * lift;
        float off = abs(y - at) * R.y * H;
        float line = smoothstep(1.7, 0., off) * .55 + exp(-off * .11) * .035;
        vec3 tint = mix(vec3(.12, .78, .52), mix(vec3(.82, 1., .30), vec3(1., .55, .32), W), k);
        silk += tint * line * (.10 + .75 * k * k);
      }
      c += silk * edge * (.62 + .38 * E);
      c *= 1. - .30 * smoothstep(.75, 1.25, y);
      c += (hash(gl_FragCoord.xy + fract(T)) - .5) * .014;
      gl_FragColor = vec4(c, 1.);
    }`

// ---- how far down it goes: a little past the page's own heading
const ENDS = '.page-hero, .stage-tabs, .library-hero, .review-page__header, .welcome-copy, .contract-card, .builder-hero'
let watcher: ResizeObserver | null = null
let changes: MutationObserver | null = null
let queued = 0
function measure() {
  queued = 0
  const ends = [...document.querySelectorAll<HTMLElement>(ENDS)].filter(e => e.offsetParent).map(e => e.getBoundingClientRect().bottom + scrollY)
  if (ends.length) height.value = Math.round(Math.max(200, ...ends) + (document.querySelector('.welcome-copy') ? 40 : 64))
}
const measureSoon = () => { if (!queued) queued = requestAnimationFrame(measure) }

// ---- drawing
let stop = () => {}
function paint(el: HTMLCanvasElement) {
  const back = painter(el, PROGRAM, ['R', 'M', 'T', 'E', 'H', 'W'])
  if (!back) return

  const still = matchMedia('(prefers-reduced-motion: reduce)')
  const pointer = [0.8, 0.3], eased = [0.8, 0.3]
  let lively = 1, frame = 0, last = 0
  const onMove = (e: PointerEvent) => {
    const r = el.getBoundingClientRect()
    pointer[0] = (e.clientX - r.left) / r.width
    pointer[1] = (e.clientY - r.top) / r.height
    if (e.clientY < r.top + height.value) lively = Math.min(1, lively + 0.02)
  }
  const draw = (now: number) => {
    if (!el.clientWidth || !el.clientHeight) return
    const size = back.size(1, 1400)
    eased[0] += (pointer[0] - eased[0]) * 0.06
    eased[1] += (pointer[1] - eased[1]) * 0.06
    lively += (0.15 - lively) * 0.012
    back.draw({ R: size, M: [eased[0], eased[1]], T: still.matches ? 12 : now / 1000, E: lively, H: Math.min(1, height.value / el.clientHeight), W: 0 })
  }
  const tick = (now: number) => {
    frame = requestAnimationFrame(tick)
    // 30 frames a second is plenty, and none while it is scrolled out of sight
    if (now - last < 32 || scrollY > height.value || (still.matches && last && el.width === el.clientWidth)) return
    last = now
    draw(now)
  }
  addEventListener('pointermove', onMove, { passive: true })
  frame = requestAnimationFrame(tick)
  stop = () => { cancelAnimationFrame(frame); removeEventListener('pointermove', onMove) }
}

onMounted(() => {
  const main = document.querySelector('.app-content')
  if (main) {
    watcher = new ResizeObserver(measureSoon)
    watcher.observe(main)
    changes = new MutationObserver(measureSoon)
    changes.observe(main, { childList: true, subtree: true })
  }
  measure()
  if (canvas.value) paint(canvas.value)
  document.fonts?.ready.then(measureSoon)
})
watch(() => route.path, () => nextTick(measureSoon))
onBeforeUnmount(() => { stop(); watcher?.disconnect(); changes?.disconnect(); cancelAnimationFrame(queued) })
</script>
