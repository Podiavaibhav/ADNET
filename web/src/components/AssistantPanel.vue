<script setup lang="ts">
import { Send, Sparkles, Trash2, X } from 'lucide-vue-next'
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'

import { request } from '@/lib/api'
import { useAuthStore } from '@/stores/auth'
import LatticeLoader from '@/components/LatticeLoader.vue'
import { useUiStore } from '@/stores/ui'
import type { AssistantReply } from '@/types'

interface ChatMessage {
  role: 'user' | 'assistant'
  text: string
  reply?: AssistantReply
}

const ui = useUiStore()
const auth = useAuthStore()
const route = useRoute()

const messages = ref<ChatMessage[]>([])
const draft = ref('')
const busy = ref(false)
const error = ref('')
const mode = ref('guided')
let controller: AbortController | null = null
let previousFocus: HTMLElement | null = null

const suggestions = [
  'How did we do in the last 30 days?',
  'Which campaigns are paused?',
  'Which channel has the best ROAS?',
  'Where could budget move?',
]

function filtersFromRoute() {
  return {
    from: typeof route.query.from === 'string' ? route.query.from : undefined,
    to: typeof route.query.to === 'string' ? route.query.to : undefined,
    advertiserId: typeof route.query.advertiserId === 'string' ? route.query.advertiserId : undefined,
    channel: typeof route.query.channel === 'string' ? route.query.channel : undefined,
    model: typeof route.query.model === 'string' ? route.query.model : undefined,
  }
}

async function send(text?: string) {
  const message = (text ?? draft.value).trim()
  if (!message || busy.value) return

  draft.value = ''
  error.value = ''
  messages.value.push({ role: 'user', text: message })
  busy.value = true
  controller = new AbortController()

  const history = messages.value
    .slice(0, -1)
    .filter((item) => item.text.length > 0)
    .slice(-10)
    .map((item) => ({ role: item.role, content: item.text }))

  try {
    const reply = await request<AssistantReply>('/assistant/chat', {
      method: 'POST',
      body: JSON.stringify({ message, history, filters: filtersFromRoute() }),
      signal: controller.signal,
    })
    mode.value = reply.mode
    messages.value.push({ role: 'assistant', text: reply.answer, reply })
  } catch (caught) {
    if (caught instanceof DOMException && caught.name === 'AbortError') {
      messages.value.push({ role: 'assistant', text: 'Stopped.' })
    } else {
      error.value = caught instanceof Error ? caught.message : 'The assistant could not answer.'
    }
  } finally {
    busy.value = false
    controller = null
    await nextTick()
    document.getElementById('assistant-log')?.scrollTo({ top: 999999 })
  }
}

function stop() {
  controller?.abort()
}

function clear() {
  messages.value = []
  error.value = ''
}

function keydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    ui.closeAssistant()
  }
}

onMounted(() => {
  previousFocus = document.activeElement as HTMLElement | null
  document.addEventListener('keydown', keydown)
  document.getElementById('assistant-input')?.focus()
})

onBeforeUnmount(() => {
  document.removeEventListener('keydown', keydown)
  previousFocus?.focus()
})

watch(
  () => auth.user?.id,
  () => clear(),
)
</script>

<template>
  <aside
    role="dialog"
    aria-modal="true"
    aria-label="Ask Vantage"
    class="fixed inset-y-0 right-0 z-50 flex w-full flex-col border-l border-line bg-surface shadow-xl sm:w-[400px]"
  >
    <header class="flex items-center gap-2 border-b border-line px-4 py-3">
      <Sparkles :size="18" class="text-brand" aria-hidden="true" />
      <div class="flex-1">
        <h2 class="text-section font-semibold">Ask Vantage</h2>
        <p class="text-micro text-ink-secondary">
          {{ mode === 'model' ? 'Model mode' : 'Guided mode · offline, fixed answers' }}
        </p>
      </div>
      <button
        type="button"
        class="rounded p-1 text-ink-secondary hover:bg-page"
        aria-label="Clear conversation"
        @click="clear"
      >
        <Trash2 :size="16" />
      </button>
      <button
        type="button"
        class="rounded p-1 text-ink-secondary hover:bg-page"
        aria-label="Close assistant"
        @click="ui.closeAssistant()"
      >
        <X :size="18" />
      </button>
    </header>

    <div id="assistant-log" class="flex-1 space-y-3 overflow-y-auto px-4 py-4" aria-live="polite">
      <div v-if="messages.length === 0" class="space-y-3">
        <p class="text-sm text-ink-secondary">
          I can read your campaigns, spend, revenue, attribution and budget suggestions. I cannot
          create, edit, delete, spend, retry or recalculate.
        </p>
        <div class="space-y-2">
          <button
            v-for="suggestion in suggestions"
            :key="suggestion"
            type="button"
            class="w-full rounded border border-line px-3 py-2 text-left text-sm hover:border-brand hover:bg-brand-soft"
            @click="send(suggestion)"
          >
            {{ suggestion }}
          </button>
        </div>
      </div>

      <template v-for="(message, index) in messages" :key="index">
        <div
          class="max-w-[92%] rounded-card px-3 py-2 text-sm"
          :class="
            message.role === 'user'
              ? 'ml-auto bg-brand text-white'
              : 'mr-auto border border-line bg-page text-ink'
          "
        >
          <p class="whitespace-pre-line">{{ message.text }}</p>
        </div>

        <div v-if="message.reply" class="space-y-2">
          <div
            v-for="card in message.reply.cards"
            :key="card.title + card.type"
            class="rounded-card border border-line p-3"
          >
            <p class="text-xs font-semibold">{{ card.title }}</p>
            <p v-if="card.subtitle" class="text-micro text-ink-secondary">{{ card.subtitle }}</p>
            <dl class="mt-2 space-y-1">
              <div v-for="row in card.rows" :key="row.label" class="flex items-baseline justify-between gap-2">
                <dt class="text-xs text-ink-secondary">{{ row.label }}</dt>
                <dd class="text-right text-xs font-medium tabular">
                  {{ row.value }}
                  <span v-if="row.detail" class="block text-micro font-normal text-ink-secondary">
                    {{ row.detail }}
                  </span>
                </dd>
              </div>
            </dl>
          </div>

          <details class="text-micro text-ink-secondary">
            <summary class="cursor-pointer">Assumptions and trace</summary>
            <ul class="mt-1 list-disc pl-4">
              <li v-for="assumption in message.reply.assumptions" :key="assumption">{{ assumption }}</li>
              <li>Correlation id {{ message.reply.correlationId }}</li>
            </ul>
          </details>

          <div v-if="message.reply.suggestions.length" class="flex flex-wrap gap-1">
            <button
              v-for="suggestion in message.reply.suggestions.slice(0, 3)"
              :key="suggestion"
              type="button"
              class="rounded-full border border-line px-2 py-0.5 text-micro text-ink-secondary hover:border-brand hover:text-brand"
              @click="send(suggestion)"
            >
              {{ suggestion }}
            </button>
          </div>
        </div>
      </template>

      <LatticeLoader v-if="busy" status="working" label="Thinking" />
      <p v-if="error" role="alert" class="text-xs text-danger">{{ error }}</p>
    </div>

    <form class="border-t border-line px-4 py-3" @submit.prevent="send()">
      <label for="assistant-input" class="sr-only">Message</label>
      <textarea
        id="assistant-input"
        v-model="draft"
        rows="2"
        maxlength="1000"
        class="w-full resize-none rounded border border-line px-3 py-2 text-sm focus:border-brand focus:outline-none"
        placeholder="Ask about spend, ROAS, channels or budget…"
        @keydown.enter.exact.prevent="send()"
      />
      <div class="mt-2 flex items-center justify-between">
        <span class="text-micro text-ink-secondary">{{ draft.length }}/1000</span>
        <div class="flex gap-2">
          <button
            v-if="busy"
            type="button"
            class="rounded border border-line px-3 py-1.5 text-xs"
            @click="stop"
          >
            Stop
          </button>
          <button
            type="submit"
            :disabled="busy || draft.trim().length === 0"
            class="inline-flex items-center gap-1 rounded bg-brand px-3 py-1.5 text-xs font-medium text-white hover:bg-brand-hover disabled:opacity-50"
          >
            <Send :size="13" aria-hidden="true" />
            Send
          </button>
        </div>
      </div>
    </form>
  </aside>
</template>
