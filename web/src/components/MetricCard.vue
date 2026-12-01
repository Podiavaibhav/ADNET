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
  sparkData?: number[]
}>()

const tone = computed(() => changeTone(props.change))
const changeIcon = computed(() =>
  tone.value === 'up' ? ArrowUpRight : tone.value === 'down' ? ArrowDownRight : ArrowRight,
)

const sparkColor = computed(() => {
  if (props.accent) return props.accent
  if (tone.value === 'up') return '#22c55e'
  if (tone.value === 'down') return '#f87171'
  return '#4f9cf5'
})

const sparkPath = computed(() => {
  const data = props.sparkData
  if (!data || data.length < 2) return ''
  const w = 80
  const h = 28
  const pad = 2
  const min = Math.min(...data)
  const max = Math.max(...data)
  const range = max - min || 1
  const step = (w - pad * 2) / (data.length - 1)
  return data
    .map((v, i) => {
      const x = pad + i * step
      const y = h - pad - ((v - min) / range) * (h - pad * 2)
      return `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)}`
    })
    .join(' ')
})
</script>

<template>
  <div class="flex flex-col gap-2">
    <div class="flex items-center justify-between">
      <p class="text-[10px] font-semibold uppercase tracking-widest text-ink-tertiary">{{ label }}</p>
      <component :is="icon" v-if="icon" :size="16" class="text-ink-tertiary opacity-60" aria-hidden="true" />
    </div>
    <p class="text-[1.75rem] font-bold leading-none tracking-tight tabular">{{ value }}</p>
    <div class="flex items-center justify-between gap-2">
      <div class="flex items-center gap-2">
        <span
          v-if="change !== undefined && change !== null"
          class="inline-flex items-center gap-0.5 rounded-[4px] px-1.5 py-0.5 text-[10px] font-semibold"
          :class="tone === 'up' ? 'bg-ok/15 text-ok' : tone === 'down' ? 'bg-danger/15 text-danger' : 'bg-ink/5 text-ink-secondary'"
        >
          <component :is="changeIcon" :size="10" aria-hidden="true" />
          {{ formatChange(change) }}
        </span>
        <span v-if="detail" class="text-[10px] text-ink-tertiary">{{ detail }}</span>
      </div>
      <svg v-if="sparkData && sparkData.length >= 2" width="80" height="28" viewBox="0 0 80 28" fill="none" class="shrink-0">
        <path :d="sparkPath" :stroke="sparkColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" fill="none" />
      </svg>
    </div>
  </div>
</template>
