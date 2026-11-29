<script setup lang="ts">
import {
  AlertCircle,
  Building2,
  FileText,
  LayoutDashboard,
  Megaphone,
  Settings,
  Target,
  X,
} from 'lucide-vue-next'
import { computed } from 'vue'
import { useRoute } from 'vue-router'

import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'

const ui = useUiStore()
const route = useRoute()
const auth = useAuthStore()

const groups = computed(() => {
  const performance = [
    { label: 'Dashboard', to: '/', icon: LayoutDashboard },
    { label: 'Campaigns', to: '/campaigns', icon: Megaphone },
    { label: 'Attribution', to: '/attribution', icon: Target },
  ]

  const manage = [
    { label: 'Advertisers', to: '/advertisers', icon: Building2 },
    { label: 'Failed events', to: '/failed-events', icon: AlertCircle },
  ]

  if (auth.isAdmin) {
    manage.push({ label: 'Audit log', to: '/audit-log', icon: FileText })
    manage.push({ label: 'Settings', to: '/settings', icon: Settings })
  }

  return [
    { label: 'Performance', items: performance },
    { label: 'Manage', items: manage },
  ]
})

function isActive(to: string) {
  return to === '/' ? route.path === '/' : route.path.startsWith(to)
}
</script>

<template>
  <div
    v-if="ui.sidebarOpen"
    class="fixed inset-0 z-30 bg-ink/30 backdrop-blur-sm lg:hidden"
    aria-hidden="true"
    @click="ui.closeSidebar()"
  />

  <aside
    class="fixed inset-y-0 left-0 z-40 flex w-[220px] shrink-0 flex-col border-r border-line bg-surface transition-transform duration-150 lg:static lg:translate-x-0"
    :class="ui.sidebarOpen ? 'translate-x-0' : '-translate-x-full invisible lg:visible'"
    aria-label="Main navigation"
  >
    <div class="flex h-14 items-center justify-between border-b border-line px-5">
      <div class="flex items-center gap-2">
        <div class="flex size-7 items-center justify-center rounded-[6px] bg-brand">
          <svg viewBox="0 0 32 32" fill="none" class="size-5" aria-hidden="true">
            <path d="M7 22 L12 14 L17 17 L25 8" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>
            <path d="M21 8 L25 8 L25 12" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>
          </svg>
        </div>
        <div>
          <p class="text-sm font-semibold tracking-tight">Vantage</p>
          <p class="text-micro leading-none text-ink-tertiary">{{ auth.user?.tenantName ?? 'Demo' }}</p>
        </div>
      </div>
      <button
        type="button"
        class="rounded p-1 text-ink-secondary hover:bg-page lg:hidden"
        aria-label="Close navigation"
        @click="ui.closeSidebar()"
      >
        <X :size="16" />
      </button>
    </div>

    <nav class="flex-1 space-y-5 overflow-y-auto px-3 py-4">
      <div v-for="group in groups" :key="group.label">
        <p class="px-2 pb-1.5 text-micro font-medium uppercase tracking-wider text-ink-tertiary">
          {{ group.label }}
        </p>
        <ul class="space-y-0.5">
          <li v-for="item in group.items" :key="item.to">
            <RouterLink
              :to="item.to"
              class="flex items-center gap-2.5 rounded-[8px] px-2.5 py-1.5 text-body transition-colors"
              :class="
                isActive(item.to)
                  ? 'bg-brand text-white font-medium'
                  : 'text-ink-secondary hover:bg-page hover:text-ink'
              "
              :aria-current="isActive(item.to) ? 'page' : undefined"
              @click="ui.closeSidebar()"
            >
              <component :is="item.icon" :size="16" aria-hidden="true" />
              {{ item.label }}
            </RouterLink>
          </li>
        </ul>
      </div>
    </nav>

    <div class="border-t border-line px-4 py-3">
      <span class="text-micro text-ink-tertiary">
        Synthetic demo data
      </span>
    </div>
  </aside>
</template>
