<script setup lang="ts">
import EmptyState from '@/components/ui/EmptyState.vue'

// Phase 0 ships the shell and the visual system. Metric cards, the trend chart
// and the top campaigns table arrive with analytics data (Phase 6).
const ready = [
  'App shell, sidebar and keyboard-accessible navigation',
  'Design tokens for colour, type, spacing and radius',
  'API liveness and readiness probes at /health/live and /health/ready',
]
</script>

<template>
  <section class="space-y-6">
    <EmptyState
      title="Dashboard data arrives in Phase 6"
      description="The shell, design tokens and health probes are in place. Charts and metric cards render only real API data, so they stay empty until the analytics endpoints exist."
    >
      <ul class="space-y-2 text-left text-body text-ink-secondary">
        <li v-for="item in ready" :key="item" class="flex items-start gap-2">
          <span class="mt-2 size-1.5 shrink-0 rounded-full bg-ok" aria-hidden="true" />
          {{ item }}
        </li>
      </ul>
    </EmptyState>
  </section>
</template>
