<template>
  <div class="fixed bottom-4 right-4 z-50">
    <!-- AI Assistant Trigger Button -->
    <button
      v-if="!showPanel"
      @click="showPanel = true"
      class="assistant-fab"
      title="Ask Porter, the AI assistant"
      aria-label="Ask Porter, the AI assistant"
    >
      <PorterBot v-if="!portersOut" />
      <ChatBubbleLeftRightIcon v-else class="h-6 w-6" />
    </button>

    <!-- AI Assistant Panel -->
    <div
      v-if="showPanel"
      class="assistant-panel bg-white rounded-lg shadow-2xl w-96 max-w-[calc(100vw-2rem)] max-h-[600px] flex flex-col"
    >
      <!-- Header -->
      <div class="assistant-head flex justify-between items-center">
        <div class="flex items-center gap-2">
          <span class="assistant-head__porter"><PorterBot /></span>
          <span class="min-w-0">
            <span class="block font-semibold">Ask Porter</span>
            <span v-if="activeAi" class="block max-w-[13rem] truncate text-xs opacity-80">{{ activeAi.model }}</span>
          </span>
        </div>
        <div class="flex items-center gap-2">
          <button @click="openSettings" class="hover:bg-white/20 p-1 rounded" title="AI settings" aria-label="AI settings">
            <svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
              <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M10.325 4.317c.426-1.756 2.924-1.756 3.35 0a1.724 1.724 0 002.573 1.066c1.543-.94 3.31.826 2.37 2.37a1.724 1.724 0 001.065 2.572c1.756.426 1.756 2.924 0 3.35a1.724 1.724 0 00-1.066 2.573c.94 1.543-.826 3.31-2.37 2.37a1.724 1.724 0 00-2.572 1.065c-.426 1.756-2.924 1.756-3.35 0a1.724 1.724 0 00-2.573-1.066c-1.543.94-3.31-.826-2.37-2.37a1.724 1.724 0 00-1.065-2.572c-1.756-.426-1.756-2.924 0-3.35a1.724 1.724 0 001.066-2.573c-.94-1.543.826-3.31 2.37-2.37.996.608 2.296.07 2.572-1.065z" />
              <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M15 12a3 3 0 11-6 0 3 3 0 016 0z" />
            </svg>
          </button>
          <button @click="showPanel = false" class="hover:bg-white/20 p-1 rounded" title="Close" aria-label="Close">
            <svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
              <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M6 18L18 6M6 6l12 12" />
            </svg>
          </button>
        </div>
      </div>

      <!-- Content -->
      <div class="flex-1 overflow-y-auto p-4 space-y-3">
        <!-- Not set up yet -->
        <div v-if="!activeAi" class="space-y-3 py-2 text-center">
          <p class="font-semibold text-gray-900">Porter needs an AI to think with</p>
          <p class="text-sm text-gray-600">Use Claude, OpenAI or Azure with an API key, or run Ollama on this machine for free.</p>
          <button class="btn btn-primary w-full" @click="openSettings">Set up in Settings</button>
        </div>

        <!-- Quick Actions -->
        <div v-else class="space-y-2">
          <h3 class="text-sm font-semibold text-gray-700">Quick Actions</h3>
          
          <button
            @click="activeMode = 'generate'"
            :class="[
              'w-full text-left p-3 rounded border-2 transition-colors',
              activeMode === 'generate'
                ? 'border-purple-500 bg-purple-50'
                : 'border-gray-200 hover:border-gray-300'
            ]"
          >
            <div class="flex items-center gap-2">
              <svg class="w-5 h-5 text-purple-600" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M13 10V3L4 14h7v7l9-11h-7z" />
              </svg>
              <div>
                <div class="font-medium text-sm">Generate Policy</div>
                <div class="text-xs text-gray-600">Create APIM policy from description</div>
              </div>
            </div>
          </button>

          <button
            @click="activeMode = 'explain'"
            :class="[
              'w-full text-left p-3 rounded border-2 transition-colors',
              activeMode === 'explain'
                ? 'border-blue-500 bg-blue-50'
                : 'border-gray-200 hover:border-gray-300'
            ]"
          >
            <div class="flex items-center gap-2">
              <svg class="w-5 h-5 text-blue-600" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M13 16h-1v-4h-1m1-4h.01M21 12a9 9 0 11-18 0 9 9 0 0118 0z" />
              </svg>
              <div>
                <div class="font-medium text-sm">Explain Policy</div>
                <div class="text-xs text-gray-600">Understand what a policy does</div>
              </div>
            </div>
          </button>

          <button
            @click="activeMode = 'improve'"
            :class="[
              'w-full text-left p-3 rounded border-2 transition-colors',
              activeMode === 'improve'
                ? 'border-green-500 bg-green-50'
                : 'border-gray-200 hover:border-gray-300'
            ]"
          >
            <div class="flex items-center gap-2">
              <svg class="w-5 h-5 text-green-600" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M9 12l2 2 4-4m6 2a9 9 0 11-18 0 9 9 0 0118 0z" />
              </svg>
              <div>
                <div class="font-medium text-sm">Improve Policy</div>
                <div class="text-xs text-gray-600">Get suggestions for enhancement</div>
              </div>
            </div>
          </button>
        </div>

        <!-- Generate Form -->
        <div v-if="activeMode === 'generate'" class="space-y-3 border-t pt-3">
          <div>
            <label class="block text-xs font-medium text-gray-700 mb-1">What does your policy need to do?</label>
            <textarea
              v-model="generateRequest.description"
              class="w-full border border-gray-300 rounded px-3 py-2 text-sm"
              rows="3"
              placeholder="E.g., Rate limit by subscription key with 100 calls per minute"
            ></textarea>
          </div>

          <div class="grid grid-cols-2 gap-2">
            <div>
              <label class="block text-xs font-medium text-gray-700 mb-1">Policy Type</label>
              <select v-model="generateRequest.policyType" class="w-full border border-gray-300 rounded px-2 py-1 text-sm">
                <option value="inbound">Inbound</option>
                <option value="backend">Backend</option>
                <option value="outbound">Outbound</option>
                <option value="on-error">On Error</option>
              </select>
            </div>

            <div>
              <label class="block text-xs font-medium text-gray-700 mb-1">Security Level</label>
              <select v-model="generateRequest.securityLevel" class="w-full border border-gray-300 rounded px-2 py-1 text-sm">
                <option value="low">Low</option>
                <option value="medium">Medium</option>
                <option value="high">High</option>
              </select>
            </div>
          </div>

          <button
            @click="handleGenerate"
            :disabled="loading || !generateRequest.description"
            class="w-full bg-blue-600 text-white py-2 rounded font-medium text-sm hover:bg-blue-700 disabled:bg-gray-400"
          >
            {{ loading ? 'Generating...' : 'Generate Policy' }}
          </button>
        </div>

        <!-- Explain Form -->
        <div v-if="activeMode === 'explain'" class="space-y-3 border-t pt-3">
          <div>
            <div class="flex justify-between items-center mb-1">
              <label class="block text-xs font-medium text-gray-700">Policy XML to explain</label>
              <button
                v-if="policyStore.currentPolicy"
                @click="policyInput = policyStore.currentPolicy"
                class="text-xs text-blue-600 hover:text-blue-700"
              >
                Use editor policy
              </button>
            </div>
            <textarea
              v-model="policyInput"
              class="w-full border border-gray-300 rounded px-3 py-2 text-xs font-mono"
              rows="5"
              placeholder="<policies>...</policies>"
            ></textarea>
          </div>

          <button
            @click="handleExplain"
            :disabled="loading || !policyInput.trim()"
            class="w-full bg-blue-600 text-white py-2 rounded font-medium text-sm hover:bg-blue-700 disabled:bg-gray-400"
          >
            {{ loading ? 'Analyzing...' : 'Explain Policy' }}
          </button>
        </div>

        <!-- Improve Form -->
        <div v-if="activeMode === 'improve'" class="space-y-3 border-t pt-3">
          <div>
            <div class="flex justify-between items-center mb-1">
              <label class="block text-xs font-medium text-gray-700">Policy XML to improve</label>
              <button
                v-if="policyStore.currentPolicy"
                @click="policyInput = policyStore.currentPolicy"
                class="text-xs text-green-600 hover:text-green-700"
              >
                Use editor policy
              </button>
            </div>
            <textarea
              v-model="policyInput"
              class="w-full border border-gray-300 rounded px-3 py-2 text-xs font-mono"
              rows="5"
              placeholder="<policies>...</policies>"
            ></textarea>
          </div>

          <div>
            <label class="block text-xs font-medium text-gray-700 mb-1">What would you like to improve?</label>
            <textarea
              v-model="improveRequirements"
              class="w-full border border-gray-300 rounded px-3 py-2 text-sm"
              rows="2"
              placeholder="E.g., Add better error handling and tighten security"
            ></textarea>
          </div>

          <button
            @click="handleImprove"
            :disabled="loading || !policyInput.trim()"
            class="w-full bg-green-600 text-white py-2 rounded font-medium text-sm hover:bg-green-700 disabled:bg-gray-400"
          >
            {{ loading ? 'Improving...' : 'Improve Policy' }}
          </button>
        </div>

        <!-- Result -->
        <div v-if="result" class="border-t pt-3 space-y-2">
          <div class="flex justify-between items-center">
            <h3 class="text-sm font-semibold text-gray-700">Result</h3>
            <button @click="copyResult" class="text-xs text-purple-600 hover:text-purple-700">
              Copy
            </button>
          </div>
          <div class="bg-gray-50 p-3 rounded text-xs overflow-x-auto">
            <pre class="whitespace-pre-wrap">{{ result }}</pre>
          </div>

          <!-- AI output is checked by the same validator the gateway uses before anyone trusts it -->
          <div v-if="resultValidation" class="rounded border p-2 text-xs"
               :class="resultValidation.isValid ? 'border-emerald-200 bg-emerald-50 text-emerald-800' : 'border-red-200 bg-red-50 text-red-800'">
            <div class="font-semibold">
              {{ resultValidation.isValid ? 'Validated: no errors' : `Validation failed: ${resultValidation.errors.length} error(s)` }}
              <span v-if="resultValidation.warnings.length" class="font-normal"> · {{ resultValidation.warnings.length }} warning(s)</span>
              <span class="ml-1 font-normal text-gray-500" title="Checked with APIM policy rules: XML, placement, required attributes, and every C# expression compiled against the APIM allow-list. Validated against the project loaded in the local gateway when one is loaded.">(i)</span>
            </div>
            <ul class="mt-1 space-y-0.5">
              <li v-for="(e, i) in resultValidation.errors.slice(0, 6)" :key="'e' + i">L{{ e.line }}: {{ e.message }}</li>
              <li v-for="(w, i) in resultValidation.warnings.slice(0, 3)" :key="'w' + i" class="text-amber-700">L{{ w.line }}: {{ w.message }}</li>
            </ul>
          </div>
          <div v-if="resultValidation && activeMode === 'generate'" class="flex gap-2">
            <button
              class="flex-1 rounded bg-blue-600 px-3 py-1.5 text-xs font-semibold text-white hover:bg-blue-700 disabled:opacity-50"
              :disabled="!resultValidation.isValid && !confirmInvalid"
              @click="openInEditor"
            >Open in Policy Editor</button>
            <label v-if="!resultValidation.isValid" class="flex items-center gap-1 text-[11px] text-gray-600">
              <input v-model="confirmInvalid" type="checkbox" /> open anyway
            </label>
          </div>
        </div>

        <div v-if="loading && jobsOf('ai-chat').length" class="flex items-center gap-3 border-t pt-3 text-xs text-gray-600">
          <span class="running-job__spin" aria-hidden="true"></span>
          <span class="flex-1">Porter is on it. You can close this or go to another page.</span>
          <button type="button" class="font-semibold text-blue-600 hover:underline" @click="stopJob(jobsOf('ai-chat')[0].id)">Stop</button>
        </div>

        <!-- Error -->
        <div v-if="error" class="bg-red-50 border border-red-200 rounded p-3 text-sm">
          <p class="text-red-800">{{ error }}</p>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { ChatBubbleLeftRightIcon } from '@heroicons/vue/24/outline'
import PorterBot from '@/components/PorterBot.vue'
import { porter, portersOut } from '@/services/porter'
import { ref, reactive, watch } from 'vue'
import { useRouter } from 'vue-router'
import { activeAi, aiAssistant, refreshAi } from '@/services/ai-assistant'
import { usePolicyStore } from '@/stores/policy'
import { gatewayApi, type ValidationResultDto } from '@/services/gateway'
import { errorText } from '@/services/settings'
import { jobEnded, jobResult, jobsOf, markSeen, openers, stopJob, usePageJobs, wasStopped, type Job } from '@/services/jobs'

const policyStore = usePolicyStore()
const router = useRouter()
const resultValidation = ref<ValidationResultDto | null>(null)
const confirmInvalid = ref(false)

/** Wrap a bare section snippet so it can be validated as a full policy document. */
function asPolicyDocument(xml: string, section: string): string {
  const trimmed = xml.trim().replace(/^```(?:xml)?\s*/i, '').replace(/```\s*$/, '').trim()
  if (/^<(policies|fragment)[\s>]/.test(trimmed)) return trimmed
  const sections = ['inbound', 'backend', 'outbound', 'on-error']
  return '<policies>\n' + sections.map(s => `  <${s}>\n    <base />${s === section ? '\n' + trimmed : ''}\n  </${s}>`).join('\n') + '\n</policies>'
}

async function validateResult(section: string) {
  resultValidation.value = null
  confirmInvalid.value = false
  const xml = asPolicyDocument(result.value, section)
  if (!xml.includes('<')) return
  result.value = xml
  try {
    resultValidation.value = await gatewayApi.validate(xml)
  } catch {
    resultValidation.value = { isValid: false, errors: [{ line: 0, column: 0, message: 'Validation service unavailable — not checked.', severity: 'error' }], warnings: [] }
  }
}

function openInEditor() {
  policyStore.setCurrentPolicy(result.value)
  showPanel.value = false
  router.push('/editor')
}

const showPanel = ref(false)
const activeMode = ref<'generate' | 'explain' | 'improve' | null>(null)
const loading = ref(false)
watch(loading, on => porter(on ? 'busy' : 'calm'))
const result = ref('')
const error = ref('')
const policyInput = ref('')
const improveRequirements = ref('')

const generateRequest = reactive({
  description: '',
  policyType: 'inbound' as 'inbound' | 'backend' | 'outbound' | 'on-error',
  securityLevel: 'medium' as 'low' | 'medium' | 'high'
})

watch(showPanel, open => { if (open) refreshAi().catch(() => { error.value = "Can't reach the studio's server." }) })

function openSettings() {
  showPanel.value = false
  router.push('/settings?tab=ai')
}

async function handleGenerate() {
  loading.value = true
  error.value = ''
  result.value = ''

  try {
    sessionStorage.setItem('porter-section', generateRequest.policyType)
    const response = await aiAssistant.generatePolicy(generateRequest)
    result.value = response.policyXml
    await validateResult(generateRequest.policyType)
  } catch (err: any) {
    if (!wasStopped(err)) error.value = err.message || 'Failed to generate policy'
  } finally {
    loading.value = false
  }
}

async function handleExplain() {
  loading.value = true
  error.value = ''
  result.value = ''
  resultValidation.value = null

  try {
    result.value = await aiAssistant.explainPolicy(policyInput.value)
  } catch (err: any) {
    if (!wasStopped(err)) error.value = err.message || 'Failed to explain policy'
  } finally {
    loading.value = false
  }
}

async function handleImprove() {
  loading.value = true
  error.value = ''
  result.value = ''
  resultValidation.value = null

  try {
    result.value = await aiAssistant.improvePolicy(
      policyInput.value,
      improveRequirements.value.trim() || 'Apply security, performance, and best-practice improvements'
    )
  } catch (err: any) {
    if (!wasStopped(err)) error.value = err.message || 'Failed to improve policy'
  } finally {
    loading.value = false
  }
}

/** An answer asked for before a reload, or opened from the Jobs page. */
async function resume(job: Job) {
  if (loading.value) return
  activeMode.value = /generate/.test(job.title) ? 'generate' : /improve/.test(job.title) ? 'improve' : 'explain'
  loading.value = true
  error.value = ''
  result.value = ''
  resultValidation.value = null
  try {
    const { text } = await jobResult<{ text: string }>(await jobEnded(job))
    markSeen(job.id)
    if (activeMode.value === 'generate') {
      result.value = aiAssistant.parseResponse(text).policyXml
      await validateResult(sessionStorage.getItem('porter-section') ?? 'inbound')
    } else result.value = text
  } catch (err) {
    if (!wasStopped(err)) error.value = errorText(err)
  } finally {
    loading.value = false
  }
}
usePageJobs(['ai-chat'], resume, { shown: () => showPanel.value })
openers['ai-chat'] = job => { showPanel.value = true; resume(job) }

function copyResult() {
  navigator.clipboard.writeText(result.value)
}
</script>
