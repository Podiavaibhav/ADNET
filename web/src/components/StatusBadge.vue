<script setup lang="ts">
import { computed } from 'vue'

const props = defineProps<{ status: string }>()

const tone = computed(() => {
  switch (props.status.toLowerCase()) {
    case 'active':
    case 'succeeded':
    case 'retried':
    case 'resolved':
      return 'ok'
    case 'paused':
    case 'draft':
    case 'pending':
    case 'running':
      return 'warn'
    case 'failed':
      return 'danger'
    default:
      return 'neutral'
  }
})

const classes = computed(() => ({
  ok: 'bg-emerald-50 text-ok border-emerald-200',
  warn: 'bg-amber-50 text-warn border-amber-200',
  danger: 'bg-red-50 text-danger border-red-200',
  neutral: 'bg-page text-ink-secondary border-line',
}[tone.value]))
</script>

<template>
  <span
    class="inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-[11px] font-medium"
    :class="classes"
  >
    <span
      class="size-1.5 rounded-full"
      :class="{
        'bg-ok': tone === 'ok',
        'bg-warn': tone === 'warn',
        'bg-danger': tone === 'danger',
        'bg-ink-secondary': tone === 'neutral',
      }"
      aria-hidden="true"
    />
    {{ status }}
  </span>
</template>
