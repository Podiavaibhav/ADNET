import { createRouter, createWebHistory } from 'vue-router'

import { useAuthStore } from '@/stores/auth'

declare module 'vue-router' {
  interface RouteMeta {
    title?: string
    subtitle?: string
    public?: boolean
  }
}

const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/login',
      name: 'login',
      component: () => import('@/views/LoginView.vue'),
      meta: { title: 'Sign in', public: true },
    },
    {
      path: '/',
      name: 'dashboard',
      component: () => import('@/views/DashboardView.vue'),
      meta: { title: 'Dashboard', subtitle: 'Spend, revenue and campaign performance · UTC' },
    },
    {
      path: '/campaigns',
      name: 'campaigns',
      component: () => import('@/views/CampaignsView.vue'),
      meta: { title: 'Campaigns', subtitle: 'Search, filter and manage campaigns' },
    },
    {
      path: '/campaigns/:id',
      name: 'campaign',
      component: () => import('@/views/CampaignDetailView.vue'),
      meta: { title: 'Campaign', subtitle: 'Summary, delivery, lifecycle and spend ledger' },
    },
    {
      path: '/attribution',
      name: 'attribution',
      component: () => import('@/views/AttributionView.vue'),
      meta: { title: 'Attribution', subtitle: 'Recalculate and compare first-touch, last-touch and linear' },
    },
    {
      path: '/advertisers',
      name: 'advertisers',
      component: () => import('@/views/AdvertisersView.vue'),
      meta: { title: 'Advertisers', subtitle: 'The brands inside this agency' },
    },
    {
      path: '/failed-events',
      name: 'failed-events',
      component: () => import('@/views/FailedEventsView.vue'),
      meta: { title: 'Failed events', subtitle: 'Dead-lettered events and safe retry' },
    },
    {
      path: '/audit-log',
      name: 'audit-log',
      component: () => import('@/views/AuditLogView.vue'),
      meta: { title: 'Audit log', subtitle: 'Who changed what, and when' },
    },
    {
      path: '/assistant',
      name: 'assistant',
      component: () => import('@/views/AssistantView.vue'),
      meta: { title: 'Ask Vantage', subtitle: 'Chat with your data' },
    },
    {
      path: '/settings',
      name: 'settings',
      component: () => import('@/views/SettingsView.vue'),
      meta: { title: 'Settings', subtitle: 'Users and ingestion API keys' },
    },
    {
      path: '/:pathMatch(.*)*',
      name: 'not-found',
      component: () => import('@/views/NotFoundView.vue'),
      meta: { title: 'Page not found', subtitle: 'Check the address, or head back to the dashboard' },
    },
  ],
})

router.beforeEach(async (to) => {
  const auth = useAuthStore()
  await auth.restore()

  if (to.meta.public) {
    return auth.user ? { name: 'dashboard' } : true
  }

  if (!auth.user) {
    return { name: 'login', query: { redirect: to.fullPath } }
  }

  if ((to.name === 'settings' || to.name === 'audit-log') && !auth.isAdmin) {
    return { name: 'dashboard' }
  }

  return true
})

export default router
