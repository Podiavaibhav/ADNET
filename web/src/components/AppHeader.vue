<script setup lang="ts">
import { Bell, LogOut, Menu, Search, Sparkles } from 'lucide-vue-next'
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'

const emit = defineEmits<{ 'open-navigation': [] }>()

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
const ui = useUiStore()

const title = computed(() => (route.meta.title as string | undefined) ?? 'Dashboard')
const subtitle = computed(() => route.meta.subtitle as string | undefined)

const searchQuery = ref('')
const searchExpanded = ref(false)

function toggleSearch() {
  searchExpanded.value = !searchExpanded.value
  if (searchExpanded.value) {
    setTimeout(() => {
      document.getElementById('header-search')?.focus()
    }, 50)
  }
}

function submitSearch() {
  const q = searchQuery.value.trim()
  if (q) {
    void router.push({ name: 'campaigns', query: { q } })
    searchQuery.value = ''
    searchExpanded.value = false
  }
}

const hasNotifications = computed(() => ui.notifications.length > 0)

async function signOut() {
  await auth.logout()
  await router.push({ name: 'login' })
}
</script>

<template>
  <header
    class="sticky top-0 z-20 flex h-14 items-center gap-3 border-b border-line bg-surface/80 px-5 backdrop-blur-md lg:px-8"
  >
    <button
      type="button"
      class="-ml-1 rounded-[6px] p-1.5 text-ink-secondary hover:bg-page lg:hidden"
      aria-label="Open navigation"
      @click="emit('open-navigation')"
    >
      <Menu :size="18" />
    </button>

    <div class="min-w-0 flex-1">
      <h1 class="truncate text-sm font-semibold tracking-tight">{{ title }}</h1>
      <p v-if="subtitle" class="truncate text-micro text-ink-tertiary">{{ subtitle }}</p>
    </div>

    <!-- Search -->
    <div class="flex items-center">
      <div
        v-if="searchExpanded"
        class="flex items-center rounded-full border border-line bg-page/80 pl-3 pr-1 backdrop-blur-sm transition-all"
      >
        <Search :size="14" class="shrink-0 text-ink-tertiary" />
        <form @submit.prevent="submitSearch">
          <input
            id="header-search"
            v-model="searchQuery"
            type="text"
            placeholder="Search campaigns…"
            class="w-40 border-0 bg-transparent px-2 py-1.5 text-micro text-ink outline-none placeholder:text-ink-tertiary"
            @blur="searchExpanded = false"
            @keydown.escape="searchExpanded = false"
          />
        </form>
      </div>
      <button
        v-else
        type="button"
        class="rounded-[6px] p-1.5 text-ink-tertiary hover:bg-page hover:text-ink-secondary"
        aria-label="Search"
        @click="toggleSearch"
      >
        <Search :size="16" />
      </button>
    </div>

    <!-- Notifications -->
    <div class="relative">
      <button
        type="button"
        class="rounded-[6px] p-1.5 text-ink-tertiary hover:bg-page hover:text-ink-secondary"
        aria-label="Notifications"
        @click="ui.notificationOpen = !ui.notificationOpen"
      >
        <Bell :size="16" />
        <span
          v-if="hasNotifications"
          class="absolute right-0.5 top-0.5 h-2 w-2 rounded-full bg-warn"
        />
      </button>

      <!-- Dropdown -->
      <Transition
        enter-active-class="transition duration-150 ease-out"
        enter-from-class="scale-95 opacity-0"
        enter-to-class="scale-100 opacity-100"
        leave-active-class="transition duration-100 ease-in"
        leave-from-class="scale-100 opacity-100"
        leave-to-class="scale-95 opacity-0"
      >
        <div
          v-if="ui.notificationOpen"
          class="absolute right-0 top-full mt-2 w-80 origin-top-right rounded-card border border-line bg-surface p-1 shadow-elevated"
        >
          <div class="border-b border-line px-3 py-2">
            <p class="text-micro font-semibold">Notifications</p>
          </div>
          <div v-if="ui.notifications.length === 0" class="px-3 py-4 text-center text-micro text-ink-tertiary">
            All clear — no notifications.
          </div>
          <div
            v-for="n in ui.notifications"
            :key="n.id"
            class="flex items-start gap-2.5 rounded-[6px] px-3 py-2.5 hover:bg-page"
          >
            <span
              class="mt-0.5 h-2 w-2 shrink-0 rounded-full"
              :class="n.tone === 'warn' ? 'bg-warn' : 'bg-brand'"
            />
            <p class="text-micro leading-snug text-ink-secondary">{{ n.message }}</p>
            <button
              type="button"
              class="ml-auto shrink-0 text-micro text-ink-tertiary hover:text-ink-secondary"
              aria-label="Dismiss"
              @click="ui.clearNotification(n.id)"
            >&times;</button>
          </div>
        </div>
      </Transition>
    </div>

    <button
      type="button"
      class="inline-flex items-center gap-1.5 rounded-[8px] bg-brand/5 px-3 py-1.5 text-micro font-medium text-brand hover:bg-brand/10"
      @click="ui.openAssistant()"
    >
      <Sparkles :size="14" aria-hidden="true" />
      Ask Vantage
    </button>

    <div class="hidden items-center gap-3 border-l border-line pl-3 sm:flex">
      <div class="text-right">
        <p class="max-w-[160px] truncate text-micro font-medium">{{ auth.user?.email }}</p>
        <p class="text-micro text-ink-tertiary">
          {{ auth.user?.role }}
        </p>
      </div>
      <button
        type="button"
        class="rounded-[6px] p-1.5 text-ink-tertiary hover:bg-page hover:text-ink-secondary"
        aria-label="Sign out"
        @click="signOut"
      >
        <LogOut :size="16" />
      </button>
    </div>

    <button
      type="button"
      class="rounded-[6px] p-1.5 text-ink-tertiary hover:bg-page sm:hidden"
      aria-label="Sign out"
      @click="signOut"
    >
      <LogOut :size="16" />
    </button>
  </header>

  <!-- Click-away overlay for notification dropdown -->
  <div
    v-if="ui.notificationOpen"
    class="fixed inset-0 z-10"
    @click="ui.notificationOpen = false"
  />
</template>
