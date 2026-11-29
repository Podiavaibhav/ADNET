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
    class="fixed inset-0 z-30 bg-ink/40 lg:hidden"
    aria-hidden="true"
    @click="ui.closeSidebar()"
  />

  <aside
    class="fixed inset-y-0 left-0 z-40 flex w-60 shrink-0 flex-col border-r border-line bg-surface transition-transform duration-150 lg:static lg:translate-x-0"
    :class="ui.sidebarOpen ? 'translate-x-0' : '-translate-x-full invisible lg:visible'"
    aria-label="Main navigation"
  >
    <div class="flex h-16 items-center justify-between border-b border-line px-4">
      <div>
        <p class="text-section font-semibold tracking-tight">AdPilot</p>
        <p class="text-xs text-ink-secondary">{{ auth.user?.tenantName ?? 'DeltaX demo' }}</p>
      </div>
      <button
        type="button"
        class="rounded p-1 text-ink-secondary hover:bg-page lg:hidden"
        aria-label="Close navigation"
        @click="ui.closeSidebar()"
      >
        <X :size="18" />
      </button>
    </div>

    <nav class="flex-1 space-y-6 overflow-y-auto px-3 py-4">
      <div v-for="group in groups" :key="group.label">
        <p class="px-2 pb-2 text-[11px] font-medium uppercase tracking-wider text-ink-secondary">
          {{ group.label }}
        </p>
        <ul class="space-y-1">
          <li v-for="item in group.items" :key="item.to">
            <RouterLink
              :to="item.to"
              class="flex items-center gap-3 rounded px-2 py-2 text-body transition-colors"
              :class="
                isActive(item.to)
                  ? 'bg-brand-soft font-medium text-brand'
                  : 'text-ink-secondary hover:bg-page hover:text-ink'
              "
              :aria-current="isActive(item.to) ? 'page' : undefined"
              @click="ui.closeSidebar()"
            >
              <component :is="item.icon" :size="18" aria-hidden="true" />
              {{ item.label }}
            </RouterLink>
          </li>
        </ul>
      </div>
    </nav>

    <div class="border-t border-line px-4 py-3">
      <span
        class="inline-flex items-center gap-2 rounded-full bg-page px-2 py-1 text-[11px] font-medium text-ink-secondary"
      >
        <span class="size-1.5 rounded-full bg-warn" aria-hidden="true" />
        Synthetic demo data
      </span>
    </div>
  </aside>
</template>
