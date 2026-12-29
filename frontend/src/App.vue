<template>
  <div id="app" class="app-shell min-h-screen">
    <a href="#main" class="skip-link">Skip to the page</a>

    <aside class="sidebar hidden xl:flex">
      <router-link to="/" class="brand-lockup">
        <span class="brand-mark">
          <PorterMark />
        </span>
        <span class="min-w-0">
          <span class="brand-eyebrow">Azure APIM</span>
          <span class="brand-name">Policy Studio</span>
        </span>
      </router-link>

      <nav class="sidebar-nav" aria-label="Main navigation">
        <div v-for="group in navGroups" :key="group.label" class="nav-group">
          <p class="nav-label">{{ group.label }}</p>
          <router-link
            v-for="item in group.items"
            :key="item.to"
            :to="item.to"
            class="nav-item"
            active-class="nav-item--active"
          >
            <component :is="item.icon" class="h-[18px] w-[18px] shrink-0" />
            <span class="truncate">{{ item.label }}</span>
            <span v-if="item.badge" class="nav-badge">{{ item.badge }}</span>
            <ChevronRightIcon v-else class="nav-chevron h-4 w-4" />
          </router-link>
        </div>
      </nav>

      <div class="sidebar-footer">
        <router-link v-for="item in footerItems" :key="item.to" :to="item.to" class="nav-item" active-class="nav-item--active">
          <component :is="item.icon" class="h-[18px] w-[18px] shrink-0" />
          <span class="truncate">{{ item.label }}</span>
          <span v-if="item.to === '/jobs' && runningJobs.length" class="nav-badge">{{ runningJobs.length }} running</span>
          <ChevronRightIcon v-else class="nav-chevron h-4 w-4" />
        </router-link>
        <div class="flex items-center justify-between px-1 text-[11px] font-semibold text-slate-500">
          <span>Policy Studio</span>
          <span>v0.1</span>
        </div>
      </div>
    </aside>

    <div class="app-column min-w-0 xl:pl-[17.5rem]">
      <StageBackdrop />
      <header class="mobile-header xl:hidden">
        <router-link to="/" class="flex items-center gap-3" @click="mobileMenuOpen = false">
          <span class="brand-mark h-10 w-10 rounded-xl">
            <PorterMark />
          </span>
          <span>
            <span class="brand-eyebrow">Azure APIM</span>
            <span class="block text-base font-extrabold tracking-tight text-white">Policy Studio</span>
          </span>
        </router-link>
        <span class="flex items-center gap-2">
          <button class="theme-button" type="button" :aria-label="isDark ? 'Switch to light' : 'Switch to dark'" @click="toggleTheme">
            <SunIcon v-if="isDark" class="h-5 w-5" /><MoonIcon v-else class="h-5 w-5" />
          </button>
          <button class="theme-button" type="button" aria-label="Toggle navigation" :aria-expanded="mobileMenuOpen" @click="mobileMenuOpen = !mobileMenuOpen">
          <XMarkIcon v-if="mobileMenuOpen" class="h-5 w-5" />
          <Bars3Icon v-else class="h-5 w-5" />
          </button>
        </span>
      </header>

      <div v-if="mobileMenuOpen" class="mobile-menu xl:hidden">
        <nav class="grid gap-1.5 sm:grid-cols-2">
          <router-link
            v-for="item in navItems"
            :key="item.to"
            :to="item.to"
            class="nav-item"
            active-class="nav-item--active"
            @click="mobileMenuOpen = false"
          >
            <component :is="item.icon" class="h-[18px] w-[18px]" />
            <span>{{ item.label }}</span>
            <span v-if="item.to === '/jobs' && runningJobs.length" class="nav-badge">{{ runningJobs.length }} running</span>
          </router-link>
        </nav>
      </div>

      <header class="context-bar hidden xl:flex" :class="{ 'context-bar--scrolled': scrolled }">
        <p class="context-trail">
          <component :is="currentItem.icon" class="h-[18px] w-[18px]" />
          <span>{{ currentGroup }}</span><ChevronRightIcon class="h-3 w-3" /><strong>{{ currentItem.label }}</strong>
        </p>
        <div class="flex items-center gap-2.5">
          <button type="button" class="command-pill" title="Search pages, operations, fragments, named values and templates" @click="palette?.show()">
            <MagnifyingGlassIcon class="h-4 w-4" />
            <span>Quick find</span>
            <kbd>{{ isMac ? '⌘' : 'Ctrl' }} K</kbd>
          </button>
          <button type="button" class="theme-button" :aria-label="isDark ? 'Switch to light' : 'Switch to dark'" :title="isDark ? 'Switch to light' : 'Switch to dark'" @click="toggleTheme">
            <SunIcon v-if="isDark" class="h-5 w-5" /><MoonIcon v-else class="h-5 w-5" />
          </button>
        </div>
      </header>

      <main id="main" class="app-content" tabindex="-1">
        <router-view v-slot="{ Component }">
          <transition name="page" mode="out-in">
            <component :is="Component" />
          </transition>
        </router-view>
      </main>
    </div>

    <JobNotices />
    <AIAssistant />
    <CommandPalette ref="palette" :pages="paletteItems" />
  </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch, type Component } from 'vue'
import { useRoute } from 'vue-router'
import {
  ArchiveBoxIcon,
  ArrowsRightLeftIcon,
  Bars3Icon,
  BookOpenIcon,
  ChevronRightIcon,
  ClipboardDocumentListIcon,
  CodeBracketIcon,
  Cog6ToothIcon,
  DocumentTextIcon,
  MagnifyingGlassIcon,
  MoonIcon,
  PaperAirplaneIcon,
  PuzzlePieceIcon,
  QueueListIcon,
  ServerStackIcon,
  ShareIcon,
  Square3Stack3DIcon,
  SunIcon,
  Squares2X2Icon,
  VariableIcon,
  WrenchScrewdriverIcon,
  XMarkIcon
} from '@heroicons/vue/24/outline'
import AIAssistant from '@/components/AIAssistant.vue'
import CommandPalette from '@/components/CommandPalette.vue'
import JobNotices from '@/components/JobNotices.vue'
import PorterMark from '@/components/PorterMark.vue'
import StageBackdrop from '@/components/StageBackdrop.vue'
import { checkJobs, runningJobs } from '@/services/jobs'
import { isDark, setTheme } from '@/services/theme'

const route = useRoute()
const mobileMenuOpen = ref(false)

interface NavItem {
  to: string
  label: string
  icon: Component
  badge?: string
}

const navGroups: Array<{ label: string; items: NavItem[] }> = [
  {
    label: 'Build',
    items: [
      { to: '/', label: 'Project Builder', icon: Squares2X2Icon },
      { to: '/templates', label: 'Templates', icon: ArchiveBoxIcon },
      { to: '/editor', label: 'Policy Editor', icon: CodeBracketIcon },
      { to: '/library', label: 'Library', icon: PuzzlePieceIcon }
    ]
  },
  {
    label: 'Run locally',
    items: [
      { to: '/gateway', label: 'Local Gateway', icon: ServerStackIcon, badge: 'New' },
      { to: '/traces', label: 'Traces', icon: QueueListIcon },
      { to: '/effective-policy', label: 'Effective Policy', icon: Square3Stack3DIcon },
      { to: '/expressions', label: 'Expressions', icon: VariableIcon }
    ]
  },
  {
    label: 'Ship',
    items: [
      { to: '/repo', label: 'Repo & Drift', icon: ArrowsRightLeftIcon },
      { to: '/fragment-map', label: 'Fragment Map', icon: ShareIcon }
    ]
  },
  {
    label: 'Explore & test',
    items: [
      { to: '/api-builder', label: 'API Builder', icon: WrenchScrewdriverIcon },
      { to: '/api-docs', label: 'API Docs', icon: BookOpenIcon },
      { to: '/api-tester', label: 'API Tester', icon: PaperAirplaneIcon }
    ]
  }
]

// These sit at the bottom of the sidebar, outside the groups, but still count for the mobile menu, palette and header
const footerItems: NavItem[] = [
  { to: '/jobs', label: 'Jobs', icon: ClipboardDocumentListIcon },
  { to: '/settings', label: 'Settings', icon: Cog6ToothIcon }
]
const navItems = [...navGroups.flatMap(group => group.items), ...footerItems]
const paletteItems = [...navGroups.flatMap(group => group.items.map(item => ({ to: item.to, label: item.label, group: group.label }))), ...footerItems.map(item => ({ to: item.to, label: item.label, group: 'Workspace' }))]
const palette = ref<InstanceType<typeof CommandPalette> | null>(null)
const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform)
const currentItem = computed(() => navItems.find(item => item.to === route.path) ?? { label: 'Policy Studio', icon: DocumentTextIcon })
const currentGroup = computed(() => navGroups.find(group => group.items.some(item => item.to === route.path))?.label ?? 'Workspace')

function toggleTheme(e: MouseEvent) {
  setTheme(isDark.value ? 'light' : 'dark', e.currentTarget as Element)
}

const scrolled = ref(false)
const onScroll = () => { scrolled.value = scrollY > 12 }
// Cards that can be picked light up under the pointer (see --mx in look.css)
const onPoint = (e: PointerEvent) => {
  const card = (e.target as Element | null)?.closest?.<HTMLElement>('.glow')
  if (!card) return
  const r = card.getBoundingClientRect()
  card.style.setProperty('--mx', `${e.clientX - r.left}px`)
  card.style.setProperty('--my', `${e.clientY - r.top}px`)
}
onMounted(() => {
  onScroll()
  checkJobs()
  // Another tab may have started something
  addEventListener('focus', checkJobs)
  addEventListener('scroll', onScroll, { passive: true })
  addEventListener('pointermove', onPoint, { passive: true })
})
onBeforeUnmount(() => {
  removeEventListener('focus', checkJobs)
  removeEventListener('scroll', onScroll)
  removeEventListener('pointermove', onPoint)
})

watch(() => route.path, () => {
  mobileMenuOpen.value = false
})
</script>
