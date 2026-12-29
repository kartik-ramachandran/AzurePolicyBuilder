import { ref } from 'vue'

// Light unless someone chooses otherwise; "auto" follows the computer.
// index.html sets the first value before anything is drawn, so the page never flashes.
export type ThemeChoice = 'light' | 'dark' | 'auto'
const night = matchMedia('(prefers-color-scheme: dark)')

function read(): ThemeChoice {
  try {
    const saved = localStorage.getItem('theme')
    if (saved === 'light' || saved === 'dark' || saved === 'auto') return saved
  } catch { /* storage blocked: light for this visit */ }
  return 'light'
}

export const themeChoice = ref<ThemeChoice>(read())
export const isDark = ref(false)

function apply() {
  isDark.value = themeChoice.value === 'dark' || (themeChoice.value === 'auto' && night.matches)
  document.documentElement.dataset.theme = isDark.value ? 'dark' : 'light'
}
apply()
night.addEventListener('change', apply)

/** Change the theme, spreading out from the element that asked for it. */
export function setTheme(next: ThemeChoice, from?: Element | null) {
  const root = document.documentElement
  const change = () => {
    themeChoice.value = next
    try { localStorage.setItem('theme', next) } catch { /* for this visit only */ }
    apply()
  }
  const start = (document as Document & { startViewTransition?: (cb: () => void) => { ready: Promise<void>; finished: Promise<void> } }).startViewTransition
  const willBeDark = next === 'dark' || (next === 'auto' && night.matches)
  if (!start || willBeDark === isDark.value || matchMedia('(prefers-reduced-motion: reduce)').matches) return change()

  const r = from?.getBoundingClientRect()
  const x = r ? r.left + r.width / 2 : innerWidth / 2
  const y = r ? r.top + r.height / 2 : 0
  const far = Math.hypot(Math.max(x, innerWidth - x), Math.max(y, innerHeight - y))
  root.classList.add('theming')
  const t = start.call(document, change)
  t.ready.then(() => root.animate(
    { clipPath: [`circle(0 at ${x}px ${y}px)`, `circle(${far}px at ${x}px ${y}px)`] },
    { duration: 650, easing: 'cubic-bezier(.16, 1, .3, 1)', pseudoElement: '::view-transition-new(root)' }
  )).catch(() => { /* the change still happened, only without the reveal */ })
  t.finished.finally(() => root.classList.remove('theming'))
}
