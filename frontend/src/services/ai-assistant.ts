import axios from 'axios'
import { computed, ref } from 'vue'
import { jobPost, wasStopped } from '@/services/jobs'
import { errorText } from '@/services/settings'

export interface PolicyGenerationRequest {
  description: string
  policyType: 'inbound' | 'backend' | 'outbound' | 'on-error'
  apiContext?: string
  securityLevel?: 'low' | 'medium' | 'high'
  additionalRequirements?: string
}

export interface PolicyGenerationResponse {
  policyXml: string
  explanation: string
  prerequisites: string[]
  securityNotes: string[]
}

export type AiProviderId = 'claude' | 'openai' | 'azure' | 'ollama'

export interface AiProviderInfo {
  id: AiProviderId
  model: string
  baseUrl: string
  apiVersion: string
  /** The key itself is never returned */
  hasKey: boolean
  keySetAt: string | null
  configured: boolean
}

export interface AiSettings { active: AiProviderId | null; providers: AiProviderInfo[] }

/** key: undefined = keep the saved one, '' = remove it */
export interface AiProviderInput { model?: string; baseUrl?: string; apiVersion?: string; key?: string }

// The studio's own API holds the keys and calls the provider (AiController).
const api = axios.create({ baseURL: '/api/ai' })

export const aiApi = {
  get: async () => (await api.get<AiSettings>('')).data,
  save: async (id: AiProviderId, input: AiProviderInput) => (await api.put<AiSettings>(`/${id}`, input)).data,
  remove: async (id: AiProviderId) => (await api.delete<AiSettings>(`/${id}`)).data,
  test: async (id: AiProviderId, input: AiProviderInput) => (await jobPost<{ message: string }>(api, `/${id}/test`, input)).message,
  models: async (id: AiProviderId, input: AiProviderInput) => (await api.post<{ models: string[] }>(`/${id}/models`, input)).data.models
}

export const aiSettings = ref<AiSettings | null>(null)
export const activeAi = computed(() => aiSettings.value?.providers.find(p => p.id === aiSettings.value?.active && p.configured) ?? null)

const OLD_KEY = 'apim-ai-config'

export async function refreshAi() {
  aiSettings.value = await aiApi.get()
  // Earlier versions kept the key in this browser's storage: hand it to the studio, then delete it here
  const old = localStorage.getItem(OLD_KEY)
  if (!old) return
  let config: { provider?: string; apiKey?: string; model?: string; baseURL?: string; apiVersion?: string } = {}
  try { config = JSON.parse(old) ?? {} } catch { /* unreadable, so nothing to keep */ }
  if (config.apiKey && !aiSettings.value.active) {
    try {
      aiSettings.value = await aiApi.save(config.provider === 'azure' ? 'azure' : 'openai', {
        key: config.apiKey, model: config.model, baseUrl: config.baseURL, apiVersion: config.apiVersion
      })
    } catch { return /* incomplete, so leave it for another try */ }
  }
  localStorage.removeItem(OLD_KEY)
}

class AIAssistantService {
  private async ask(system: string, prompt: string, task: string): Promise<string> {
    try {
      return (await jobPost<{ text: string }>(api, '/chat', { system, prompt, task })).text
    } catch (error) {
      throw wasStopped(error) ? error : new Error(errorText(error))
    }
  }

  private buildPolicyPrompt(request: PolicyGenerationRequest): string {
    return `Generate an Azure API Management policy fragment based on the following requirements:

Description: ${request.description}
Policy Type: ${request.policyType}
API Context: ${request.apiContext || 'General purpose API'}
Security Level: ${request.securityLevel || 'medium'}
Additional Requirements: ${request.additionalRequirements || 'None'}

Please provide:
1. A complete XML policy fragment that follows Azure APIM policy syntax
2. A brief explanation of what the policy does
3. Any prerequisites or dependencies
4. Security considerations

Format your response as:
POLICY_FRAGMENT:
[XML policy here - make sure it's valid APIM policy XML]

EXPLANATION:
[Brief explanation of the policy]

PREREQUISITES:
- [Prerequisite 1]
- [Prerequisite 2]

SECURITY_NOTES:
- [Security note 1]
- [Security note 2]`
  }

  public async generatePolicy(request: PolicyGenerationRequest): Promise<PolicyGenerationResponse> {
    return this.parseResponse(await this.ask(
      'You are an expert in Azure API Management policies. You help developers create secure, efficient, and best-practice APIM policy fragments. Always provide valid XML that follows APIM policy syntax.',
      this.buildPolicyPrompt(request),
      'generate a policy'
    ))
  }

  public parseResponse(content: string): PolicyGenerationResponse {
    // Extract policy XML. Smaller models often skip the headings, so fall back to a code block, then the whole answer
    const policyMatch = content.match(/POLICY_FRAGMENT:?\**:?([\s\S]*?)(?=\**EXPLANATION:|$)/i)
    const section = policyMatch?.[1] ?? content
    const policyXml = (section.match(/```(?:xml)?\s*\n([\s\S]*?)```/i)?.[1] ?? section).trim()

    // Extract explanation
    const explanationMatch = content.match(/EXPLANATION:([\s\S]*?)(?=PREREQUISITES:|$)/i)
    const explanation = explanationMatch ? explanationMatch[1].trim() : ''

    // Extract prerequisites
    const prerequisitesMatch = content.match(/PREREQUISITES:([\s\S]*?)(?=SECURITY_NOTES:|$)/i)
    const prerequisitesText = prerequisitesMatch ? prerequisitesMatch[1].trim() : ''
    const prerequisites = prerequisitesText
      .split('\n')
      .map(line => line.replace(/^[-*]\s*/, '').trim())
      .filter(line => line.length > 0)

    // Extract security notes
    const securityMatch = content.match(/SECURITY_NOTES:([\s\S]*?)$/i)
    const securityText = securityMatch ? securityMatch[1].trim() : ''
    const securityNotes = securityText
      .split('\n')
      .map(line => line.replace(/^[-*]\s*/, '').trim())
      .filter(line => line.length > 0)

    return {
      policyXml,
      explanation,
      prerequisites,
      securityNotes
    }
  }

  public async explainPolicy(policyXml: string): Promise<string> {
    return this.ask(
      'You are an expert in Azure API Management policies. You help developers understand APIM policies by providing clear, concise explanations.',
      `Please explain the following Azure APIM policy in simple terms:

${policyXml}

Provide:
1. What this policy does
2. When to use it
3. Any potential issues or limitations`,
      'explain a policy'
    )
  }

  public async improvePolicy(policyXml: string, requirements: string): Promise<string> {
    return this.ask(
      'You are an expert in Azure API Management policies. You help developers improve their APIM policies for better security, performance, and best practices.',
      `Please improve the following Azure APIM policy based on these requirements:

Current Policy:
${policyXml}

Requirements:
${requirements}

Provide the improved policy XML with explanations of the changes.`,
      'improve a policy'
    )
  }
}

export const aiAssistant = new AIAssistantService()
