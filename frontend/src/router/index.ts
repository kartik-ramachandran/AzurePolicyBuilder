import { createRouter, createWebHistory } from 'vue-router'
import ProjectBuilder from '@/views/ProjectBuilder.vue'
import PolicyEditor from '@/views/PolicyEditor.vue'
import TemplateLibrary from '@/views/TemplateLibrary.vue'
import Library from '@/views/Library.vue'
import ApiBuilder from '@/views/ApiBuilder.vue'
import ApiDocumentation from '@/views/ApiDocumentation.vue'
import ApiTester from '@/views/ApiTester.vue'
import LocalGateway from '@/views/LocalGateway.vue'
import GatewayTraces from '@/views/GatewayTraces.vue'
import EffectivePolicy from '@/views/EffectivePolicy.vue'
import ExpressionRunner from '@/views/ExpressionRunner.vue'
import FragmentMap from '@/views/FragmentMap.vue'
import RepoSync from '@/views/RepoSync.vue'
import Settings from '@/views/Settings.vue'
import Jobs from '@/views/Jobs.vue'

const router = createRouter({
  history: createWebHistory(import.meta.env.BASE_URL),
  routes: [
    {
      path: '/',
      name: 'project',
      component: ProjectBuilder
    },
    {
      path: '/editor',
      name: 'editor',
      component: PolicyEditor
    },
    {
      path: '/templates',
      name: 'templates',
      component: TemplateLibrary
    },
    {
      path: '/library',
      name: 'library',
      component: Library
    },
    {
      // Preserve bookmarks to the former standalone fragment manager.
      path: '/fragments',
      redirect: '/library'
    },
    {
      path: '/api-builder',
      name: 'api-builder',
      component: ApiBuilder
    },
    {
      path: '/api-docs',
      name: 'api-docs',
      component: ApiDocumentation
    },
    {
      path: '/api-tester',
      name: 'api-tester',
      component: ApiTester
    },
    {
      path: '/gateway',
      name: 'gateway',
      component: LocalGateway
    },
    {
      path: '/traces',
      name: 'traces',
      component: GatewayTraces
    },
    {
      path: '/effective-policy',
      name: 'effective-policy',
      component: EffectivePolicy
    },
    {
      path: '/expressions',
      name: 'expressions',
      component: ExpressionRunner
    },
    {
      path: '/fragment-map',
      name: 'fragment-map',
      component: FragmentMap
    },
    {
      path: '/repo',
      name: 'repo',
      component: RepoSync
    },
    {
      path: '/jobs',
      name: 'jobs',
      component: Jobs
    },
    {
      path: '/settings',
      name: 'settings',
      component: Settings
    },
    {
      // Stale URLs (e.g. the removed /generator page) land on the Project Builder
      path: '/:pathMatch(.*)*',
      redirect: '/'
    }
  ]
})

export default router
