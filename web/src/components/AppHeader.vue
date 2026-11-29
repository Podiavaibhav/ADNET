<script setup lang="ts">
import { LogOut, Menu, Sparkles } from 'lucide-vue-next'
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'

const emit = defineEmits<{ 'open-navigation': [] }>()

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
const ui = useUiStore()

const title = computed(() => (route.meta.title as string | undefined) ?? 'AdPilot')
const subtitle = computed(() => route.meta.subtitle as string | undefined)

async function signOut() {
  await auth.logout()
  await router.push({ name: 'login' })
}
</script>

<template>
  <header
    class="sticky top-0 z-20 flex h-16 items-center gap-3 border-b border-line bg-surface px-4 lg:px-8"
  >
    <button
      type="button"
      class="-ml-1 rounded p-1.5 text-ink-secondary hover:bg-page lg:hidden"
      aria-label="Open navigation"
      @click="emit('open-navigation')"
    >
      <Menu :size="20" />
    </button>

    <div class="min-w-0 flex-1">
      <h1 class="truncate text-title font-semibold tracking-tight">{{ title }}</h1>
      <p v-if="subtitle" class="truncate text-xs text-ink-secondary">{{ subtitle }}</p>
    </div>

    <button
      type="button"
      class="inline-flex items-center gap-1.5 rounded-card border border-line px-3 py-1.5 text-xs font-medium text-ink hover:bg-page"
      @click="ui.openAssistant()"
    >
      <Sparkles :size="15" class="text-brand" aria-hidden="true" />
      Ask AdPilot
    </button>

    <div class="hidden items-center gap-3 border-l border-line pl-3 sm:flex">
      <div class="text-right">
        <p class="max-w-[180px] truncate text-xs font-medium">{{ auth.user?.email }}</p>
        <p class="text-[11px] text-ink-secondary">
          {{ auth.user?.role }} · {{ auth.user?.tenantName }}
        </p>
      </div>
      <button
        type="button"
        class="rounded p-1.5 text-ink-secondary hover:bg-page"
        aria-label="Sign out"
        @click="signOut"
      >
        <LogOut :size="18" />
      </button>
    </div>

    <button
      type="button"
      class="rounded p-1.5 text-ink-secondary hover:bg-page sm:hidden"
      aria-label="Sign out"
      @click="signOut"
    >
      <LogOut :size="18" />
    </button>
  </header>
</template>
