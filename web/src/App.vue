<script setup lang="ts">
import { RouterView, useRoute } from 'vue-router'

import AppHeader from '@/components/AppHeader.vue'
import AppSidebar from '@/components/AppSidebar.vue'
import AssistantPanel from '@/components/AssistantPanel.vue'
import { useUiStore } from '@/stores/ui'

const ui = useUiStore()
const route = useRoute()
</script>

<template>
  <RouterView v-if="route.name === 'login'" />

  <div v-else class="flex min-h-full flex-col lg:flex-row">
    <AppSidebar />
    <div class="flex min-w-0 flex-1 flex-col">
      <AppHeader @open-navigation="ui.openSidebar()" />
      <main class="flex-1 px-4 py-6 lg:px-8 lg:py-8">
        <RouterView v-slot="{ Component }">
          <KeepAlive :max="8">
            <component :is="Component" :key="route.name" />
          </KeepAlive>
        </RouterView>
      </main>
      <footer class="border-t border-line px-4 py-4 text-xs text-ink-secondary lg:px-8">
        Synthetic demo data. Not connected to any ad network. Daily totals use UTC.
      </footer>
    </div>

    <AssistantPanel v-if="ui.assistantOpen" />

    <div
      v-if="ui.toast"
      role="status"
      aria-live="polite"
      class="fixed bottom-4 left-1/2 z-[60] -translate-x-1/2 rounded-card border px-4 py-2 text-sm shadow-lg"
      :class="
        ui.toast.tone === 'danger'
          ? 'border-red-200 bg-red-50 text-danger'
          : 'border-emerald-200 bg-emerald-50 text-ok'
      "
    >
      {{ ui.toast.message }}
    </div>
  </div>
</template>
