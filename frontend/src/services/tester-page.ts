import { reactive, ref } from 'vue'
import { newRequest, type Collection, type SavedRequest, type TesterRequest, type TestResult } from '@/services/tester'

// What is open in the API Tester. Kept here so leaving the page and coming back finds it as it was.

export interface RunItem { request: Pick<SavedRequest, 'id' | 'name' | 'method' | 'url'>; result?: TestResult; sending?: boolean }
export interface CollectionRun { jobId: string; name: string; collection: Collection | null; running: boolean; stopped: boolean; items: RunItem[] }

export const request = reactive<TesterRequest>({
  ...newRequest(),
  mode: localStorage.getItem('api-tester-mode') === 'gateway' ? 'gateway' : 'direct'
})
export const response = ref<TestResult | null>(null)
export const error = ref<string | null>(null)
export const loaded = ref<{ collection: Collection; saved: SavedRequest } | null>(null)
export const run = ref<CollectionRun | null>(null)
/** The address as typed: the server masks keys in the one it returns. */
export const sent = { url: '' }
