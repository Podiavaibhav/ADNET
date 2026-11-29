<script setup lang="ts">
import { onMounted, ref } from 'vue'

import EmptyState from '@/components/ui/EmptyState.vue'
import InlineError from '@/components/InlineError.vue'
import { api, query } from '@/lib/api'
import { dateTime } from '@/lib/format'
import type { AuditRow, Paged } from '@/types'

const page = ref<Paged<AuditRow> | null>(null)
const loading = ref(true)
const error = ref('')
const entity = ref('')
const action = ref('')

async function load() {
  loading.value = true
  error.value = ''
  try {
    page.value = await api.get<Paged<AuditRow>>(
      `/audit-logs${query({ pageSize: 25, entity: entity.value || undefined, action: action.value || undefined })}`,
    )
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not load the audit log.'
  } finally {
    loading.value = false
  }
}

function pretty(changes: string): string {
  try {
    return JSON.stringify(JSON.parse(changes), null, 2)
  } catch {
    return changes
  }
}

onMounted(load)
</script>

<template>
  <section class="space-y-4">
    <div class="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-3">
      <div>
        <label for="audit-entity" class="block text-[11px] font-medium text-ink-secondary">Entity</label>
        <select
          id="audit-entity"
          v-model="entity"
          class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
          @change="load"
        >
          <option value="">All</option>
          <option value="Campaign">Campaign</option>
          <option value="Advertiser">Advertiser</option>
          <option value="User">User</option>
          <option value="ApiKey">ApiKey</option>
        </select>
      </div>
      <div>
        <label for="audit-action" class="block text-[11px] font-medium text-ink-secondary">Action contains</label>
        <input
          id="audit-action"
          v-model="action"
          class="mt-1 rounded border border-line px-2 py-1.5 text-sm"
          placeholder="campaign."
          @keyup.enter="load"
        />
      </div>
      <p class="ml-auto text-[11px] text-ink-secondary">
        Audit rows are append-only for the app login: no edit or delete endpoint exists.
      </p>
    </div>

    <InlineError v-if="error" :message="error" @retry="load" />
    <EmptyState
      v-if="!loading && (page?.items.length ?? 0) === 0"
      title="No audit entries"
      description="Changes to campaigns, advertisers, users and API keys are recorded here in the same transaction as the change."
    />

    <div v-else class="rounded-card border border-line bg-surface">
      <div class="overflow-x-auto">
        <table class="w-full min-w-[820px] text-left text-sm">
          <thead class="bg-page text-[11px] uppercase tracking-wide text-ink-secondary">
            <tr>
              <th class="px-4 py-2 font-medium">When (UTC)</th>
              <th class="px-4 py-2 font-medium">Actor</th>
              <th class="px-4 py-2 font-medium">Action</th>
              <th class="px-4 py-2 font-medium">Entity</th>
              <th class="px-4 py-2 font-medium">Before and after</th>
            </tr>
          </thead>
          <tbody class="divide-y divide-line">
            <tr v-for="row in page?.items ?? []" :key="row.id" class="align-top hover:bg-page">
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ dateTime(row.at) }}</td>
              <td class="px-4 py-2 text-xs">{{ row.actorEmail ?? row.actorId ?? 'system' }}</td>
              <td class="px-4 py-2 text-xs font-medium">{{ row.action }}</td>
              <td class="px-4 py-2 text-xs text-ink-secondary">
                {{ row.entity }}
                <span class="block break-all text-[10px]">{{ row.entityId }}</span>
              </td>
              <td class="px-4 py-2">
                <details>
                  <summary class="cursor-pointer text-xs text-brand">View changes</summary>
                  <pre class="mt-1 max-w-xl overflow-x-auto whitespace-pre-wrap break-all rounded bg-page p-2 text-[10px]">{{ pretty(row.changes) }}</pre>
                </details>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>
  </section>
</template>
