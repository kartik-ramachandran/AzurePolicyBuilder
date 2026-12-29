<template>
  <div>
    <p v-if="!result.passed" class="mb-4 rounded-xl border border-red-200 bg-red-50 px-3 py-2 text-sm font-semibold text-red-700">{{ result.reason }}</p>
    <template v-if="result.status">
      <div class="mb-4 border-b border-gray-200">
        <nav class="flex gap-6">
          <button
            v-for="t in ['Body', 'Headers']"
            :key="t"
            type="button"
            :class="['border-b-2 pb-2 text-sm font-medium', tab === t ? 'border-primary-500 text-primary-600' : 'border-transparent text-gray-500 hover:text-gray-700']"
            @click="tab = t"
          >{{ t }}</button>
        </nav>
      </div>
      <div v-if="tab === 'Body'" class="max-h-[34rem] overflow-auto rounded bg-gray-50 p-4">
        <pre class="text-sm">{{ body }}</pre>
      </div>
      <dl v-else class="space-y-2 text-sm">
        <div v-for="(value, key) in result.detail?.headers" :key="key" class="flex flex-col gap-x-3 border-b pb-2 sm:flex-row">
          <dt class="shrink-0 font-semibold sm:w-56">{{ key }}</dt>
          <dd class="min-w-0 break-words text-gray-700">{{ value }}</dd>
        </div>
      </dl>
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { formatBody, type TestResult } from '@/services/tester'

const props = defineProps<{ result: TestResult }>()
const tab = ref('Body')
const body = computed(() => formatBody(props.result))
</script>
