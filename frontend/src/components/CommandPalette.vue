<template>
  <Teleport to="body">
    <div v-if="open" class="fixed inset-0 z-[70] flex items-start justify-center bg-slate-950/40 p-4 pt-[12vh] backdrop-blur-sm" @mousedown.self="close">
      <div class="palette w-full max-w-2xl overflow-hidden rounded-[28px] border border-blue-100 bg-white shadow-2xl" role="dialog" aria-label="Command palette">
        <div class="flex items-center gap-3 border-b border-slate-100 px-4 py-3">
          <MagnifyingGlassIcon class="h-5 w-5 text-slate-400" />
          <input
            ref="inputEl"
            v-model="query"
            class="flex-1 bg-transparent text-base font-semibold text-slate-900 outline-none placeholder:text-slate-400"
            placeholder="Jump to a page, API operation, fragment, named value or template…"
            @keydown.down.prevent="move(1)"
            @keydown.up.prevent="move(-1)"
            @keydown.enter.prevent="run(results[active])"
            @keydown.esc.prevent="close"
          />
          <kbd class="rounded-md border border-slate-200 bg-slate-50 px-1.5 py-0.5 text-[11px] font-bold text-slate-500">ESC</kbd>
        </div>

        <div class="max-h-[55vh] overflow-y-auto py-2">
          <p v-if="loading" class="px-4 py-6 text-center text-sm text-slate-400">Loading project…</p>
          <p v-else-if="results.length === 0" class="px-4 py-6 text-center text-sm text-slate-400">No matches for “{{ query }}”.</p>
          <template v-for="(group, gi) in grouped" :key="group.kind">
            <p class="px-4 pb-1 pt-3 text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400" :class="{ 'pt-1': gi === 0 }">{{ group.label }}</p>
            <button
              v-for="item in group.items"
              :key="item.id"
              type="button"
              class="flex w-full items-center gap-3 px-4 py-2 text-left transition"
              :class="results[active]?.id === item.id ? 'bg-blue-50' : 'hover:bg-slate-50'"
              @mouseenter="active = results.indexOf(item)"
              @click="run(item)"
            >
              <span class="grid h-8 w-8 shrink-0 place-items-center rounded-lg" :class="kindTone[item.kind]">
                <component :is="kindIcon[item.kind]" class="h-4 w-4" />
              </span>
              <span class="min-w-0 flex-1">
                <span class="block truncate text-sm font-bold text-slate-900">
                  <span v-if="item.method" class="mr-1.5 rounded bg-slate-100 px-1.5 py-0.5 font-mono text-[11px] font-extrabold text-slate-600">{{ item.method }}</span>{{ item.title }}
                </span>
                <span v-if="item.subtitle" class="block truncate text-xs text-slate-500">{{ item.subtitle }}</span>
              </span>
              <span class="shrink-0 text-[11px] font-semibold text-slate-400">{{ item.hint }}</span>
            </button>
          </template>
        </div>

        <div class="flex items-center justify-between border-t border-slate-100 bg-slate-50/70 px-4 py-2 text-[11px] font-semibold text-slate-400">
          <span>↑↓ to move · Enter to open</span>
          <span>{{ results.length }} result{{ results.length === 1 ? '' : 's' }}</span>
        </div>
      </div>
    </div>
  </Teleport>
</template>

<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch, type Component } from 'vue'
import { useRouter } from 'vue-router'
import {
  ArchiveBoxIcon,
  BoltIcon,
  KeyIcon,
  MagnifyingGlassIcon,
  PuzzlePieceIcon,
  Squares2X2Icon
} from '@heroicons/vue/24/outline'
import { gatewayApi } from '@/services/gateway'
import { templateService } from '@/services/api'
import { usePolicyStore } from '@/stores/policy'

type Kind = 'page' | 'operation' | 'fragment' | 'named-value' | 'template'

interface PaletteItem {
  id: string
  kind: Kind
  title: string
  subtitle?: string
  hint?: string
  method?: string
  keywords: string
  action: () => void
}

const props = defineProps<{ pages: Array<{ to: string; label: string; group: string }> }>()

const router = useRouter()
const policyStore = usePolicyStore()
const open = ref(false)
const query = ref('')
const active = ref(0)
const loading = ref(false)
const inputEl = ref<HTMLInputElement | null>(null)
const projectItems = ref<PaletteItem[]>([])
const templateItems = ref<PaletteItem[]>([])

const kindLabel: Record<Kind, string> = {
  page: 'Pages',
  operation: 'API operations (local gateway)',
  fragment: 'Policy fragments',
  'named-value': 'Named values',
  template: 'Policy templates'
}
const kindIcon: Record<Kind, Component> = {
  page: Squares2X2Icon,
  operation: BoltIcon,
  fragment: PuzzlePieceIcon,
  'named-value': KeyIcon,
  template: ArchiveBoxIcon
}
const kindTone: Record<Kind, string> = {
  page: 'bg-blue-50 text-blue-600',
  operation: 'bg-orange-50 text-orange-600',
  fragment: 'bg-violet-50 text-violet-600',
  'named-value': 'bg-amber-50 text-amber-600',
  template: 'bg-emerald-50 text-emerald-600'
}

const pageItems = computed<PaletteItem[]>(() => props.pages.map(p => ({
  id: 'page:' + p.to,
  kind: 'page',
  title: p.label,
  subtitle: p.group,
  keywords: `${p.label} ${p.group}`.toLowerCase(),
  action: () => router.push(p.to)
})))

async function loadIndex() {
  loading.value = true
  try {
    const [ws, templates] = await Promise.all([
      gatewayApi.workspace().catch(() => null),
      templateService.getTemplates().catch(() => [])
    ])
    const items: PaletteItem[] = []
    for (const api of ws?.apis ?? []) {
      for (const op of api.operations) {
        const path = api.gatewayPath + op.urlTemplate.split('?')[0]
        items.push({
          id: `op:${api.name}:${op.name}`,
          kind: 'operation',
          method: op.method,
          title: path,
          subtitle: `${api.displayName} · ${op.displayName}`,
          hint: 'effective policy',
          keywords: `${op.method} ${path} ${op.name} ${op.displayName} ${api.name} ${api.displayName}`.toLowerCase(),
          action: () => router.push({ path: '/effective-policy', query: { api: api.name, operation: op.name } })
        })
      }
    }
    for (const f of ws?.fragments ?? []) {
      items.push({
        id: 'frag:' + f.name,
        kind: 'fragment',
        title: f.name,
        subtitle: f.description,
        hint: 'usage map',
        keywords: `${f.name} ${f.description}`.toLowerCase(),
        action: () => router.push({ path: '/fragment-map', query: { focus: f.name } })
      })
    }
    for (const nv of ws?.namedValues ?? []) {
      items.push({
        id: 'nv:' + nv.name,
        kind: 'named-value',
        title: `{{${nv.displayName}}}`,
        subtitle: nv.secret ? (nv.hasValue ? 'secret · set locally' : 'secret · no local value') : (nv.value ?? ''),
        hint: nv.hasValue ? '' : 'missing',
        keywords: `${nv.name} ${nv.displayName}`.toLowerCase(),
        action: () => router.push({ path: '/gateway', query: { nv: nv.name } })
      })
    }
    projectItems.value = items
    templateItems.value = templates.map(t => ({
      id: 'tpl:' + t.id,
      kind: 'template' as const,
      title: t.name,
      subtitle: t.description,
      hint: t.category,
      keywords: `${t.name} ${t.description} ${t.category}`.toLowerCase(),
      action: () => {
        policyStore.setCurrentPolicy(t.xml)
        router.push('/editor')
      }
    }))
  } finally {
    loading.value = false
  }
}

/** Every query token must appear; earlier/word-start matches rank higher. */
function score(item: PaletteItem, tokens: string[]): number {
  let total = 0
  for (const t of tokens) {
    const idx = item.keywords.indexOf(t)
    if (idx < 0) return -1
    total += idx === 0 ? 30 : item.keywords[idx - 1] === ' ' || item.keywords[idx - 1] === '/' ? 15 : 5
    if (item.title.toLowerCase().includes(t)) total += 10
  }
  return total
}

const results = computed<PaletteItem[]>(() => {
  const all = [...pageItems.value, ...projectItems.value, ...templateItems.value]
  const tokens = query.value.toLowerCase().split(/\s+/).filter(Boolean)
  if (tokens.length === 0) return [...pageItems.value, ...projectItems.value.slice(0, 8)]
  return all
    .map(item => ({ item, s: score(item, tokens) }))
    .filter(x => x.s >= 0)
    .sort((a, b) => b.s - a.s)
    .slice(0, 40)
    .map(x => x.item)
})

const grouped = computed(() => {
  const order: Kind[] = ['page', 'operation', 'fragment', 'named-value', 'template']
  return order
    .map(kind => ({ kind, label: kindLabel[kind], items: results.value.filter(r => r.kind === kind) }))
    .filter(g => g.items.length > 0)
})

watch(query, () => { active.value = 0 })

function move(delta: number) {
  if (results.value.length === 0) return
  active.value = (active.value + delta + results.value.length) % results.value.length
}

function run(item: PaletteItem | undefined) {
  if (!item) return
  close()
  item.action()
}

async function show() {
  open.value = true
  query.value = ''
  active.value = 0
  await nextTick()
  inputEl.value?.focus()
  loadIndex()
}

function close() {
  open.value = false
}

function onKey(e: KeyboardEvent) {
  if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
    e.preventDefault()
    open.value ? close() : show()
  }
}

onMounted(() => window.addEventListener('keydown', onKey))
onBeforeUnmount(() => window.removeEventListener('keydown', onKey))

defineExpose({ show })
</script>
