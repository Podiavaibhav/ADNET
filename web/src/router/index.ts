import { createRouter, createWebHistory } from 'vue-router'

import DashboardView from '@/views/DashboardView.vue'
import PendingView from '@/views/PendingView.vue'

/**
 * Phase 0 wires the shell and navigation only. Screens that belong to a later
 * phase point at PendingView, which names that phase, so nothing looks broken.
 */
const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/',
      name: 'dashboard',
      component: DashboardView,
      meta: { title: 'Dashboard', subtitle: 'Spend, revenue and campaign performance' },
    },
    {
      path: '/campaigns',
      name: 'campaigns',
      component: PendingView,
      meta: { title: 'Campaigns', phase: 'Phase 2' },
    },
    {
      path: '/attribution',
      name: 'attribution',
      component: PendingView,
      meta: { title: 'Attribution', phase: 'Phase 6' },
    },
    {
      path: '/advertisers',
      name: 'advertisers',
      component: PendingView,
      meta: { title: 'Advertisers', phase: 'Phase 1' },
    },
    {
      path: '/failed-events',
      name: 'failed-events',
      component: PendingView,
      meta: { title: 'Failed events', phase: 'Phase 5' },
    },
    {
      path: '/audit-log',
      name: 'audit-log',
      component: PendingView,
      meta: { title: 'Audit log', phase: 'Phase 2' },
    },
    {
      path: '/settings',
      name: 'settings',
      component: PendingView,
      meta: { title: 'Settings', phase: 'Phase 1' },
    },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
})

export default router
