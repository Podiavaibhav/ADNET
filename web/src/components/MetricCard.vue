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
}>()

const tone = computed(() => changeTone(props.change))
const changeIcon = computed(() =>
  tone.value === 'up' ? ArrowUpRight : tone.value === 'down' ? ArrowDownRight : ArrowRight,
)
const toneClass = computed(() =>
  tone.value === 'up' ? 'text-ok' : tone.value === 'down' ? 'text-danger' : 'text-ink-secondary',
)
</script>

<template>
  <div class="rounded-card border border-line bg-surface p-4 shadow-card">
    <div class="flex items-center justify-between gap-2">
      <p class="text-xs font-medium uppercase tracking-wide text-ink-secondary">{{ label }}</p>
      <component :is="icon" v-if="icon" :size="16" class="text-ink-secondary" aria-hidden="true" />
    </div>
    <p class="mt-2 text-figure font-semibold tracking-tight tabular">{{ value }}</p>
    <p v-if="change !== undefined && change !== null" class="mt-1 flex items-center gap-1 text-xs">
      <component :is="changeIcon" :size="14" :class="toneClass" aria-hidden="true" />
      <span :class="toneClass" class="tabular">{{ formatChange(change) }}</span>
      <span class="text-ink-secondary">vs previous period</span>
    </p>
    <p v-else-if="detail" class="mt-1 text-xs text-ink-secondary">{{ detail }}</p>
  </div>
</template>
