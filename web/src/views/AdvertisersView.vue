<script setup lang="ts">
import { Plus } from 'lucide-vue-next'
import { onMounted, reactive, ref } from 'vue'

import Drawer from '@/components/Drawer.vue'
import InlineError from '@/components/InlineError.vue'
import StatusBadge from '@/components/StatusBadge.vue'
import { api } from '@/lib/api'
import { date } from '@/lib/format'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import type { Advertiser } from '@/types'

const auth = useAuthStore()
const ui = useUiStore()

const advertisers = ref<Advertiser[]>([])
const loading = ref(true)
const error = ref('')
const includeInactive = ref(true)
const open = ref(false)
const editing = ref<Advertiser | null>(null)
const form = reactive({ name: '', isActive: true })
const formError = ref('')
const busy = ref(false)

async function load() {
  loading.value = true
  error.value = ''
  try {
    advertisers.value = await api.get<Advertiser[]>(`/advertisers?includeInactive=${includeInactive.value}`)
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not load advertisers.'
  } finally {
    loading.value = false
  }
}

function startCreate() {
  editing.value = null
  form.name = ''
  form.isActive = true
  formError.value = ''
  open.value = true
}

function startEdit(advertiser: Advertiser) {
  editing.value = advertiser
  form.name = advertiser.name
  form.isActive = advertiser.isActive
  formError.value = ''
  open.value = true
}

async function submit() {
  formError.value = ''
  if (form.name.trim().length < 1 || form.name.trim().length > 120) {
    formError.value = 'Name must be 1 to 120 characters.'
    return
  }

  busy.value = true
  try {
    const body = { name: form.name.trim(), isActive: form.isActive }
    if (editing.value) {
      await api.put(`/advertisers/${editing.value.id}`, body)
    } else {
      await api.post('/advertisers', body)
    }
    open.value = false
    ui.notify('Advertiser saved.')
    await load()
  } catch (caught) {
    formError.value = caught instanceof Error ? caught.message : 'Save failed.'
  } finally {
    busy.value = false
  }
}

onMounted(load)
</script>

<template>
  <section class="space-y-4">
    <div class="flex flex-wrap items-center gap-3 rounded-card border border-line bg-surface p-3">
      <label class="inline-flex items-center gap-2 text-sm">
        <input v-model="includeInactive" type="checkbox" class="size-4" @change="load" />
        Include inactive
      </label>
      <button
        v-if="auth.isAdmin"
        type="button"
        class="ml-auto inline-flex items-center gap-1.5 rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-brand-hover"
        @click="startCreate"
      >
        <Plus :size="16" aria-hidden="true" />
        New advertiser
      </button>
    </div>

    <InlineError v-if="error" :message="error" @retry="load" />
    <p v-if="loading" class="text-sm text-ink-secondary">Loading advertisers…</p>

    <div v-else class="rounded-card border border-line bg-surface">
      <div class="overflow-x-auto">
        <table class="w-full min-w-[640px] text-left text-sm">
          <thead class="bg-page text-micro uppercase tracking-wide text-ink-secondary">
            <tr>
              <th class="px-4 py-2 font-medium">Advertiser</th>
              <th class="px-4 py-2 font-medium">Status</th>
              <th class="px-4 py-2 text-right font-medium">Campaigns</th>
              <th class="px-4 py-2 font-medium">Created (UTC)</th>
              <th v-if="auth.isAdmin" class="px-4 py-2" />
            </tr>
          </thead>
          <tbody class="divide-y divide-line">
            <tr v-for="advertiser in advertisers" :key="advertiser.id" class="hover:bg-page">
              <td class="px-4 py-2 font-medium">{{ advertiser.name }}</td>
              <td class="px-4 py-2">
                <StatusBadge :status="advertiser.isActive ? 'Active' : 'Inactive'" />
              </td>
              <td class="px-4 py-2 text-right tabular">{{ advertiser.campaignCount }}</td>
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ date(advertiser.createdAt.slice(0, 10)) }}</td>
              <td v-if="auth.isAdmin" class="px-4 py-2 text-right">
                <button
                  type="button"
                  class="text-xs font-medium text-brand hover:underline"
                  @click="startEdit(advertiser)"
                >
                  Edit
                </button>
              </td>
            </tr>
            <tr v-if="advertisers.length === 0">
              <td colspan="5" class="px-4 py-6 text-center text-ink-secondary">
                No advertisers yet. An admin can create the first one.
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <Drawer
      v-if="open"
      :title="editing ? 'Edit advertiser' : 'New advertiser'"
      description="Deactivating an advertiser stops new campaigns but keeps history."
      @close="open = false"
    >
      <form class="space-y-4" @submit.prevent="submit">
        <div>
          <label for="advertiser-name" class="block text-xs font-medium text-ink-secondary">Name</label>
          <input
            id="advertiser-name"
            v-model="form.name"
            maxlength="120"
            class="mt-1 w-full rounded border px-3 py-2 text-sm"
            :class="formError ? 'border-danger' : 'border-line'"
          />
        </div>
        <label class="flex items-center gap-2 text-sm">
          <input v-model="form.isActive" type="checkbox" class="size-4" />
          Active
        </label>
        <p v-if="formError" role="alert" class="text-sm text-danger">{{ formError }}</p>
        <div class="flex justify-end gap-2 border-t border-line pt-4">
          <button type="button" class="rounded border border-line px-3 py-2 text-sm" @click="open = false">
            Cancel
          </button>
          <button
            type="submit"
            :disabled="busy"
            class="rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-brand-hover disabled:opacity-60"
          >
            {{ busy ? 'Saving…' : 'Save' }}
          </button>
        </div>
      </form>
    </Drawer>
  </section>
</template>
