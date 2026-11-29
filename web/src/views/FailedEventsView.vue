<script setup lang="ts">
import { RotateCcw } from 'lucide-vue-next'
import { computed, onMounted, ref } from 'vue'

import EmptyState from '@/components/ui/EmptyState.vue'
import InlineError from '@/components/InlineError.vue'
import StatusBadge from '@/components/StatusBadge.vue'
import { api, query } from '@/lib/api'
import { dateTime } from '@/lib/format'
import { useUiStore } from '@/stores/ui'
import type { FailedEvent, Paged } from '@/types'

const ui = useUiStore()
const page = ref<Paged<FailedEvent> | null>(null)
const loading = ref(true)
const error = ref('')
const status = ref('Pending')
const busyId = ref<string | null>(null)

async function load() {
  loading.value = true
  error.value = ''
  try {
    page.value = await api.get<Paged<FailedEvent>>(
      `/failed-events${query({ pageSize: 20, status: status.value || undefined })}`,
    )
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not load failed events.'
  } finally {
    loading.value = false
  }
}

async function retry(id: string) {
  busyId.value = id
  error.value = ''
  try {
    await api.post(`/failed-events/${id}/retry`)
    ui.notify('Event requeued with its original id and correlation id.')
    await load()
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Retry failed.'
  } finally {
    busyId.value = null
  }
}

const rows = computed(() => page.value?.items ?? [])

onMounted(load)
</script>

<template>
  <section class="space-y-4">
    <div class="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-3">
      <div>
        <label for="failed-status" class="block text-[11px] font-medium text-ink-secondary">Status</label>
        <select
          id="failed-status"
          v-model="status"
          class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
          @change="load"
        >
          <option value="">All</option>
          <option value="Pending">Pending</option>
          <option value="Retried">Retried</option>
          <option value="Resolved">Resolved</option>
        </select>
      </div>
      <p class="ml-auto max-w-md text-[11px] text-ink-secondary">
        A retry republishes the original payload with the same event id. Deduplication makes it safe:
        a repeat with the same payload is ignored, and the same id with a different payload is kept as
        the first version.
      </p>
    </div>

    <InlineError v-if="error" :message="error" @retry="load" />
    <EmptyState
      v-if="!loading && rows.length === 0"
      title="No failed events"
      description="Dead-lettered events appear here with a safe payload view. Retry requeues them."
    />

    <div v-else class="rounded-card border border-line bg-surface">
      <div class="overflow-x-auto">
        <table class="w-full min-w-[760px] text-left text-sm">
          <thead class="bg-page text-[11px] uppercase tracking-wide text-ink-secondary">
            <tr>
              <th class="px-4 py-2 font-medium">Event</th>
              <th class="px-4 py-2 font-medium">Reason</th>
              <th class="px-4 py-2 text-right font-medium">Attempts</th>
              <th class="px-4 py-2 font-medium">Status</th>
              <th class="px-4 py-2 font-medium">Received (UTC)</th>
              <th class="px-4 py-2" />
            </tr>
          </thead>
          <tbody class="divide-y divide-line">
            <tr v-for="event in rows" :key="event.id" class="hover:bg-page">
              <td class="px-4 py-2 text-xs">
                <code class="break-all">{{ event.eventId }}</code>
                <details class="mt-1">
                  <summary class="cursor-pointer text-[11px] text-brand">Safe details</summary>
                  <pre class="mt-1 whitespace-pre-wrap break-all text-[10px] text-ink-secondary">{{ event.payload }}</pre>
                </details>
              </td>
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ event.reason }}</td>
              <td class="px-4 py-2 text-right tabular">{{ event.attempts }}</td>
              <td class="px-4 py-2"><StatusBadge :status="event.status" /></td>
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ dateTime(event.createdAt) }}</td>
              <td class="px-4 py-2 text-right">
                <button
                  type="button"
                  :disabled="busyId === event.id"
                  class="inline-flex items-center gap-1 rounded border border-line px-2 py-1 text-xs font-medium hover:bg-page disabled:opacity-50"
                  @click="retry(event.id)"
                >
                  <RotateCcw :size="12" aria-hidden="true" />
                  {{ busyId === event.id ? 'Retrying…' : 'Retry' }}
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>
  </section>
</template>
