<script setup lang="ts">
import { Menu } from 'lucide-vue-next'
import { computed } from 'vue'
import { useRoute } from 'vue-router'

const emit = defineEmits<{ 'open-navigation': [] }>()

const route = useRoute()

const title = computed(() => (route.meta.title as string | undefined) ?? 'AdPilot')
const subtitle = computed(() => route.meta.subtitle as string | undefined)
const phase = computed(() => route.meta.phase as string | undefined)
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

    <div class="min-w-0">
      <h1 class="truncate text-title font-semibold tracking-tight">{{ title }}</h1>
      <p v-if="subtitle" class="truncate text-xs text-ink-secondary">{{ subtitle }}</p>
    </div>

    <span
      v-if="phase"
      class="ml-auto shrink-0 rounded-full border border-line px-2 py-1 text-[11px] font-medium text-ink-secondary"
    >
      {{ phase }}
    </span>
  </header>
</template>
