import axios from 'axios'
import { jobPost } from '@/services/jobs'

// Local gateway + tooling API. Every route here lives in GatewayController / Program.cs (/gateway/*).
const api = axios.create({ baseURL: '/api/gateway', headers: { 'Content-Type': 'application/json' } })

export type SupportLevel = 'Native' | 'LocalState' | 'Emulated' | 'TraceOnly' | 'Structural' | 'Unsupported' | 'Unknown'

export interface WorkspaceOperation {
  name: string
  displayName: string
  method: string
  urlTemplate: string
  hasPolicy: boolean
}

export interface WorkspaceApi {
  name: string
  displayName: string
  path: string
  apiVersion: string | null
  subscriptionRequired: boolean
  versioning: string | null
  /** Path to call on the local gateway, including the version segment, e.g. /space/1.0 */
  gatewayPath: string
  serviceUrl: string | null
  serviceUrlOverridden: boolean
  hasPolicy: boolean
  operations: WorkspaceOperation[]
}

export interface WorkspaceNamedValue {
  name: string
  displayName: string
  secret: boolean
  /** Always null for secrets — the API never returns secret values */
  value: string | null
  hasValue: boolean
  overridden: boolean
  keyVault: boolean
}

export interface WorkspaceBackend {
  name: string
  title: string
  /** Effective URL the gateway will call (override > environment YAML > repo) */
  url: string | null
  repoUrl: string
  overridden: boolean
}

export interface Workspace {
  loaded: boolean
  name: string
  source: string | null
  loadedAt: string | null
  environment: string | null
  settings: { enforceSubscriptionKeys: boolean; allowManagedIdentity: boolean }
  /** e.g. http://localhost:5000/gateway — via the Vite proxy the browser uses /gateway */
  gatewayBaseUrl: string
  apis: WorkspaceApi[]
  products: Array<{ name: string; displayName: string; apis: string[]; hasPolicy: boolean }>
  fragments: Array<{ name: string; description: string }>
  namedValues: WorkspaceNamedValue[]
  backends: WorkspaceBackend[]
  /** key is masked (abcd••••wxyz) */
  subscriptions: Array<{ name: string; product: string | null; key: string }>
}

export interface EnvironmentApplied {
  applied: string
  apimServiceName: string | null
  namedValues: number
  backends: number
  publishedApis: string[]
  publishedProducts: string[]
}

export interface TraceEntry {
  depth: number
  section: string
  policy: string
  scope: string
  fragment: string | null
  line: number
  /** ok | skipped | error | warning | info */
  status: 'ok' | 'skipped' | 'error' | 'warning' | 'info'
  message: string
  startMs: number
  durationMs: number
  details: Record<string, string>
  support: SupportLevel | null
}

export interface HttpSnapshot {
  method: string
  url: string
  statusCode: number | null
  statusReason: string | null
  headers: Record<string, string>
  body: string | null
  durationMs: number | null
}

export interface GatewayTrace {
  id: string
  startedAt: string
  totalMs: number
  api: string | null
  operation: string | null
  product: string | null
  subscription: string | null
  incomingRequest: HttpSnapshot
  outboundCalls: HttpSnapshot[]
  finalResponse: HttpSnapshot
  entries: TraceEntry[]
  finalVariables: Record<string, string>
  warnings: string[]
  error: string | null
  /** Effective policy with <!-- from scope --> markers; secrets stay as {{references}} */
  effectivePolicyXml: string | null
}

export interface TraceSummary {
  id: string
  startedAt: string
  totalMs: number
  api: string | null
  operation: string | null
  method: string
  url: string
  status: number | null
  errors: number
  warnings: number
}

export interface EffectivePolicyStep {
  section: string
  depth: number
  policy: string
  scope: string | null
  fragment: string | null
  support: SupportLevel
  note: string | null
}

export interface EffectivePolicyResult {
  xml: string
  annotated: string
  scopeChain: string[]
  usedFragments: string[]
  missingFragments: string[]
  usedNamedValues: string[]
  missingNamedValues: string[]
  errors: string[]
  steps: EffectivePolicyStep[]
}

export interface ExpressionDiagnostic {
  severity: 'error' | 'warning'
  line: number
  column: number
  message: string
}

export interface ExpressionRunResult {
  success: boolean
  type?: string
  value?: string
  allowedAsVariable?: boolean
  trace?: string[]
  runtimeError?: string
  diagnostics: ExpressionDiagnostic[]
}

export interface ExpressionRunRequest {
  expression: string
  request?: {
    method?: string
    url?: string
    headers?: Record<string, string>
    body?: string
    matchedParameters?: Record<string, string>
  }
  variables?: Record<string, string>
  responseStatus?: number
  responseBody?: string
}

export interface ValidationIssue {
  line: number
  column: number
  message: string
  severity: 'error' | 'warning'
}

export interface ValidationResultDto {
  isValid: boolean
  errors: ValidationIssue[]
  warnings: ValidationIssue[]
}

export interface ValidateAllResult {
  documents: number
  invalid: number
  errors: number
  warnings: number
  results: Array<{ where: string; isValid: boolean; errors: ValidationIssue[]; warnings: ValidationIssue[] }>
}

export interface CoverageRow {
  policy: string
  uses: number
  documents: number
  support: SupportLevel
  note: string
  where: string[]
}

export interface CoverageResult {
  policies: CoverageRow[]
  totalUses: number
  runnableUses: number
  unsupported: string[]
}

export interface FragmentUsage {
  fragment: string
  exists: boolean
  /** "api:<name>", "operation:<api>/<op>", "product:<name>", "global", "fragment:<name>" */
  usedBy: string[]
  /** Fragments this fragment includes */
  includes: string[]
}

export interface FileChange {
  path: string
  status: 'added' | 'modified' | 'deleted' | 'unchanged'
  before: string | null
  after: string | null
  linesAdded: number
  linesRemoved: number
}

export interface ExportDiff {
  targetFolder: string
  targetExists: boolean
  changes: FileChange[]
  added: number
  modified: number
  deleted: number
  unchanged: number
}

export interface DriftItem {
  kind: string
  name: string
  status: 'only-local' | 'only-live' | 'changed'
  fields: string[]
  local: string | null
  live: string | null
}

export interface DriftReport {
  serviceName: string
  comparedAt: string
  items: DriftItem[]
  inSync: number
  notes: string[]
}

export const gatewayApi = {
  async workspace(): Promise<Workspace> {
    return (await api.get<Workspace>('/workspace')).data
  },
  /** Load an APIOps folder (e.g. C:\Code\contoso-apim\Global), optionally applying configuration.<env>.yaml */
  async loadFolder(path: string, configurationYamlPath?: string): Promise<Workspace> {
    return jobPost<Workspace>(api, '/workspace/load-folder', { path, configurationYamlPath })
  },
  async loadProject(project: unknown): Promise<Workspace> {
    return (await api.post<Workspace>('/workspace/load-project', project)).data
  },
  async project(): Promise<any> {
    return (await api.get('/workspace/project')).data
  },
  async applyEnvironment(configurationYamlPath?: string, yaml?: string): Promise<EnvironmentApplied> {
    return (await api.post<EnvironmentApplied>('/workspace/environment', { configurationYamlPath, yaml })).data
  },
  /** Empty string removes an override */
  async setOverrides(changes: { namedValues?: Record<string, string>; backends?: Record<string, string>; serviceUrls?: Record<string, string> }): Promise<Workspace> {
    return (await api.put<Workspace>('/workspace/overrides', changes)).data
  },
  async setSettings(settings: { enforceSubscriptionKeys?: boolean; allowManagedIdentity?: boolean }): Promise<Workspace> {
    return (await api.put<Workspace>('/workspace/settings', settings)).data
  },
  /** Returns the full key once — it is masked everywhere else */
  async addSubscription(name: string, product?: string, key?: string): Promise<{ name: string; product: string | null; key: string }> {
    return (await api.post('/workspace/subscriptions', { name, product, key })).data
  },
  async deleteSubscription(name: string): Promise<void> {
    await api.delete(`/workspace/subscriptions/${encodeURIComponent(name)}`)
  },
  async resetState(): Promise<void> {
    await api.post('/state/reset')
  },
  async traces(): Promise<TraceSummary[]> {
    return (await api.get<TraceSummary[]>('/traces')).data
  },
  async trace(id: string): Promise<GatewayTrace> {
    return (await api.get<GatewayTrace>(`/traces/${id}`)).data
  },
  async effectivePolicy(apiName: string, operation?: string, product?: string): Promise<EffectivePolicyResult> {
    return (await api.get<EffectivePolicyResult>('/effective-policy', { params: { api: apiName, operation, product } })).data
  },
  async runExpression(request: ExpressionRunRequest): Promise<ExpressionRunResult> {
    return (await api.post<ExpressionRunResult>('/expression/run', request)).data
  },
  /** Validates with the loaded project as context (unknown fragments/backends/named values) */
  async validate(xml: string): Promise<ValidationResultDto> {
    return (await api.post<ValidationResultDto>('/validate', { xml })).data
  },
  async validateAll(): Promise<ValidateAllResult> {
    return (await api.get<ValidateAllResult>('/validate-all')).data
  },
  async coverage(): Promise<CoverageResult> {
    return (await api.get<CoverageResult>('/coverage')).data
  },
  async fragmentUsage(): Promise<FragmentUsage[]> {
    return (await api.get<FragmentUsage[]>('/fragments/usage')).data
  },
  /** Read-only comparison with a live APIM instance (GET calls only) */
  async drift(request: { subscriptionId: string; resourceGroup: string; serviceName: string; configurationYamlPath?: string }): Promise<DriftReport> {
    return jobPost<DriftReport>(api, '/drift', request)
  },
  async exportDiff(targetFolder: string, includeContent = false, detectDeletes = false): Promise<ExportDiff> {
    return jobPost<ExportDiff>(api, '/export/diff', { targetFolder, includeContent, detectDeletes })
  },
  /** Writes files into a git checkout. Never commits. */
  async exportWrite(targetFolder: string, paths?: string[], applyDeletes = false): Promise<ExportDiff> {
    return jobPost<ExportDiff>(api, '/export/write', { targetFolder, paths, applyDeletes })
  }
}

/** Colour + label for a support level, shared by every view that shows one. */
export const supportMeta: Record<SupportLevel, { label: string; tone: string; explain: string }> = {
  Native: { label: 'Runs as in APIM', tone: 'bg-emerald-50 text-emerald-700 border-emerald-200', explain: 'Executed locally with the same behaviour as the APIM gateway.' },
  LocalState: { label: 'Local state', tone: 'bg-sky-50 text-sky-700 border-sky-200', explain: 'Runs for real, but counters/cache live on this machine only — they reset and aren’t shared with APIM.' },
  Emulated: { label: 'Emulated', tone: 'bg-amber-50 text-amber-700 border-amber-200', explain: 'Approximated locally. Managed identity uses your az login / VS sign-in instead of the gateway identity.' },
  TraceOnly: { label: 'Trace only', tone: 'bg-violet-50 text-violet-700 border-violet-200', explain: 'Shown in the trace; nothing is sent to Event Hubs / App Insights.' },
  Structural: { label: 'Structural', tone: 'bg-slate-50 text-slate-600 border-slate-200', explain: 'Part of another policy (when/otherwise/base).' },
  Unsupported: { label: 'Not emulated', tone: 'bg-rose-50 text-rose-700 border-rose-200', explain: 'Valid APIM but skipped locally — test it in UAT.' },
  Unknown: { label: 'Unknown', tone: 'bg-rose-50 text-rose-700 border-rose-200', explain: 'Not a policy the studio recognises.' }
}
