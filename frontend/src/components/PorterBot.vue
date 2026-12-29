<template>
  <span class="porter" :class="{ 'porter--flat': flat }" @click="greet">
    <canvas v-show="!flat" ref="canvas" aria-hidden="true"></canvas>
    <PorterMark v-if="flat" />
  </span>
</template>

<script setup lang="ts">
// Porter in 3D: a ceramic head, a glass face, curly braces for ears and a doorman's cap,
// worked out from scratch for every pixel (there is no model or picture of him anywhere).
import { onBeforeUnmount, onMounted, ref } from 'vue'
import PorterMark from '@/components/PorterMark.vue'
import { painter } from '@/services/painter'
import { porterMood, portersOut } from '@/services/porter'

const props = defineProps<{ large?: boolean }>()
const canvas = ref<HTMLCanvasElement | null>(null)
const flat = ref(false)

const PROGRAM = `
    precision highp float;
    uniform vec2 R, L;              // its size; where he is looking
    uniform float T, B, J, S, O;    // time; blinking; happy; busy; worried
    const vec3 LIME = vec3(.60, 1., .075);

    mat2 turn(float a) { float c = cos(a), s = sin(a); return mat2(c, -s, s, c); }
    float box(vec3 p, vec3 b, float r) { vec3 q = abs(p) - b + r; return length(max(q, 0.)) + min(max(q.x, max(q.y, q.z)), 0.) - r; }
    float box2(vec2 p, vec2 b, float r) { vec2 q = abs(p) - b + r; return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - r; }

    float rod(vec3 p, vec2 a, vec2 b) { vec2 q = p.xy - a, l = b - a; return length(vec3(q - l * clamp(dot(q, l) / dot(l, l), 0., 1.), p.z)); }
    float meld(float a, float b, float k) { float h = max(k - abs(a - b), 0.) / k; return min(a, b) - h * h * k * .25; }
    float drum(vec3 p, float r, float tall, float soft) { vec2 q = abs(vec2(length(p.xz), p.y)) - vec2(r, tall) + soft; return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - soft; }

    // Into his own space, where he faces forwards.
    vec3 own(vec3 p) {
      p.y -= sin(T * 1.25) * .030 - .20 + J * .10 * abs(sin(T * 6.));
      p.xy *= turn(.05 + sin(T * .8) * .025 - L.x * .06);
      p.xz *= turn(L.x * .50);
      p.yz *= turn(L.y * .34);
      return p;
    }
    // Where his face is, on the front of his head.
    float face(vec2 p) { return box2(p - vec2(0., -.015), vec2(.565, .430), .30); }
    // How far it is to him, and to which part.
    vec2 him(vec3 w) {
      vec3 p = own(w), m = vec3(abs(p.x), p.yz);
      float head = box(p, vec3(.76, .70, .64), .50);
      // The glass is set in a little.
      if (p.z > 0.) head += .030 * smoothstep(.022, -.022, face(p.xy));
      vec2 d = vec2(head, 1.);
      // Curly braces for ears.
      vec3 k = vec3(m.x - .84, abs(p.y + .02), p.z + .04);
      float ear = meld(rod(k, vec2(-.01, .41), vec2(.08, .34)), meld(rod(k, vec2(.09, .30), vec2(.09, .11)), rod(k, vec2(.10, .08), vec2(.20, .0)), .07), .07) - .052;
      if (ear < d.x) d = vec2(ear, 4.);
      // A doorman's cap, a little to one side: the cap, its band and its button.
      vec3 h = p - vec3(.10, .72, .02);
      h.xy *= turn(-.13);
      float cap = drum(h - vec3(0., .14, 0.), .50 + h.y * .12, .18, .08);
      if (cap < d.x) d = vec2(cap, 3.);
      float band = drum(h - vec3(0., -.02, 0.), .525, .058, .025);
      if (band < d.x) d = vec2(band, 4.);
      float button = length(h - vec3(0., .345, 0.)) - .066;
      if (button < d.x) d = vec2(button, 4.);
      return d;
    }
    vec3 facing(vec3 p) {
      vec2 e = vec2(.0025, -.0025);
      return normalize(e.xyy * him(p + e.xyy).x + e.yyx * him(p + e.yyx).x + e.yxy * him(p + e.yxy).x + e.xxx * him(p + e.xxx).x);
    }
    // The room around him, as it shows in anything shiny.
    vec3 room(vec3 r) {
      vec3 c = mix(vec3(.006, .030, .018), vec3(.22, .34, .26), smoothstep(-.5, 1., r.y));
      c += vec3(1., .99, .94) * 2.2 * smoothstep(.30, 0., box2(vec2(r.x + .46, r.y - .58), vec2(.20, .14), .05)) * step(0., r.z + .3);
      c += vec3(.75, 1., .50) * .9 * smoothstep(.14, 0., box2(vec2(r.x - .80, r.y - .10), vec2(.04, .40), .04));
      return c;
    }
    vec3 look(vec3 p, vec3 ray, float part) {
      vec3 n = facing(p), r = reflect(ray, n), key = normalize(vec3(-.50, .80, .62));
      float nv = clamp(dot(n, -ray), 0., 1.), f = pow(1. - nv, 5.);
      float ao = clamp(him(p + n * .12).x / .12, 0., 1.) * .5 + clamp(him(p + n * .30).x / .30, 0., 1.) * .5;
      vec3 rim = LIME * pow(1. - nv, 2.4) * smoothstep(-.1, .9, n.x * .8 - n.y * .2 + .15);
      if (part < 1.5) {
        // Ceramic.
        float lit = clamp(dot(n, key) * .60 + .40, 0., 1.);
        vec3 c = vec3(.93, .97, .90) * (mix(vec3(.030, .105, .070), vec3(.42, .46, .43), n.y * .5 + .5) * ao + vec3(1., .97, .91) * lit * lit * lit * 1.02);
        c += room(r) * (.030 + .7 * f) + vec3(1.) * pow(clamp(dot(r, key), 0., 1.), 46.) * .45 + rim * .75;
        // And the glass in it: his eyes follow you; his mouth is a smile, or the sound he's making.
        vec3 q = own(p);
        float g = face(q.xy), glass = smoothstep(.007, -.007, g) * step(0., q.z);
        if (glass > 0.) {
          vec3 k = vec3(.0012, .0050, .0036) + vec3(.0005, .012, .006) * smoothstep(.35, -.5, q.y);
          k += room(r) * (.010 + .8 * f);
          k += vec3(.10, .16, .13) * smoothstep(.25, .75, q.y * .9 - q.x * .75) * smoothstep(0., -.10, g) * .40;
          k += LIME * .05 * smoothstep(-.06, 0., g);
          vec2 e = q.xy - vec2(L.x * .085, .02 + L.y * .06), side = vec2(abs(e.x) - .235, e.y - .035);
          float tall = mix(.135, .016, B);
          float open = box2(side, vec2(.068, tall), min(.068, tall));
          float smile = max(abs(length(side + vec2(0., .045)) - .098) - .032, -(side.y + .035));
          // Worried: his eyes grow round and his brow tilts.
          float worry = max(open, dot(side - vec2(0., .062), vec2(.38, .92)));
          float eye = mix(mix(open, worry, O), smile, J);
          vec2 m = e - vec2(0., -.195);
          float grin = max(abs(length(m - vec2(0., .075)) - .115) - .016, m.y + .005);
          float glum = max(abs(length(m + vec2(0., .105)) - .105) - .016, -(m.y + .035));
          grin = mix(grin, glum, O);
          float bars = 9.;
          for (int i = -2; i <= 2; i++) { float b = float(i); bars = min(bars, box2(m - vec2(b * .062, 0.), vec2(.016, .018 + .062 * abs(sin(T * (5.2 + b * .9) + b * 1.9))), .016)); }
          float on = min(eye, mix(grin, bars, S));
          k += LIME * (1.15 * smoothstep(.007, -.007, on) + .17 * exp(-max(on, 0.) * 15.) + .030 * exp(-max(on, 0.) * 4.));
          c = mix(c, k, glass);
        }
        return c;
      }
      if (part < 3.5) {
        vec3 c = vec3(.018, .100, .062) * (.35 + 1.2 * clamp(dot(n, key), 0., 1.)) * (.4 + .6 * ao);
        return c + room(r) * (.045 + .7 * f) + rim * .5;
      }
      float lit = clamp(dot(n, key) * .5 + .5, 0., 1.);
      return LIME * (.34 + .72 * lit * lit + S * .25 * sin(T * 6.)) * (.55 + .45 * ao) + room(r) * (.03 + .4 * f) + vec3(.8) * pow(clamp(dot(r, key), 0., 1.), 40.) * .35;
    }

    void main() {
      vec2 u = (gl_FragCoord.xy * 2. - R) / min(R.x, R.y) * 1.36;
      vec3 from = vec3(0., 0., 5.2), ray = normalize(vec3(u / 5.2, -1.));
      float size = 2.72 / min(R.x, R.y);
      vec4 o = vec4(0.);

      // What's behind him: a glow.
      float far = length(u);
      float glow = exp(-far * far * 1.15) * .34 * smoothstep(1.42, .85, far);
      o.rgb += vec3(.36, .80, .20) * glow * .55;
      o.a += glow * .22;

      float b = dot(from, ray), c = dot(from, from) - 2.1, h = b * b - c;
      if (h > 0.) {
        float t = -b - sqrt(h), near = 1e3, best = t;
        for (int i = 0; i < 72; i++) {
          float d = him(from + ray * t).x;
          if (d < near) { near = d; best = t; }
          if (d < .0004 || t > 7.) break;
          t += d * .85;
        }
        float cover = 1. - smoothstep(0., size * 1.1, near);
        if (cover > 0.) {
          vec3 p = from + ray * best, col = look(p, ray, him(p).y);
          col = col / (1. + col * .10);
          col = pow(clamp(col, 0., 1.), vec3(.4545));
          o = mix(o, vec4(col, 1.), cover);
        }
      }
      gl_FragColor = o;
    }`

const clamp = (x: number, a: number, b: number) => Math.max(a, Math.min(b, x))
let happyUntil = 0
function greet() { happyUntil = performance.now() + 1800 }

let stop = () => {}
onMounted(() => {
  if (props.large) portersOut.value++
  const el = canvas.value
  const paint = el && painter(el, PROGRAM, ['R', 'L', 'T', 'B', 'J', 'S', 'O'])
  if (!el || !paint) { flat.value = true; return }

  const still = matchMedia('(prefers-reduced-motion: reduce)')
  const pointer = { x: 0, y: 0, at: -1e9 }
  const is = { lx: 0, ly: 0, happy: 0, busy: 0, worried: 0 }
  let frame = 0, last = 0, blinkAt = 1800, seen = true, slow = 0, detail = 1
  const onMove = (e: PointerEvent) => { pointer.x = e.clientX; pointer.y = e.clientY; pointer.at = performance.now() }

  /** Where he looks: at the pointer, at what you're typing in, or about the place. */
  const lookAt = (now: number): [number, number] => {
    const box = el.getBoundingClientRect(), x = box.left + box.width / 2, y = box.top + box.height / 2
    const field = document.activeElement?.matches('input, textarea') ? document.activeElement.getBoundingClientRect() : null
    const to = now - pointer.at < 5000 ? [pointer.x, pointer.y] : field ? [field.left + field.width * .4, field.top + field.height / 2] : null
    if (to) return [clamp((to[0] - x) / 620, -1, 1), clamp((y - to[1]) / 420, -1, 1)]
    const s = now / 1000
    return [Math.sin(s * .42) * .45 + Math.sin(s * .17) * .25, Math.sin(s * .31) * .22]
  }
  const tick = (now: number) => {
    frame = requestAnimationFrame(tick)
    // Slower when nothing is going on, and not at all when he can't be seen
    const every = still.matches ? 400 : !document.hasFocus() ? 66 : now - pointer.at < 2500 ? 0 : 32
    if (!seen || now - last < every - 2) return
    const gap = Math.min(now - last, 100), by = still.matches ? 1 : 1 - Math.exp(-gap / 160)
    last = now
    const mood = porterMood.value, began = performance.now()
    const [lx, ly] = still.matches ? [-.35, .1] : lookAt(now)
    const to = (from: number, on: boolean) => from + (Number(on) - from) * by
    is.lx += (lx - is.lx) * by * .75
    is.ly += (ly - is.ly) * by * .75
    is.happy = to(is.happy, now < happyUntil || mood === 'happy')
    is.busy = to(is.busy, mood === 'busy')
    is.worried = to(is.worried, mood === 'worried' && now > happyUntil)
    if (now > blinkAt + 170) blinkAt = now + 1600 + Math.random() * 4200
    const blink = !still.matches && now > blinkAt ? Math.sin(Math.PI * (now - blinkAt) / 170) : 0
    paint.draw({ R: paint.size(clamp(devicePixelRatio * 1.25, 1.5, 2) * detail, 640), L: [is.lx, is.ly], T: still.matches ? 4 : now / 1000, B: blink, J: is.happy, S: is.busy, O: is.worried })
    // Too much for this computer: draw him with less detail
    slow = performance.now() - began > 24 ? slow + 1 : Math.max(0, slow - 1)
    if (slow > 30 && detail > .6) { slow = 0; detail -= .2 }
  }
  const onScreen = new IntersectionObserver(all => { seen = all[all.length - 1].isIntersecting })
  onScreen.observe(el)
  addEventListener('pointermove', onMove, { passive: true })
  frame = requestAnimationFrame(tick)
  stop = () => { cancelAnimationFrame(frame); onScreen.disconnect(); removeEventListener('pointermove', onMove); el.getContext('webgl')?.getExtension('WEBGL_lose_context')?.loseContext() }
})
onBeforeUnmount(() => { stop(); if (props.large) portersOut.value-- })
</script>
