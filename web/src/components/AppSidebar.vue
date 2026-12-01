<script setup lang="ts">
import {
  Database,
  LayoutDashboard,
  Megaphone,
  MessageCircle,
  Settings,
  Share2,
  TriangleAlert,
  X,
} from 'lucide-vue-next'
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { gsapHover } from '@/directives/gsapHover'

const vGsapHover = gsapHover

const ui = useUiStore()
const route = useRoute()
const router = useRouter()
const auth = useAuthStore()

const pressedItem = ref<string | null>(null)

const groups = computed(() => {
  const analytics = [
    { label: 'Overview', to: '/', icon: LayoutDashboard },
    { label: 'Campaigns', to: '/campaigns', icon: Megaphone },
  ]

  const intelligence = [
    { label: 'Attribution', to: '/attribution', icon: Share2 },
    { label: 'Anomalies', to: '/failed-events', icon: TriangleAlert },
    { label: 'Ask Vantage', to: '/assistant', icon: MessageCircle },
  ]

  const admin = [
    { label: 'Data sources', to: '/advertisers', icon: Database },
    ...(auth.isAdmin
      ? [
          { label: 'Settings', to: '/settings', icon: Settings },
        ]
      : []),
  ]

  return [
    { label: 'ANALYTICS', items: analytics },
    { label: 'INTELLIGENCE', items: intelligence },
    { label: 'ADMIN', items: admin },
  ]
})

function navigate(to: string) {
  ui.closeSidebar()
  router.push(to)
}

function isActive(to: string) {
  if (to === '/') return route.path === '/'
  return route.path.startsWith(to)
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
    class="sidebar-frame fixed inset-y-0 left-0 z-40 flex w-[220px] shrink-0 flex-col transition-transform duration-150 lg:sticky lg:top-0 lg:h-screen lg:translate-x-0"
    :class="ui.sidebarOpen ? 'translate-x-0' : '-translate-x-full invisible lg:visible'"
    aria-label="Main navigation"
  >
    <!-- Brand -->
    <div class="flex h-14 items-center justify-between px-5">
      <p class="text-xl font-extrabold uppercase tracking-widest">Vantage</p>
      <button
        type="button"
        class="rounded p-1 text-ink-secondary hover:brightness-125 lg:hidden"
        aria-label="Close navigation"
        @click="ui.closeSidebar()"
      >
        <X :size="16" />
      </button>
    </div>

    <!-- Navigation -->
    <nav class="sidebar-nav flex-1 overflow-y-auto px-3 py-4">
      <div v-for="group in groups" :key="group.label" class="mb-5">
        <p class="mb-2 px-2 text-[10px] font-semibold uppercase tracking-[0.1em] text-ok">{{ group.label }}</p>
        <ul class="space-y-1.5">
          <li v-for="item in group.items" :key="item.to">
            <button
              v-gsap-hover
              type="button"
              class="sidebar-tile flex w-full items-center gap-2.5 rounded-[8px] px-3 py-2.5 text-[13px] font-medium"
              :class="[
                isActive(item.to) ? 'sidebar-tile--active text-ink' : 'text-ink-secondary',
                pressedItem === item.to ? 'sidebar-tile--press' : '',
              ]"
              @mousedown="pressedItem = item.to"
              @mouseup="pressedItem = null"
              @mouseleave="pressedItem = null"
              @click="navigate(item.to)"
            >
              <component :is="item.icon" :size="16" aria-hidden="true" />
              {{ item.label }}
            </button>
          </li>
        </ul>
      </div>
    </nav>

    <!-- Footer -->
    <div class="px-4 py-3">
      <div class="flex items-center gap-2">
        <span class="size-2 rounded-full bg-ok" />
        <span class="text-[10px] text-ink-tertiary">SQL · RLS Active</span>
      </div>
    </div>
  </aside>
</template>

<style scoped>
.sidebar-frame {
  background: transparent;
}

@media (max-width: 1023px) {
  .sidebar-frame {
    background: rgba(12, 14, 26, 0.92);
    backdrop-filter: blur(24px) saturate(1.4);
    -webkit-backdrop-filter: blur(24px) saturate(1.4);
  }
}

.sidebar-nav {
  mask-image: linear-gradient(to bottom, transparent, black 8px, black calc(100% - 8px), transparent);
}

.sidebar-tile {
  background: transparent;
  box-shadow: none;
  transition: all 0.2s ease;
}

.sidebar-tile--press {
  transform: scale(0.97) !important;
}

.sidebar-tile--active {
  background: rgba(255, 255, 255, 0.06);
  box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.04);
  backdrop-filter: blur(20px) saturate(1.6);
  -webkit-backdrop-filter: blur(20px) saturate(1.6);
}

.sidebar-tile--active::before {
  content: '';
  position: absolute;
  inset: 0;
  border-radius: 8px;
  background: radial-gradient(ellipse 120% 80% at 30% 50%, rgba(168, 85, 247, 0.08) 0%, transparent 70%);
  pointer-events: none;
}
</style>
