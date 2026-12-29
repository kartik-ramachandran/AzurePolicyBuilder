<template>
  <div class="expression-runner">
    <!-- Header -->
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Expression sandbox
        </div>
        <h1 class="page-title">
          Expression Runner
          <span class="info !h-5 !w-5 !text-xs" title="Expressions compile against the real APIM .NET allow-list of types and members, so something that runs here won't be rejected on publish for using a forbidden type.">i</span>
        </h1>
        <p class="page-says">Evaluate one APIM policy expression against a sample request — no backend is called.</p>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <span class="rounded-full border border-blue-100 bg-blue-50 px-3 py-1.5 text-xs font-bold text-blue-700">APIM allow-list enforced</span>
        <span class="rounded-full border border-slate-200 bg-white px-3 py-1.5 text-xs font-bold text-slate-600">Ctrl + Enter to run</span>
      </div>
    </div>

    <div class="grid grid-cols-1 gap-5 xl:grid-cols-[minmax(0,1.35fr)_minmax(0,1fr)]">
      <!-- Left column -->
      <div class="space-y-5">
        <!-- Expression -->
        <div class="card">
          <div class="mb-3 flex flex-wrap items-center justify-between gap-3">
            <div class="flex items-center gap-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
              <CodeBracketIcon class="h-4 w-4" /> Expression
              <span class="info" title="Single-line @( … ) or multi-statement @{ … return …; } — exactly as you would write it in a policy attribute or element.">i</span>
            </div>
            <button class="btn btn-primary gap-2" :disabled="running || !expression.trim()" @click="run">
              <PlayIcon class="h-4 w-4" /> {{ running ? 'Running…' : 'Run' }}
            </button>
          </div>
          <div class="overflow-hidden rounded-xl border border-slate-200" style="height: 180px">
            <MonacoEditor
              v-model="expression"
              language="csharp"
              class="!min-h-0"
              style="height: 180px"
              :options="{ minimap: { enabled: false }, lineNumbers: 'on', wordWrap: 'on', fontSize: 13 }"
            />
          </div>
          <div class="mt-3 flex flex-wrap gap-2">
            <button
              v-for="ex in examples" :key="ex.label"
              class="rounded-full border px-3 py-1 text-xs font-bold transition hover:-translate-y-0.5"
              :class="ex.blocked ? 'border-rose-200 bg-rose-50 text-rose-700 hover:bg-rose-100' : 'border-blue-100 bg-white text-slate-700 hover:border-blue-200 hover:bg-blue-50 hover:text-blue-700'"
              :title="ex.expr"
              @click="loadExample(ex)"
            >
              <NoSymbolIcon v-if="ex.blocked" class="-mt-0.5 mr-1 inline h-3.5 w-3.5" />{{ ex.label }}
            </button>
          </div>
        </div>

        <!-- Sample request -->
        <div class="card">
          <div class="mb-4 flex items-center gap-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
            <ArrowDownTrayIcon class="h-4 w-4" /> Sample request
            <span class="info" title="Becomes context.Request inside the expression. Nothing is sent anywhere.">i</span>
          </div>
          <div class="mb-4 grid grid-cols-[7rem_1fr] gap-2">
            <select v-model="method" class="input font-bold">
              <option v-for="m in methods" :key="m" :value="m">{{ m }}</option>
            </select>
            <input v-model="url" class="input font-mono" placeholder="https://localhost/api/resource?x=1" />
          </div>

          <div class="grid grid-cols-1 gap-4 lg:grid-cols-2">
            <div v-for="grp in kvGroups" :key="grp.key">
              <div class="mb-1.5 flex items-center justify-between">
                <span class="flex items-center gap-1 text-xs font-bold text-slate-600">
                  {{ grp.title }} <span class="info" :title="grp.info">i</span>
                </span>
                <button class="text-xs font-bold text-blue-600 hover:text-blue-800" @click="grp.rows.push({ key: '', value: '' })">+ add</button>
              </div>
              <div class="space-y-1.5">
                <div v-for="(row, i) in grp.rows" :key="i" class="grid grid-cols-[1fr_1.4fr_auto] gap-1.5">
                  <input v-model="row.key" class="input !px-2.5 !py-1.5 font-mono text-xs" :placeholder="grp.keyPh" />
                  <input v-model="row.value" class="input !px-2.5 !py-1.5 font-mono text-xs" :placeholder="grp.valPh" />
                  <button class="rounded-lg px-1.5 text-slate-400 hover:bg-rose-50 hover:text-rose-600" title="Remove" @click="grp.rows.splice(i, 1)">
                    <XMarkIcon class="h-4 w-4" />
                  </button>
                </div>
                <div v-if="!grp.rows.length" class="rounded-lg border border-dashed border-slate-200 py-2 text-center text-xs text-slate-400">none</div>
              </div>
            </div>
          </div>

          <div class="mt-4">
            <div class="mb-1.5 flex items-center justify-between">
              <span class="flex items-center gap-1 text-xs font-bold text-slate-600">
                Body <span class="info" title="Raw request body. Use context.Request.Body.As<JObject>(preserveContent: true) to read it as JSON.">i</span>
              </span>
              <span v-if="bodyJsonError" class="text-xs font-semibold text-amber-600">not valid JSON (sent as text)</span>
            </div>
            <textarea v-model="body" rows="6" class="input font-mono text-xs" spellcheck="false" placeholder='{ "id": "PL-1" }'></textarea>
          </div>

          <details class="mt-4 rounded-xl border border-slate-200 bg-slate-50/50 p-3" :open="!!responseStatus || !!responseBody">
            <summary class="cursor-pointer text-xs font-bold text-slate-600">
              Response (optional, for outbound expressions)
              <span class="info" title="Populates context.Response so you can test expressions used in the outbound section, e.g. context.Response.StatusCode.">i</span>
            </summary>
            <div class="mt-3 grid grid-cols-[7rem_1fr] gap-2">
              <input v-model="responseStatus" class="input font-mono" placeholder="200" inputmode="numeric" />
              <textarea v-model="responseBody" rows="3" class="input font-mono text-xs" spellcheck="false" placeholder="response body"></textarea>
            </div>
          </details>
        </div>
      </div>

      <!-- Right column -->
      <div class="space-y-5">
        <!-- Result -->
        <div class="card">
          <div class="mb-3 flex items-center justify-between">
            <div class="flex items-center gap-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
              <BeakerIcon class="h-4 w-4" /> Result
            </div>
            <span v-if="lastMs !== null" class="text-xs font-semibold text-slate-400">{{ lastMs }} ms</span>
          </div>

          <div v-if="requestError" class="rounded-xl border border-rose-200 bg-rose-50 p-3 text-sm text-rose-700">{{ requestError }}</div>

          <div v-else-if="!result" class="py-10 text-center text-sm text-slate-400">
            Run the expression to see its value.
          </div>

          <template v-else>
            <div class="mb-3 flex flex-wrap items-center gap-2">
              <span
                class="inline-flex items-center gap-1.5 rounded-full border px-3 py-1 text-xs font-bold"
                :class="result.success ? 'border-emerald-200 bg-emerald-50 text-emerald-700' : 'border-rose-200 bg-rose-50 text-rose-700'"
              >
                <CheckCircleIcon v-if="result.success" class="h-4 w-4" /><XCircleIcon v-else class="h-4 w-4" />
                {{ result.success ? 'Evaluated' : (result.runtimeError ? 'Runtime error' : 'Did not compile') }}
              </span>
              <span v-if="result.type" class="rounded-full border border-slate-200 bg-slate-50 px-3 py-1 font-mono text-xs font-bold text-slate-700">{{ result.type }}</span>
              <span
                v-if="result.allowedAsVariable !== undefined && result.success"
                class="inline-flex items-center gap-1 rounded-full border px-3 py-1 text-xs font-bold"
                :class="result.allowedAsVariable ? 'border-sky-200 bg-sky-50 text-sky-700' : 'border-amber-200 bg-amber-50 text-amber-700'"
              >
                {{ result.allowedAsVariable ? 'OK for set-variable' : 'Not allowed in set-variable' }}
                <span class="info" title="APIM only allows certain types in context.Variables (string, bool, numeric types, DateTime, TimeSpan, Guid, JObject/JArray/JToken, IUrl, IResponse, etc.).">i</span>
              </span>
            </div>

            <div v-if="result.success" class="relative">
              <pre class="max-h-[22rem] overflow-auto whitespace-pre-wrap break-all rounded-xl border border-slate-200 bg-slate-50 p-3 font-mono text-[13px] text-slate-900">{{ prettyValue }}</pre>
              <button class="absolute right-2 top-2 rounded-lg border border-slate-200 bg-white p-1 text-slate-500 hover:text-blue-700" title="Copy value" @click="copyValue">
                <ClipboardDocumentIcon class="h-4 w-4" />
              </button>
            </div>

            <div v-if="result.runtimeError" class="mt-3 rounded-xl border border-rose-200 bg-rose-50 p-3">
              <div class="mb-1 text-xs font-extrabold uppercase tracking-wider text-rose-600">Runtime error</div>
              <pre class="whitespace-pre-wrap break-words font-mono text-xs text-rose-800">{{ result.runtimeError }}</pre>
            </div>

            <div v-if="result.diagnostics.length" class="mt-3">
              <div class="mb-1.5 text-xs font-extrabold uppercase tracking-wider text-slate-500">
                Diagnostics · {{ errorCount }} errors · {{ result.diagnostics.length - errorCount }} warnings
              </div>
              <ul class="space-y-1">
                <li
                  v-for="(d, i) in result.diagnostics" :key="i"
                  class="flex gap-2 rounded-lg px-3 py-1.5 text-sm"
                  :class="d.severity === 'error' ? 'bg-rose-50 text-rose-700' : 'bg-amber-50 text-amber-800'"
                >
                  <span class="flex-none font-mono text-xs font-bold">{{ d.line }}:{{ d.column }}</span>
                  <span class="break-words">{{ d.message }}</span>
                </li>
              </ul>
            </div>

            <div v-if="result.trace && result.trace.length" class="mt-3">
              <div class="mb-1.5 flex items-center gap-1 text-xs font-extrabold uppercase tracking-wider text-slate-500">
                context.Trace <span class="info" title="Messages written with context.Trace(...) while the expression ran.">i</span>
              </div>
              <ol class="space-y-1 rounded-xl border border-slate-200 bg-white p-2 font-mono text-xs text-slate-700">
                <li v-for="(t, i) in result.trace" :key="i" class="flex gap-2"><span class="text-slate-300">{{ i + 1 }}</span>{{ t }}</li>
              </ol>
            </div>
          </template>
        </div>

        <!-- History -->
        <div class="card">
          <div class="mb-3 flex items-center justify-between">
            <div class="flex items-center gap-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
              <ClockIcon class="h-4 w-4" /> Recent runs
              <span class="info" title="Last 10 runs, stored in this browser only. Click to reload the expression and sample request.">i</span>
            </div>
            <button v-if="history.length" class="text-xs font-bold text-slate-400 hover:text-rose-600" @click="clearHistory">clear</button>
          </div>
          <div v-if="!history.length" class="py-4 text-center text-xs text-slate-400">No runs yet.</div>
          <ul v-else class="space-y-1.5">
            <li v-for="(h, i) in history" :key="h.at + i">
              <button class="group w-full rounded-xl border border-slate-200 bg-white px-3 py-2 text-left transition hover:border-blue-200 hover:bg-blue-50/50" @click="loadHistory(h)">
                <div class="flex items-center gap-2">
                  <span class="h-2 w-2 flex-none rounded-full" :class="h.ok ? 'bg-emerald-500' : 'bg-rose-500'"></span>
                  <span class="truncate font-mono text-xs text-slate-800">{{ h.request.expression }}</span>
                </div>
                <div class="mt-0.5 flex items-center gap-2 pl-4 text-[11px] text-slate-400">
                  <span>{{ new Date(h.at).toLocaleTimeString() }}</span>
                  <span class="truncate font-mono">→ {{ h.summary }}</span>
                </div>
              </button>
            </li>
          </ul>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { ref, computed, onMounted, onUnmounted } from 'vue'
import {
  PlayIcon,
  CodeBracketIcon,
  ArrowDownTrayIcon,
  BeakerIcon,
  ClockIcon,
  XMarkIcon,
  CheckCircleIcon,
  XCircleIcon,
  NoSymbolIcon,
  ClipboardDocumentIcon
} from '@heroicons/vue/24/outline'
import MonacoEditor from '../components/MonacoEditor.vue'
import { gatewayApi, type ExpressionRunRequest, type ExpressionRunResult } from '../services/gateway'

interface KV { key: string; value: string }
interface HistoryItem { at: number; ok: boolean; summary: string; request: ExpressionRunRequest }

const HISTORY_KEY = 'expr-history'
const DEFAULT_EXPR = '@(context.Request.Headers.GetValueOrDefault("Authorization", "").AsJwt()?.Claims.GetValueOrDefault("azp", "none") ?? "no token")'
const DEFAULT_URL = 'https://localhost/space/1.0/planets/PL-1?page=2'

const examples: Array<{ label: string; expr: string; blocked?: boolean }> = [
  { label: 'JWT azp claim', expr: DEFAULT_EXPR },
  { label: 'Read variable', expr: '@(context.Variables.GetValueOrDefault<string>("planetId"))' },
  { label: 'Body field', expr: '@{ var body = context.Request.Body.As<JObject>(preserveContent: true); return body["id"]?.ToString(); }' },
  { label: 'Route parameter', expr: '@(context.Request.MatchedParameters["planetId"])' },
  { label: 'Subscription key', expr: '@(context.Subscription?.Key ?? "anonymous")' },
  { label: 'UTC timestamp', expr: '@(DateTime.UtcNow.ToString("o"))' },
  { label: 'Query param', expr: '@(context.Request.Url.Query.GetValueOrDefault("page", "1"))' },
  { label: 'Response status', expr: '@(context.Response.StatusCode >= 400 ? "failed" : "ok")' },
  { label: 'blocked by allow-list', expr: '@(System.IO.File.ReadAllText("c:/secrets.txt"))', blocked: true }
]

const methods = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS']

const expression = ref(DEFAULT_EXPR)
const method = ref('GET')
const url = ref(DEFAULT_URL)
const headers = ref<KV[]>([
  { key: 'Authorization', value: '' },
  { key: 'Content-Type', value: 'application/json' }
])
const matched = ref<KV[]>([{ key: 'planetId', value: 'PL-1' }])
const variables = ref<KV[]>([{ key: 'planetId', value: 'PL-1' }])
const body = ref('{\n  "id": "PL-1",\n  "moons": 2\n}')
const responseStatus = ref('')
const responseBody = ref('')

const running = ref(false)
const result = ref<ExpressionRunResult | null>(null)
const requestError = ref<string | null>(null)
const lastMs = ref<number | null>(null)
const history = ref<HistoryItem[]>([])

const kvGroups = computed(() => [
  { key: 'h', title: 'Headers', rows: headers.value, keyPh: 'Header', valPh: 'value', info: 'context.Request.Headers — e.g. paste a bearer token into Authorization to try JWT expressions.' },
  { key: 'm', title: 'Matched parameters', rows: matched.value, keyPh: 'name', valPh: 'value', info: 'context.Request.MatchedParameters — the template parameters APIM extracted from the URL, e.g. {planetId}.' },
  { key: 'v', title: 'Variables', rows: variables.value, keyPh: 'name', valPh: 'value', info: 'context.Variables. Values are parsed server-side: true/false become bool, integers become int, JSON becomes JObject/JArray, everything else is a string.' }
])

const bodyJsonError = computed(() => {
  const b = body.value.trim()
  if (!b) return false
  try { JSON.parse(b); return false } catch { return true }
})

const errorCount = computed(() => result.value?.diagnostics.filter(d => d.severity === 'error').length ?? 0)

const prettyValue = computed(() => {
  const v = result.value?.value
  if (v === undefined || v === null) return 'null'
  const t = v.trim()
  if ((t.startsWith('{') && t.endsWith('}')) || (t.startsWith('[') && t.endsWith(']'))) {
    try { return JSON.stringify(JSON.parse(t), null, 2) } catch { /* not JSON */ }
  }
  return v === '' ? '""' : v
})

function toRecord(rows: KV[]): Record<string, string> | undefined {
  const out: Record<string, string> = {}
  for (const r of rows) {
    const k = r.key.trim()
    if (k) out[k] = r.value
  }
  return Object.keys(out).length ? out : undefined
}
function fromRecord(rec?: Record<string, string>): KV[] {
  return Object.entries(rec ?? {}).map(([key, value]) => ({ key, value }))
}

function buildRequest(): ExpressionRunRequest {
  const status = parseInt(responseStatus.value, 10)
  return {
    expression: expression.value,
    request: {
      method: method.value,
      url: url.value.trim() || undefined,
      headers: toRecord(headers.value),
      body: body.value ? body.value : undefined,
      matchedParameters: toRecord(matched.value)
    },
    variables: toRecord(variables.value),
    responseStatus: Number.isFinite(status) ? status : undefined,
    responseBody: responseBody.value ? responseBody.value : undefined
  }
}

function summarize(r: ExpressionRunResult): string {
  if (r.success) return (r.value ?? 'null').replace(/\s+/g, ' ').slice(0, 80)
  if (r.runtimeError) return 'runtime: ' + r.runtimeError.slice(0, 70)
  const d = r.diagnostics.find(x => x.severity === 'error')
  return d ? 'error: ' + d.message.slice(0, 70) : 'failed'
}

async function run() {
  if (running.value || !expression.value.trim()) return
  running.value = true
  requestError.value = null
  const req = buildRequest()
  const started = performance.now()
  try {
    const r = await gatewayApi.runExpression(req)
    result.value = r
    lastMs.value = Math.round(performance.now() - started)
    pushHistory({ at: Date.now(), ok: r.success, summary: summarize(r), request: req })
  } catch (e: any) {
    result.value = null
    lastMs.value = null
    requestError.value = e?.response?.data?.error ?? e?.response?.data?.title ?? e?.message ?? String(e)
  } finally {
    running.value = false
  }
}

function loadExample(ex: { expr: string }) {
  expression.value = ex.expr
}

function pushHistory(item: HistoryItem) {
  const list = [item, ...history.value.filter(h => h.request.expression !== item.request.expression)].slice(0, 10)
  history.value = list
  try { localStorage.setItem(HISTORY_KEY, JSON.stringify(list)) } catch { /* storage full/blocked */ }
}

function loadHistory(h: HistoryItem) {
  const r = h.request
  expression.value = r.expression
  method.value = r.request?.method ?? 'GET'
  url.value = r.request?.url ?? ''
  headers.value = fromRecord(r.request?.headers)
  matched.value = fromRecord(r.request?.matchedParameters)
  variables.value = fromRecord(r.variables)
  body.value = r.request?.body ?? ''
  responseStatus.value = r.responseStatus !== undefined ? String(r.responseStatus) : ''
  responseBody.value = r.responseBody ?? ''
}

function clearHistory() {
  history.value = []
  try { localStorage.removeItem(HISTORY_KEY) } catch { /* ignore */ }
}

async function copyValue() {
  try { await navigator.clipboard.writeText(prettyValue.value) } catch { /* clipboard unavailable */ }
}

function onKey(e: KeyboardEvent) {
  if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') {
    e.preventDefault()
    e.stopPropagation()
    run()
  }
}

onMounted(() => {
  try {
    const raw = localStorage.getItem(HISTORY_KEY)
    const parsed = raw ? JSON.parse(raw) : []
    if (Array.isArray(parsed)) {
      history.value = parsed.filter((h: any) => h && h.request && typeof h.request.expression === 'string').slice(0, 10)
    }
  } catch { /* corrupt history */ }
  // capture phase so it fires before Monaco handles Ctrl+Enter
  window.addEventListener('keydown', onKey, true)
})
onUnmounted(() => window.removeEventListener('keydown', onKey, true))
</script>

<style scoped>
.info {
  @apply ml-0.5 inline-flex h-3.5 w-3.5 flex-none cursor-help items-center justify-center rounded-full border border-slate-300 bg-white align-middle font-serif text-[9px] font-bold normal-case italic tracking-normal text-slate-500;
}
</style>
