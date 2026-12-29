<template>
  <div ref="editorContainer" class="monaco-editor-container w-full h-full" />
</template>

<script setup lang="ts">
import { ref, onMounted, onUnmounted, watch } from 'vue'
import * as monaco from 'monaco-editor'
import { isDark } from '@/services/theme'

// The editor's own colours, so that it sits on a card without a seam
monaco.editor.defineTheme('studio-light', {
  base: 'vs', inherit: true,
  rules: [{ token: 'tag', foreground: '1b5a41' }, { token: 'attribute.name', foreground: '8f5e00' }, { token: 'attribute.value', foreground: '185fa2' }, { token: 'comment', foreground: '66756b' }],
  colors: { 'editor.background': '#ffffff', 'editorLineNumber.foreground': '#94a398', 'editorLineNumber.activeForeground': '#1b5a41', 'editor.lineHighlightBackground': '#f5f8f2', 'editor.selectionBackground': '#ddf58a', 'editorCursor.foreground': '#1b5a41' }
})
monaco.editor.defineTheme('studio-dark', {
  base: 'vs-dark', inherit: true,
  rules: [{ token: 'tag', foreground: '9df0c0' }, { token: 'attribute.name', foreground: 'ffd067' }, { token: 'attribute.value', foreground: '98ccf6' }, { token: 'comment', foreground: '8fa898' }],
  colors: { 'editor.background': '#0f2118', 'editorLineNumber.foreground': '#5f7a69', 'editorLineNumber.activeForeground': '#d2ff4f', 'editor.lineHighlightBackground': '#14281d', 'editor.selectionBackground': '#47601a', 'editorCursor.foreground': '#d2ff4f' }
})

interface Props {
  modelValue: string
  language?: string
  theme?: string
  readonly?: boolean
  options?: monaco.editor.IStandaloneEditorConstructionOptions
}

const props = withDefaults(defineProps<Props>(), {
  language: 'xml',
  readonly: false,
  options: () => ({})
})

const emit = defineEmits<{
  (e: 'update:modelValue', value: string): void
  (e: 'change', value: string): void
}>()

const editorContainer = ref<HTMLElement | null>(null)
let editor: monaco.editor.IStandaloneCodeEditor | null = null

onMounted(() => {
  if (!editorContainer.value) return

  // Configure XML language
  monaco.languages.register({ id: 'xml' })
  
  // Create editor
  editor = monaco.editor.create(editorContainer.value, {
    value: props.modelValue,
    language: props.language,
    theme: props.theme ?? (isDark.value ? 'studio-dark' : 'studio-light'),
    readOnly: props.readonly,
    automaticLayout: true,
    minimap: { enabled: true },
    scrollBeyondLastLine: false,
    fontSize: 14,
    lineNumbers: 'on',
    folding: true,
    formatOnPaste: true,
    formatOnType: true,
    ...props.options
  })

  // Listen to content changes
  editor.onDidChangeModelContent(() => {
    if (editor) {
      const value = editor.getValue()
      emit('update:modelValue', value)
      emit('change', value)
    }
  })
})

watch(isDark, dark => { if (!props.theme) monaco.editor.setTheme(dark ? 'studio-dark' : 'studio-light') })

// Watch for external changes
watch(() => props.modelValue, (newValue) => {
  if (editor && editor.getValue() !== newValue) {
    editor.setValue(newValue)
  }
})

watch(() => props.language, (newLanguage) => {
  if (editor) {
    const model = editor.getModel()
    if (model) {
      monaco.editor.setModelLanguage(model, newLanguage)
    }
  }
})

onUnmounted(() => {
  editor?.dispose()
})

// Expose methods
defineExpose({
  focus: () => editor?.focus(),
  getEditor: () => editor
})
</script>

<style scoped>
.monaco-editor-container {
  min-height: 400px;
}
</style>
