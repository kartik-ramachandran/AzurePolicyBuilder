<template>
  <div class="jobs-page">
    <div class="page-hero">
      <div>
        <div class="page-kicker">Workspace</div>
        <h1 class="page-title">Jobs</h1>
        <p class="page-says">
          Everything done in this studio: who, what, when and how it ended. Slow work runs in the background, so you can leave its page and open the result from here.
        </p>
      </div>
      <a href="/api/jobs/export" download class="btn btn-secondary gap-2"><ArrowDownTrayIcon class="h-4 w-4" /> Download as CSV</a>
    </div>

    <nav class="page-tabs" aria-label="Which jobs">
      <button v-for="f in filters" :key="f.id" type="button" :aria-current="show === f.id ? 'page' : undefined" @click="show = f.id">
        {{ f.label }}<template v-if="f.id === 'running' && runningJobs.length"> ({{ runningJobs.length }})</template>
      </button>
    </nav>

    <div class="card">
      <div class="mb-4 flex flex-wrap items-center gap-3">
        <input v-model="search" type="search" class="input min-w-0 flex-1 basis-60" placeholder="Search actions, messages and people" aria-label="Search jobs" />
        <span class="text-sm text-slate-500" role="status">{{ total.toLocaleString() }} {{ total === 1 ? 'entry' : 'entries' }}</span>
      </div>

      <p v-if="error" class="rounded-xl bg-red-50 px-4 py-3 text-sm font-semibold text-red-700">{{ error }}</p>
      <p v-else-if="loaded && !jobs.length" class="py-10 text-center text-sm text-slate-500">{{ emptyText }}</p>

      <section v-for="day in days" :key="day.label" class="mb-5">
        <h2 class="jobs-day">{{ day.label }}</h2>
        <ul class="divide-y divide-slate-100">
          <li v-for="job in day.jobs" :key="job.id" class="job-row">
            <span :class="['job-status', `job-status--${job.status}`]">
              <span v-if="job.status === 'running'" class="running-job__spin" aria-hidden="true"></span>
              <component :is="icons[job.status]" v-else class="h-3.5 w-3.5" aria-hidden="true" />
              {{ statusWord[job.status] }}
            </span>
            <span class="min-w-0 flex-1">
              <span class="block break-words text-sm font-bold text-slate-900">{{ job.title }}</span>
              <span v-if="job.message || job.progress" :class="['block break-words text-xs', job.status === 'failed' ? 'text-red-700' : 'text-slate-600']">{{ job.progress ?? job.message }}</span>
              <span class="mt-0.5 block text-xs text-slate-500">
                {{ job.user }}, <time :datetime="job.startedAt" :title="new Date(job.startedAt).toLocaleString()">{{ time(job.startedAt) }}</time>, {{ job.status === 'running' ? 'running for' : 'took' }} {{ duration(job, now) }}<template v-if="job.background">, in the background</template>
              </span>
            </span>
            <span class="flex shrink-0 gap-2">
              <button v-if="job.status === 'running' && job.canCancel" type="button" class="btn btn-secondary text-sm" @click="stop(job)">Stop</button>
              <button v-if="canOpen(job)" type="button" class="btn btn-secondary text-sm" :aria-label="`Open ${job.title}`" @click="open(job)">Open</button>
            </span>
          </li>
        </ul>
      </section>

      <button v-if="jobs.length < total" type="button" class="btn btn-secondary w-full" @click="more">Show older</button>
      <p class="mt-4 text-xs text-slate-500">
        Passwords, keys and secret values are never written here. Entries can’t be edited or deleted in the app; the newest 20,000 are kept, and results of the newest 100 background jobs.
        Edits that only live in this browser, such as Project Builder drafts and API Tester collections, aren’t listed.
      </p>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ArrowDownTrayIcon, BoltSlashIcon, CheckIcon, NoSymbolIcon, XMarkIcon } from '@heroicons/vue/24/outline'
import { canOpen, duration, jobLink, jobsApi, openers, runningJobs, statusWord, stopJob, useClock, type Job } from '@/services/jobs'
import { errorText } from '@/services/settings'

const PAGE = 50
const route = useRoute()
const router = useRouter()
const now = useClock()

const filters = [{ id: 'all', label: 'All' }, { id: 'running', label: 'Running' }, { id: 'background', label: 'Background' }, { id: 'failed', label: 'Failed' }]
const icons = { done: CheckIcon, failed: XMarkIcon, cancelled: NoSymbolIcon, interrupted: BoltSlashIcon, running: CheckIcon }
const show = computed({
  get: () => filters.find(f => f.id === route.query.show)?.id ?? 'all',
  set: id => { router.replace({ query: { ...route.query, show: id === 'all' ? undefined : id } }) }
})
const search = ref('')
const jobs = ref<Job[]>([])
const total = ref(0)
const loaded = ref(false)
const error = ref('')
let wanted = PAGE
let turn = 0

const emptyText = computed(() => search.value.trim() ? 'Nothing matches that search.'
  : ({ all: 'Nothing yet. What you do in the studio shows up here.', running: 'Nothing is running.', background: 'No background jobs yet.', failed: 'Nothing has failed.' } as Record<string, string>)[show.value])

const dayOf = (iso: string) => {
  const d = new Date(iso)
  const days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(d).setHours(0, 0, 0, 0)) / 86_400_000)
  return days === 0 ? 'Today' : days === 1 ? 'Yesterday' : d.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' })
}
const time = (iso: string) => new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit' })
const days = computed(() => {
  const groups: Array<{ label: string; jobs: Job[] }> = []
  for (const j of jobs.value) {
    const label = dayOf(j.startedAt)
    if (groups[groups.length - 1]?.label !== label) groups.push({ label, jobs: [] })
    groups[groups.length - 1].jobs.push(j)
  }
  return groups
})

async function refresh() {
  const mine = ++turn
  try {
    const list: Job[] = []
    let count = 0
    do {
      const part = await jobsApi.list(show.value, search.value, list.length, Math.min(200, wanted - list.length))
      if (mine !== turn) return
      list.push(...part.jobs)
      count = part.total
      if (!part.jobs.length) break
    } while (list.length < Math.min(wanted, count))
    jobs.value = list
    total.value = count
    error.value = ''
  } catch (e) {
    if (mine === turn) error.value = errorText(e)
  }
  if (mine === turn) loaded.value = true
}

function more() { wanted += PAGE; refresh() }
async function stop(job: Job) { await stopJob(job.id); await refresh() }
function open(job: Job) {
  if (openers[job.kind]) openers[job.kind](job)
  else router.push(jobLink(job))
}

let typing = 0
let timer = 0
watch(show, () => { wanted = PAGE; refresh() })
watch(search, () => { window.clearTimeout(typing); typing = window.setTimeout(() => { wanted = PAGE; refresh() }, 250) })
watch(() => runningJobs.value.map(j => j.id + j.progress).join(), refresh)
onMounted(() => { refresh(); timer = window.setInterval(() => { if (!document.hidden) refresh() }, 5000) })
onBeforeUnmount(() => { turn++; window.clearInterval(timer); window.clearTimeout(typing) })
</script>
