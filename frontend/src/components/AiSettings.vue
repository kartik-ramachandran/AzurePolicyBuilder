<template>
  <div class="grid items-start gap-6 xl:grid-cols-[20rem_minmax(0,1fr)]">
    <aside class="space-y-3 xl:sticky xl:top-24">
      <p class="section-eyebrow on-stage px-1">Providers</p>
      <button v-for="p in catalog" :key="p.id" type="button" class="repo-tile glow" :class="{ 'repo-tile--active': picked === p.id }" :aria-pressed="picked === p.id" @click="pick(p.id)">
        <span class="repo-tile__icon"><component :is="p.icon" class="h-5 w-5" /></span>
        <span class="min-w-0 flex-1 text-left">
          <span class="block truncate font-extrabold text-slate-900">{{ p.name }}</span>
          <span class="mt-0.5 block text-xs text-slate-500">{{ p.blurb }}</span>
          <span v-if="info(p.id)?.configured" class="mt-2.5 flex flex-wrap gap-1.5">
            <span class="chip" :class="{ 'chip--ok': settings?.active === p.id }">{{ settings?.active === p.id ? 'In use' : 'Set up' }}</span>
            <span class="chip max-w-full truncate">{{ info(p.id)?.model }}</span>
          </span>
        </span>
      </button>
    </aside>

    <form class="card space-y-7" @submit.prevent="save">
      <div>
        <p class="section-eyebrow">AI assistant</p>
        <h2 class="mt-1 text-2xl font-extrabold text-slate-900">{{ current.name }}</h2>
        <p class="mt-1 text-sm text-slate-500">{{ current.about }}</p>
      </div>

      <div class="grid gap-5 md:grid-cols-2">
        <div v-if="picked !== 'ollama'" class="field md:col-span-2">
          <label class="field-label" for="ai-key">API key <Tip text="Encrypted on this machine and never sent back to the browser. It is only sent to the provider you picked." /></label>
          <div v-if="saved?.hasKey && !replacing" class="token-saved">
            <LockClosedIcon class="h-5 w-5 flex-none" />
            <div class="min-w-0 flex-1">
              <p class="font-bold">Key saved</p>
              <p class="text-xs opacity-80">It can't be shown again</p>
            </div>
            <button type="button" class="btn btn-secondary btn-sm" @click="replacing = true">Replace</button>
          </div>
          <input v-else id="ai-key" v-model.trim="form.key" class="input font-mono" type="password" autocomplete="new-password" :placeholder="current.keyHint" @change="loadModels()" />
          <p v-if="current.keyUrl" class="mt-1.5 text-xs text-slate-500">
            Get one from <a class="font-bold text-blue-700 underline underline-offset-2" :href="current.keyUrl" target="_blank" rel="noopener">{{ current.keyUrl.replace('https://', '') }}</a>
          </p>
        </div>

        <div v-if="picked !== 'claude'" class="field md:col-span-2">
          <label class="field-label" for="ai-url">{{ picked === 'azure' ? 'Azure endpoint' : 'Address' }}</label>
          <input id="ai-url" v-model.trim="form.baseUrl" class="input font-mono" :placeholder="current.urlHint" @change="loadModels()" />
          <p v-if="picked === 'openai'" class="mt-1.5 text-xs text-slate-500">Change this to use another OpenAI-compatible service, such as LM Studio.</p>
        </div>

        <div class="field" :class="{ 'md:col-span-2': picked !== 'azure' }">
          <label class="field-label" for="ai-model">{{ picked === 'azure' ? 'Deployment name' : 'Model' }}</label>
          <div class="flex gap-2">
            <select v-if="picked !== 'azure' && !typing" id="ai-model" v-model="choice" class="input min-w-0 flex-1 font-mono">
              <option v-if="!options.includes(form.model)" :value="form.model">{{ form.model || 'Choose a model' }}</option>
              <option v-for="m in options" :key="m" :value="m">{{ m }}</option>
              <option :value="OTHER">Type another name…</option>
            </select>
            <input v-else id="ai-model" ref="modelBox" v-model.trim="form.model" class="input min-w-0 flex-1 font-mono" :placeholder="current.modelHint" />
            <button v-if="typing" type="button" class="btn btn-secondary flex-none" @click="stopTyping">Back to list</button>
            <button v-else-if="canList" type="button" class="btn btn-secondary flex-none" :disabled="busy !== ''" @click="loadModels(true)">{{ busy === 'models' ? 'Loading…' : 'Refresh' }}</button>
          </div>
          <p v-if="picked !== 'azure' && !canList" class="mt-1.5 text-xs text-slate-500">Common models. Add your key to see every model it can use.</p>
          <p v-if="picked === 'ollama' && listed && !models.length" class="mt-1.5 text-xs text-slate-500">Ollama is running but has no models yet. Run <code class="code-inline">ollama pull</code> with a model name first.</p>
        </div>

        <div v-if="picked === 'azure'" class="field">
          <label class="field-label" for="ai-version">API version</label>
          <input id="ai-version" v-model.trim="form.apiVersion" class="input font-mono" placeholder="2024-10-21" />
        </div>
      </div>

      <p v-if="message" role="status" class="banner" :class="message.ok ? 'banner--ok' : 'banner--err'">
        <component :is="message.ok ? CheckCircleIcon : ExclamationTriangleIcon" class="h-5 w-5 flex-none" /> <span class="min-w-0 flex-1 break-words">{{ message.text }}</span>
      </p>

      <div class="flex flex-wrap items-center justify-between gap-4 border-t border-slate-100 pt-6">
        <button v-if="saved?.configured || saved?.hasKey" type="button" class="btn btn-ghost-danger gap-2" :disabled="busy !== ''" @click="remove"><TrashIcon class="h-4 w-4" /> Remove</button>
        <span v-else></span>
        <div class="flex flex-wrap gap-3">
          <button type="button" class="btn btn-secondary" :disabled="busy !== ''" @click="test">{{ busy === 'test' ? 'Testing…' : 'Test connection' }}</button>
          <button type="submit" class="btn btn-primary min-w-[8rem]" :disabled="busy !== ''">{{ busy === 'save' ? 'Saving…' : settings?.active === picked ? 'Save' : 'Save and use' }}</button>
        </div>
      </div>
    </form>
  </div>
</template>

<script setup lang="ts">
import { computed, nextTick, onMounted, reactive, ref } from 'vue'
import { CheckCircleIcon, CloudIcon, ComputerDesktopIcon, CpuChipIcon, ExclamationTriangleIcon, LockClosedIcon, SparklesIcon, TrashIcon } from '@heroicons/vue/24/outline'
import Tip from '@/components/Tip.vue'
import { aiApi, aiSettings as settings, refreshAi, type AiProviderId, type AiProviderInput } from '@/services/ai-assistant'
import { errorText } from '@/services/settings'
import { usePageJobs } from '@/services/jobs'

interface Entry { id: AiProviderId; name: string; blurb: string; about: string; icon: typeof CloudIcon; keyHint: string; keyUrl?: string; urlHint: string; modelHint: string; common?: string[] }
const catalog: Entry[] = [
  { id: 'claude', name: 'Claude', blurb: 'Anthropic', about: 'Uses the Claude API with a key from the Claude Console. A claude.ai subscription is separate and does not include one.', icon: SparklesIcon, keyHint: 'sk-ant-…', keyUrl: 'https://platform.claude.com', urlHint: '', modelHint: 'claude-opus-5-6', common: ['claude-opus-5-6', 'claude-sonnet-5-6', 'claude-haiku-5-5', 'claude-fable-5-2'] },
  { id: 'openai', name: 'OpenAI', blurb: 'Or any compatible service', about: 'Uses the OpenAI API, or any service that speaks the same format.', icon: CpuChipIcon, keyHint: 'sk-…', keyUrl: 'https://platform.openai.com/api-keys', urlHint: 'https://api.openai.com/v1', modelHint: 'gpt-4', common: ['gpt-4o', 'gpt-4-turbo', 'gpt-4', 'gpt-3.5-turbo'] },
  { id: 'azure', name: 'Azure OpenAI', blurb: 'Or Azure AI Foundry', about: 'Uses a model you have deployed in your own Azure subscription.', icon: CloudIcon, keyHint: 'Azure API key', urlHint: 'https://my-resource.openai.azure.com', modelHint: 'my-deployment' },
  { id: 'ollama', name: 'Ollama', blurb: 'On this machine, no key', about: 'Runs models on your own machine. No key, no cost, and your policies stay on it as long as you pick a local model.', icon: ComputerDesktopIcon, keyHint: '', urlHint: 'http://localhost:11434', modelHint: 'Choose a model' }
]

const picked = ref<AiProviderId>('claude')
const form = reactive({ key: '', baseUrl: '', model: '', apiVersion: '' })
const replacing = ref(false)
const models = ref<string[]>([])
const listed = ref(false)
const busy = ref<'' | 'models' | 'test' | 'save'>('')
const message = ref<{ ok: boolean; text: string } | null>(null)

const current = computed(() => catalog.find(p => p.id === picked.value)!)
const OTHER = '\u0000other'
const typing = ref(false)
const modelBox = ref<HTMLInputElement | null>(null)
let before = ''
const options = computed(() => models.value.length ? models.value : current.value.common ?? [])
/** Whether the provider can be asked for its models yet */
const canList = computed(() => picked.value === 'ollama' || (picked.value !== 'azure' && (!!form.key || !!saved.value?.hasKey || (picked.value === 'openai' && !form.baseUrl.includes('api.openai.com')))))
const choice = computed({
  get: () => form.model,
  set: m => {
    if (m !== OTHER) { form.model = m; return }
    before = form.model
    form.model = ''
    typing.value = true
    nextTick(() => modelBox.value?.focus())
  }
})
function stopTyping() {
  if (!form.model) form.model = before
  typing.value = false
}
const info = (id: AiProviderId) => settings.value?.providers.find(p => p.id === id)
const saved = computed(() => info(picked.value))

function reset() {
  const s = saved.value
  Object.assign(form, { key: '', baseUrl: s?.baseUrl ?? '', model: s?.model ?? '', apiVersion: s?.apiVersion ?? '' })
  replacing.value = false
  typing.value = false
}

function pick(id: AiProviderId) {
  picked.value = id
  models.value = []
  listed.value = false
  message.value = null
  reset()
  loadModels()
}

const input = (): AiProviderInput => ({ model: form.model, baseUrl: form.baseUrl, apiVersion: form.apiVersion, key: form.key || undefined })

/** Quiet unless asked for: a missing key or a stopped Ollama only matters once you press something. */
async function loadModels(asked = false) {
  const id = picked.value
  if (id === 'azure' || busy.value) return
  if (!canList.value) return
  if (asked) { busy.value = 'models'; message.value = null }
  try {
    const found = await aiApi.models(id, input())
    if (picked.value !== id) return
    models.value = found
    listed.value = true
    if (!form.model && found.length) form.model = found[0]
  } catch (e) {
    if (asked && picked.value === id) message.value = { ok: false, text: errorText(e) }
  } finally {
    if (asked) busy.value = ''
  }
}

async function act(name: 'test' | 'save', work: () => Promise<string>) {
  const id = picked.value
  busy.value = name
  message.value = null
  try {
    const text = await work()
    if (picked.value === id) message.value = { ok: true, text }
  } catch (e) {
    if (picked.value === id) message.value = { ok: false, text: errorText(e) }
  } finally {
    busy.value = ''
  }
}

const test = () => act('test', () => aiApi.test(picked.value, input()))
const save = () => act('save', async () => {
  const { name } = current.value
  settings.value = await aiApi.save(picked.value, input())
  reset()
  return `Saved. Porter now uses ${name}.`
})

async function remove() {
  if (!confirm(`Remove ${current.value.name}? Its settings${saved.value?.hasKey ? ' and key' : ''} will be deleted.`)) return
  await act('save', async () => {
    settings.value = await aiApi.remove(picked.value)
    reset()
    return `${current.value.name} removed.`
  })
}

usePageJobs(['ai-test'])

onMounted(async () => {
  try { await refreshAi() } catch (e) { message.value = { ok: false, text: errorText(e) } }
  const note = message.value
  pick(settings.value?.active ?? 'claude')
  message.value = note
})
</script>

<style scoped src="../settings.css"></style>
