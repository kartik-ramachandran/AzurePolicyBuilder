<template>
  <span class="tip" tabindex="0" :aria-label="text">
    i
    <span class="tip__bubble" role="tooltip">{{ text }}</span>
  </span>
</template>

<script setup lang="ts">
defineProps<{ text: string }>()
</script>

<style scoped>
.tip {
  @apply relative inline-flex h-4 w-4 flex-none cursor-help select-none items-center justify-center rounded-full border border-slate-300 bg-white font-serif text-[10px] font-bold italic normal-case tracking-normal text-slate-500 outline-none transition hover:border-blue-400 hover:text-blue-600 focus-visible:ring-2 focus-visible:ring-blue-300;
}
.tip__bubble {
  @apply pointer-events-none invisible absolute bottom-[calc(100%+8px)] left-1/2 z-30 w-64 -translate-x-1/2 rounded-xl bg-slate-900 px-3 py-2.5 text-left font-sans text-xs font-medium not-italic leading-relaxed text-slate-100 opacity-0 shadow-xl transition duration-150;
}
.tip__bubble::after {
  content: "";
  @apply absolute left-1/2 top-full -translate-x-1/2 border-[6px] border-transparent border-t-slate-900;
}
.tip:hover .tip__bubble,
.tip:focus .tip__bubble {
  @apply visible opacity-100;
}
</style>
