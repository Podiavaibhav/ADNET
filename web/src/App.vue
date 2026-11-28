<script setup lang="ts">
import { RouterView } from 'vue-router'

import AppHeader from '@/components/AppHeader.vue'
import AppSidebar from '@/components/AppSidebar.vue'
import { useUiStore } from '@/stores/ui'

const ui = useUiStore()
</script>

<template>
  <div class="flex min-h-full flex-col lg:flex-row">
    <AppSidebar />
    <div class="flex min-w-0 flex-1 flex-col">
      <AppHeader @open-navigation="ui.openSidebar()" />
      <main class="flex-1 px-4 py-6 lg:px-8 lg:py-8">
        <RouterView />
      </main>
      <footer class="border-t border-line px-4 py-4 text-xs text-ink-secondary lg:px-8">
        Synthetic demo data. Not connected to any ad network. Daily totals use UTC.
      </footer>
    </div>
  </div>
</template>
