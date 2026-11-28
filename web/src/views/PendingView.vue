<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'

import EmptyState from '@/components/ui/EmptyState.vue'

const route = useRoute()

const title = computed(() => (route.meta.title as string | undefined) ?? 'This screen')
const phase = computed(() => (route.meta.phase as string | undefined) ?? 'a later phase')
</script>

<template>
  <EmptyState
    :title="`${title} is scheduled for ${phase}`"
    description="The route, shell navigation and layout are wired. This screen is built in its own phase so it can be filled with real tenant data rather than placeholder rows."
  />
</template>
