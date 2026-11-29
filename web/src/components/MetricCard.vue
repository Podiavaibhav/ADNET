<script setup lang="ts">
import { ArrowDownRight, ArrowRight, ArrowUpRight } from 'lucide-vue-next'
import { computed, type Component } from 'vue'

import { change as formatChange, changeTone } from '@/lib/format'

const props = defineProps<{
  label: string
  value: string
  change?: number | null
  detail?: string
  icon?: Component
  accent?: string
}>()

const tone = computed(() => changeTone(props.change))
const changeIcon = computed(() =>
  tone.value === 'up' ? ArrowUpRight : tone.value === 'down' ? ArrowDownRight : ArrowRight,
)
</script>

<template>
  <div class="rounded-card border border-line bg-surface p-4 shadow-card">
    <div class="flex items-center justify-between gap-2">
      <p class="text-micro font-medium text-ink-secondary">{{ label }}</p>
      <component :is="icon" v-if="icon" :size="15" class="text-ink-tertiary" aria-hidden="true" />
    </div>
    <p class="mt-2 text-figure font-semibold tracking-tight tabular">{{ value }}</p>
    <div v-if="change !== undefined && change !== null" class="mt-1.5 flex items-center gap-1">
      <span
        class="inline-flex items-center gap-0.5 rounded-pill px-1.5 py-0.5 text-micro font-medium"
        :class="tone === 'up' ? 'bg-green-50 text-ok' : tone === 'down' ? 'bg-red-50 text-danger' : 'bg-gray-50 text-ink-secondary'"
      >
        <component :is="changeIcon" :size="12" aria-hidden="true" />
        {{ formatChange(change) }}
      </span>
      <span class="text-micro text-ink-tertiary">vs prior</span>
    </div>
    <p v-else-if="detail" class="mt-1.5 text-micro text-ink-tertiary">{{ detail }}</p>
  </div>
</template>
