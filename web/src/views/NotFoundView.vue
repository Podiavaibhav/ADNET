<script setup lang="ts">
import { ArrowLeft, LayoutDashboard } from 'lucide-vue-next'
import { useRoute, useRouter } from 'vue-router'

const route = useRoute()
const router = useRouter()

function goBack() {
  // A deep link may have no in-app history to return to; fall back to the dashboard.
  if (window.history.length > 1) router.back()
  else void router.push({ name: 'dashboard' })
}
</script>

<template>
  <section class="mx-auto flex w-full max-w-xl flex-col justify-center py-16">
    <p class="text-micro font-semibold uppercase tracking-[0.2em] text-ink-tertiary">
      404 · Not found
    </p>
    <h2 class="mt-3 text-hero font-extrabold leading-[1.05] tracking-[-0.03em]">
      This page doesn’t exist
    </h2>
    <p class="mt-3 text-body text-ink-secondary">
      It may have been moved, removed, or never existed.
    </p>
    <p class="mt-2 max-w-full truncate text-micro text-ink-tertiary">
      {{ route.fullPath }}
    </p>

    <div class="mt-6 flex flex-wrap items-center gap-2">
      <RouterLink
        :to="{ name: 'dashboard' }"
        class="inline-flex items-center gap-2 whitespace-nowrap rounded-[8px] bg-brand px-4 py-2.5 text-sm font-medium text-white shadow-sm hover:bg-brand-hover"
      >
        <LayoutDashboard :size="16" aria-hidden="true" />
        Go to dashboard
      </RouterLink>
      <button
        type="button"
        class="inline-flex items-center gap-2 whitespace-nowrap rounded-[8px] border border-line px-4 py-2.5 text-sm font-medium text-ink-secondary hover:bg-surface hover:text-ink"
        @click="goBack"
      >
        <ArrowLeft :size="16" aria-hidden="true" />
        Go back
      </button>
    </div>
  </section>
</template>
