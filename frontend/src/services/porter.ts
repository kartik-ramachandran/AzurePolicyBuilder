import { ref } from 'vue'

// How Porter, the studio's doorman, is feeling. Pages say what happened; he shows it.
export type PorterMood = 'calm' | 'happy' | 'busy' | 'worried'
export const porterMood = ref<PorterMood>('calm')
/** How many large Porters are showing, so that there is never a second one beside him. */
export const portersOut = ref(0)

let timer = 0
/** Sets his mood. It passes after "ms"; busy stays until something else happens. */
export function porter(mood: PorterMood, ms = 3200) {
  clearTimeout(timer)
  porterMood.value = mood
  if (mood === 'happy' || mood === 'worried') timer = window.setTimeout(() => { porterMood.value = 'calm' }, ms)
}
