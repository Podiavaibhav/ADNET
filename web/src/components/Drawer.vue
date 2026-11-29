<script setup lang="ts">
import { X } from 'lucide-vue-next'
import { nextTick, onBeforeUnmount, onMounted, ref } from 'vue'

const props = defineProps<{ title: string; description?: string }>()
const emit = defineEmits<{ close: [] }>()

const panel = ref<HTMLElement | null>(null)
let previousFocus: HTMLElement | null = null

function onKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    emit('close')
    return
  }

  if (event.key !== 'Tab' || !panel.value) return
  const focusable = panel.value.querySelectorAll<HTMLElement>(
    'button, [href], input, select, textarea, [tabindex]:not([tabindex="-1"])',
  )
  if (focusable.length === 0) return
  const first = focusable[0]
  const last = focusable[focusable.length - 1]
  if (event.shiftKey && document.activeElement === first) {
    event.preventDefault()
    last.focus()
  } else if (!event.shiftKey && document.activeElement === last) {
    event.preventDefault()
    first.focus()
  }
}

onMounted(async () => {
  previousFocus = document.activeElement as HTMLElement | null
  document.addEventListener('keydown', onKeydown)
  await nextTick()
  panel.value?.querySelector<HTMLElement>('input, select, textarea, button')?.focus()
})

onBeforeUnmount(() => {
  document.removeEventListener('keydown', onKeydown)
  previousFocus?.focus()
})
</script>

<template>
  <Teleport to="body">
    <div class="fixed inset-0 z-50 flex justify-end">
      <div class="absolute inset-0 bg-ink/40" aria-hidden="true" @click="emit('close')" />
      <section
        ref="panel"
        role="dialog"
        aria-modal="true"
        :aria-label="title"
        class="relative flex h-full w-full max-w-md flex-col overflow-y-auto bg-surface shadow-xl"
      >
        <header class="flex items-start justify-between gap-3 border-b border-line px-5 py-4">
          <div>
            <h2 class="text-section font-semibold">{{ title }}</h2>
            <p v-if="description" class="mt-0.5 text-xs text-ink-secondary">{{ description }}</p>
          </div>
          <button
            type="button"
            class="rounded p-1 text-ink-secondary hover:bg-page"
            aria-label="Close dialog"
            @click="emit('close')"
          >
            <X :size="18" />
          </button>
        </header>
        <div class="flex-1 px-5 py-4">
          <slot />
        </div>
      </section>
    </div>
  </Teleport>
</template>
