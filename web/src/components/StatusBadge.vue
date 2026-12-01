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
</script>

<template>
  <span
    class="inline-flex items-center gap-1.5 text-micro font-medium"
    :class="{
      'text-ok': tone === 'ok',
      'text-warn': tone === 'warn',
      'text-danger': tone === 'danger',
      'text-ink-secondary': tone === 'neutral',
    }"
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
