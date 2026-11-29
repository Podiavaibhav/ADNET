<script setup lang="ts">
import { KeyRound, Plus, ShieldCheck } from 'lucide-vue-next'
import { onMounted, reactive, ref } from 'vue'

import Drawer from '@/components/Drawer.vue'
import InlineError from '@/components/InlineError.vue'
import { api } from '@/lib/api'
import { date, dateTime } from '@/lib/format'
import { useUiStore } from '@/stores/ui'
import type { Advertiser, ApiKeyRow, CreatedApiKey, Paged, Role, UserRow } from '@/types'

const ui = useUiStore()

const users = ref<Paged<UserRow> | null>(null)
const keys = ref<ApiKeyRow[]>([])
const advertisers = ref<Advertiser[]>([])
const loading = ref(true)
const error = ref('')
const userOpen = ref(false)
const busy = ref(false)

const form = reactive({
  email: '',
  password: '',
  role: 'CampaignManager' as Role,
  advertiserId: '',
})
const formError = ref('')
const createdKey = ref<CreatedApiKey | null>(null)

async function load() {
  loading.value = true
  error.value = ''
  try {
    const [userPage, apiKeys, advertiserList] = await Promise.all([
      api.get<Paged<UserRow>>('/users?pageSize=50'),
      api.get<ApiKeyRow[]>('/api-keys'),
      api.get<Advertiser[]>('/advertisers?includeInactive=true'),
    ])
    users.value = userPage
    keys.value = apiKeys
    advertisers.value = advertiserList
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not load settings.'
  } finally {
    loading.value = false
  }
}

function openCreate() {
  form.email = ''
  form.password = ''
  form.role = 'CampaignManager'
  form.advertiserId = advertisers.value[0]?.id ?? ''
  formError.value = ''
  userOpen.value = true
}

async function createUser() {
  formError.value = ''
  if (form.password.length < 12) {
    formError.value = 'Password must be at least 12 characters.'
    return
  }
  if (form.role === 'AdvertiserViewer' && !form.advertiserId) {
    formError.value = 'A viewer must be linked to one advertiser.'
    return
  }

  busy.value = true
  try {
    await api.post('/users', {
      email: form.email.trim(),
      password: form.password,
      role: form.role,
      advertiserId: form.role === 'AdvertiserViewer' ? form.advertiserId : null,
    })
    userOpen.value = false
    ui.notify('User created.')
    await load()
  } catch (caught) {
    formError.value = caught instanceof Error ? caught.message : 'Create failed.'
  } finally {
    busy.value = false
  }
}

async function toggleActive(user: UserRow) {
  error.value = ''
  try {
    await api.patch(`/users/${user.id}`, { isActive: !user.isActive })
    await load()
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Update failed.'
  }
}

async function createKey() {
  busy.value = true
  error.value = ''
  try {
    createdKey.value = await api.post<CreatedApiKey>('/api-keys')
    await load()
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not create the API key.'
  } finally {
    busy.value = false
  }
}

async function revoke(key: ApiKeyRow) {
  if (!window.confirm(`Revoke the key with prefix ${key.prefix}? Ingestion with it will fail.`)) return
  try {
    await api.delete(`/api-keys/${key.id}`)
    ui.notify('API key revoked.')
    await load()
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Revoke failed.'
  }
}

onMounted(load)
</script>

<template>
  <section class="space-y-6">
    <InlineError v-if="error" :message="error" @retry="load" />
    <p v-if="loading" class="text-sm text-ink-secondary">Loading settings…</p>

    <div v-else class="rounded-card border border-line bg-surface">
      <div class="flex items-center justify-between border-b border-line px-4 py-3">
        <div>
          <h2 class="text-section font-semibold">Users</h2>
          <p class="text-xs text-ink-secondary">Scoped to {{ users?.items[0] ? 'this agency' : 'this agency' }}.</p>
        </div>
        <button
          type="button"
          class="inline-flex items-center gap-1.5 rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-indigo-600"
          @click="openCreate"
        >
          <Plus :size="16" aria-hidden="true" />
          New user
        </button>
      </div>
      <div class="overflow-x-auto">
        <table class="w-full min-w-[680px] text-left text-sm">
          <thead class="bg-page text-[11px] uppercase tracking-wide text-ink-secondary">
            <tr>
              <th class="px-4 py-2 font-medium">Email</th>
              <th class="px-4 py-2 font-medium">Role</th>
              <th class="px-4 py-2 font-medium">Advertiser</th>
              <th class="px-4 py-2 font-medium">Created (UTC)</th>
              <th class="px-4 py-2 font-medium">Active</th>
            </tr>
          </thead>
          <tbody class="divide-y divide-line">
            <tr v-for="user in users?.items ?? []" :key="user.id" class="hover:bg-page">
              <td class="px-4 py-2 font-medium">{{ user.email }}</td>
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ user.role }}</td>
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ user.advertiserName ?? '—' }}</td>
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ date(user.createdAt.slice(0, 10)) }}</td>
              <td class="px-4 py-2">
                <button
                  type="button"
                  class="rounded-full border px-2 py-0.5 text-[11px] font-medium"
                  :class="user.isActive ? 'border-emerald-200 bg-emerald-50 text-ok' : 'border-line bg-page text-ink-secondary'"
                  @click="toggleActive(user)"
                >
                  {{ user.isActive ? 'Active' : 'Inactive' }}
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <div v-if="!loading" class="rounded-card border border-line bg-surface">
      <div class="flex flex-wrap items-center justify-between gap-2 border-b border-line px-4 py-3">
        <div>
          <h2 class="text-section font-semibold">Ingestion API keys</h2>
          <p class="text-xs text-ink-secondary">
            Shown once at creation. Stored as a SHA-256 hash with an 8-character prefix for identification.
          </p>
        </div>
        <button
          type="button"
          :disabled="busy"
          class="inline-flex items-center gap-1.5 rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-indigo-600 disabled:opacity-60"
          @click="createKey"
        >
          <KeyRound :size="16" aria-hidden="true" />
          Create key
        </button>
      </div>

      <div v-if="createdKey" class="m-4 rounded border border-amber-200 bg-amber-50 p-3">
        <p class="text-xs font-semibold text-warn">Copy this key now. It will not be shown again.</p>
        <code class="mt-1 block break-all text-xs">{{ createdKey.key }}</code>
        <button type="button" class="mt-2 text-[11px] font-medium underline" @click="createdKey = null">
          I have copied it
        </button>
      </div>

      <div class="overflow-x-auto">
        <table class="w-full min-w-[620px] text-left text-sm">
          <thead class="bg-page text-[11px] uppercase tracking-wide text-ink-secondary">
            <tr>
              <th class="px-4 py-2 font-medium">Prefix</th>
              <th class="px-4 py-2 font-medium">Created (UTC)</th>
              <th class="px-4 py-2 font-medium">Status</th>
              <th class="px-4 py-2" />
            </tr>
          </thead>
          <tbody class="divide-y divide-line">
            <tr v-for="key in keys" :key="key.id">
              <td class="px-4 py-2 font-mono text-xs">{{ key.prefix }}</td>
              <td class="px-4 py-2 text-xs text-ink-secondary">{{ dateTime(key.createdAt) }}</td>
              <td class="px-4 py-2 text-xs">{{ key.isActive ? 'Active' : `Revoked ${key.revokedAt ? date(key.revokedAt.slice(0, 10)) : ''}` }}</td>
              <td class="px-4 py-2 text-right">
                <button
                  v-if="key.isActive"
                  type="button"
                  class="text-xs font-medium text-danger hover:underline"
                  @click="revoke(key)"
                >
                  Revoke
                </button>
              </td>
            </tr>
            <tr v-if="keys.length === 0">
              <td colspan="4" class="px-4 py-6 text-center text-ink-secondary">
                No API keys yet. Create one to send events.
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <div class="border-t border-line px-4 py-3 text-[11px] text-ink-secondary">
        <p class="flex items-center gap-1.5">
          <ShieldCheck :size="13" aria-hidden="true" />
          Ingestion: <code>POST /api/v1/ingest/events</code> with header <code>X-Api-Key</code>.
          Rate limit: 60 batches per minute per key; bodies up to 1 MB.
        </p>
        <p class="mt-1">
          The API never uses the <code>sa</code> login. Migrations run as <code>adpilot_migrator</code>,
          runtime as <code>adpilot_app</code>.
        </p>
      </div>
    </div>

    <Drawer v-if="userOpen" title="New user" description="Role changes are audited." @close="userOpen = false">
      <form class="space-y-4" @submit.prevent="createUser">
        <div>
          <label for="user-email" class="block text-xs font-medium text-ink-secondary">Email</label>
          <input
            id="user-email"
            v-model="form.email"
            type="email"
            required
            class="mt-1 w-full rounded border border-line px-3 py-2 text-sm"
          />
        </div>
        <div>
          <label for="user-password" class="block text-xs font-medium text-ink-secondary">
            Temporary password (12+ characters)
          </label>
          <input
            id="user-password"
            v-model="form.password"
            type="text"
            required
            minlength="12"
            class="mt-1 w-full rounded border border-line px-3 py-2 text-sm"
          />
        </div>
        <div>
          <label for="user-role" class="block text-xs font-medium text-ink-secondary">Role</label>
          <select
            id="user-role"
            v-model="form.role"
            class="mt-1 w-full rounded border border-line bg-surface px-3 py-2 text-sm"
          >
            <option value="AgencyAdmin">Agency admin</option>
            <option value="CampaignManager">Campaign manager</option>
            <option value="AdvertiserViewer">Advertiser viewer</option>
          </select>
        </div>
        <div v-if="form.role === 'AdvertiserViewer'">
          <label for="user-advertiser" class="block text-xs font-medium text-ink-secondary">Advertiser</label>
          <select
            id="user-advertiser"
            v-model="form.advertiserId"
            class="mt-1 w-full rounded border border-line bg-surface px-3 py-2 text-sm"
          >
            <option v-for="advertiser in advertisers" :key="advertiser.id" :value="advertiser.id">
              {{ advertiser.name }}
            </option>
          </select>
        </div>
        <p v-if="formError" role="alert" class="text-sm text-danger">{{ formError }}</p>
        <div class="flex justify-end gap-2 border-t border-line pt-4">
          <button type="button" class="rounded border border-line px-3 py-2 text-sm" @click="userOpen = false">
            Cancel
          </button>
          <button
            type="submit"
            :disabled="busy"
            class="rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-indigo-600 disabled:opacity-60"
          >
            {{ busy ? 'Creating…' : 'Create user' }}
          </button>
        </div>
      </form>
    </Drawer>
  </section>
</template>
