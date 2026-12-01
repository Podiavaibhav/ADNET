<script setup lang="ts">
import { AlertCircle, RotateCcw } from 'lucide-vue-next'

defineProps<{ message: string; retryable?: boolean }>()
const emit = defineEmits<{ retry: [] }>()
</script>

<template>
  <div
    role="alert"
    class="flex flex-col items-start gap-3 rounded-card border border-danger/20 bg-danger/10 p-4 text-sm text-danger sm:flex-row sm:items-center sm:justify-between"
  >
    <p class="flex items-start gap-2">
      <AlertCircle :size="18" class="mt-0.5 shrink-0" aria-hidden="true" />
      <span>{{ message }}</span>
    </p>
    <button
      v-if="retryable !== false"
      type="button"
      class="inline-flex shrink-0 items-center gap-1.5 rounded border border-red-300 bg-surface px-2.5 py-1.5 text-xs font-medium text-danger hover:bg-red-100"
      @click="emit('retry')"
    >
      <RotateCcw :size="14" aria-hidden="true" />
      Retry
    </button>
  </div>
</template>
