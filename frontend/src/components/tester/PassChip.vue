<template>
  <span :class="['inline-flex min-w-[4.6rem] shrink-0 items-center gap-1 rounded-full px-2 py-0.5 text-xs font-bold', passed ? 'bg-green-100 text-green-700' : 'bg-red-100 text-red-700']">
    <svg class="h-3 w-3" fill="none" stroke="currentColor" viewBox="0 0 24 24" aria-hidden="true">
      <path stroke-linecap="round" stroke-linejoin="round" stroke-width="3" :d="passed ? 'M5 13l4 4L19 7' : 'M6 18L18 6M6 6l12 12'" />
    </svg>{{ passed ? 'Passed' : 'Failed' }}
  </span>
</template>

<script setup lang="ts">
defineProps<{ passed: boolean }>()
</script>
