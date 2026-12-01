<script setup lang="ts">
import { RouterView, useRoute } from 'vue-router'
import { defineAsyncComponent } from 'vue'

import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'

const auth = useAuthStore()
const ui = useUiStore()
const route = useRoute()

// Lazy-load the app-shell components so the login page does not download the
// sidebar, header or assistant code. They are only rendered on non-login pages
// (and the assistant only when opened), so deferring them shortens the first
// load without changing what the user sees.
const AppHeader = defineAsyncComponent(() => import('@/components/AppHeader.vue'))
const AppSidebar = defineAsyncComponent(() => import('@/components/AppSidebar.vue'))
import ScannerBg from '@/components/ScannerBg.vue'

</script>

<template>
  <div v-if="!auth.ready" class="flex min-h-screen items-center justify-center bg-page">
    <div class="size-6 animate-spin rounded-full border-2 border-brand border-t-transparent" />
  </div>

  <RouterView v-else-if="route.name === 'login'" />

  <div v-else class="relative flex min-h-full flex-col lg:flex-row">
    <ScannerBg
      color1="#1a1e2e"
      color2="#4F7DF3"
      color3="#A78BFA"
      :speed="0.3"
      :sweepSpeed="0.15"
      :sweepWidth="2.0"
      :trail="0.4"
      :ripple="0.12"
      :bandDensity="8"
      :glow="0.4"
      scanDirection="vertical"
      :colorSpread="0.5"
      :opacity="0.6"
      :vignette="0.35"
      :brightness="0.85"
      :mouseInteraction="true"
      clickEffect="ping"
    />
    <AppSidebar />
    <div class="relative z-10 flex min-w-0 flex-1 flex-col">
      <AppHeader @open-navigation="ui.openSidebar()" />
      <main class="flex-1 px-4 py-6 lg:px-8 lg:py-8">
        <RouterView v-slot="{ Component }">
          <KeepAlive :max="8">
            <component :is="Component" :key="route.name" />
          </KeepAlive>
        </RouterView>
      </main>
      <footer class="hidden px-4 py-4 text-xs text-ink-secondary lg:block lg:px-8">
        Synthetic demo data. Not connected to any ad network. Daily totals use UTC.
      </footer>
    </div>

    <div
      v-if="ui.toast"
      role="status"
      aria-live="polite"
      class="fixed bottom-4 left-1/2 z-[60] -translate-x-1/2 rounded-card border px-4 py-2 text-sm shadow-lg"
      :class="
        ui.toast.tone === 'danger'
          ? 'border-danger/20 bg-danger/10 text-danger'
          : 'border-ok/20 bg-ok/10 text-ok'
      "
    >
      {{ ui.toast.message }}
    </div>
  </div>
</template>
