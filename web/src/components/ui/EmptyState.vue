<script setup lang="ts">
defineProps<{
  title: string
  description: string
}>()
</script>

<template>
  <div
    class="flex flex-col items-center justify-center rounded-card border border-dashed border-line bg-surface px-6 py-14 text-center"
  >
    <p class="text-section font-semibold">{{ title }}</p>
    <p class="mt-2 max-w-md text-body text-ink-secondary">{{ description }}</p>
    <div v-if="$slots.default" class="mt-5">
      <slot />
    </div>
  </div>
</template>
