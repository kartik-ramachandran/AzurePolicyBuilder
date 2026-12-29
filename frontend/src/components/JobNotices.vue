<template>
  <div class="job-notices" role="status" aria-live="polite">
    <transition-group name="fade">
      <div v-for="job in notices" :key="job.id" class="job-notice" @mouseenter="hold(job.id)" @mouseleave="release(job.id)">
        <CheckCircleIcon v-if="job.status === 'done'" class="h-5 w-5 shrink-0 text-emerald-600" />
        <ExclamationTriangleIcon v-else class="h-5 w-5 shrink-0 text-red-600" />
        <span class="min-w-0 flex-1">
          <span class="block truncate text-sm font-bold text-slate-900" :title="job.title">{{ job.title }}</span>
          <span class="job-notice__text text-xs text-slate-600">{{ job.status === 'done' ? 'Finished. ' : 'Failed. ' }}{{ job.message }}</span>
        </span>
        <button v-if="canOpen(job)" type="button" class="btn btn-secondary text-sm" @click="open(job)">Open</button>
        <button type="button" class="shrink-0 p-1 text-slate-500 hover:text-slate-900" aria-label="Dismiss" @click="dismissNotice(job.id)"><XMarkIcon class="h-4 w-4" /></button>
      </div>
    </transition-group>
  </div>
</template>

<script setup lang="ts">
import { onBeforeUnmount, watch } from 'vue'
import { useRouter } from 'vue-router'
import { CheckCircleIcon, ExclamationTriangleIcon, XMarkIcon } from '@heroicons/vue/24/outline'
import { canOpen, dismissNotice, jobLink, notices, openers, type Job } from '@/services/jobs'

const router = useRouter()
const timers = new Map<string, number>()
const hold = (id: string) => { window.clearTimeout(timers.get(id)); timers.delete(id) }
const release = (id: string) => { hold(id); timers.set(id, window.setTimeout(() => dismissNotice(id), 12_000)) }
watch(notices, list => { for (const j of list) if (!timers.has(j.id)) release(j.id) })
onBeforeUnmount(() => timers.forEach(t => window.clearTimeout(t)))

function open(job: Job) {
  dismissNotice(job.id)
  if (openers[job.kind]) openers[job.kind](job)
  else router.push(jobLink(job))
}
</script>
