<template>
  <div v-if="shown.length" class="running-jobs" role="status">
    <div v-for="job in shown" :key="job.id" class="running-job">
      <span class="running-job__spin" aria-hidden="true"></span>
      <span class="min-w-0 flex-1">
        <span class="block truncate font-bold" :title="job.title">{{ job.title }}</span>
        <span class="block text-xs opacity-75">{{ job.progress ? job.progress + ', ' : '' }}{{ duration(job, now) }}. Carries on if you leave this page.</span>
      </span>
      <button v-if="job.canCancel" type="button" class="btn btn-secondary text-sm" @click="stopJob(job.id)">Stop</button>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { duration, jobsOf, stopJob, useClock } from '@/services/jobs'

const props = defineProps<{ kinds: string[] }>()
const now = useClock()
// Quick work would only flash by
const shown = computed(() => jobsOf(...props.kinds).filter(j => now.value - Date.parse(j.startedAt) > 1000))
</script>
