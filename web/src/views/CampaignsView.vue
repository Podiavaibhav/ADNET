<script setup lang="ts">
import { ArrowDown, ArrowUp, Plus, Search } from 'lucide-vue-next'
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import CampaignDrawer from '@/components/CampaignDrawer.vue'
import EmptyState from '@/components/ui/EmptyState.vue'
import InlineError from '@/components/InlineError.vue'
import StatusBadge from '@/components/StatusBadge.vue'
import { api, query } from '@/lib/api'
import { DASH, date, money } from '@/lib/format'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import type { Advertiser, Campaign, Paged } from '@/types'

const auth = useAuthStore()
const ui = useUiStore()
const route = useRoute()
const router = useRouter()

const advertisers = ref<Advertiser[]>([])
const page = ref<Paged<Campaign> | null>(null)
const loading = ref(true)
const error = ref('')
const drawerOpen = ref(false)

const filters = reactive({
  search: '',
  advertiserId: '',
  channel: '',
  status: '',
  sort: 'createdAt',
  direction: 'desc',
  page: 1,
})

function syncFromQuery() {
  filters.search = typeof route.query.search === 'string' ? route.query.search : ''
  filters.advertiserId = typeof route.query.advertiserId === 'string' ? route.query.advertiserId : ''
  filters.channel = typeof route.query.channel === 'string' ? route.query.channel : ''
  filters.status = typeof route.query.status === 'string' ? route.query.status : ''
  filters.sort = typeof route.query.sort === 'string' ? route.query.sort : 'createdAt'
  filters.direction = typeof route.query.direction === 'string' ? route.query.direction : 'desc'
  filters.page = Number(route.query.page) || 1
}

async function load() {
  loading.value = true
  error.value = ''
  try {
    page.value = await api.get<Paged<Campaign>>(
      `/campaigns${query({
        page: filters.page,
        pageSize: 10,
        search: filters.search || undefined,
        advertiserId: filters.advertiserId || (auth.isViewer ? auth.user?.advertiserId : undefined),
        channel: filters.channel || undefined,
        status: filters.status || undefined,
        sort: filters.sort,
        direction: filters.direction,
      })}`,
    )
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not load campaigns.'
  } finally {
    loading.value = false
  }
}

function apply() {
  filters.page = 1
  void router.replace({
    query: {
      ...(filters.search ? { search: filters.search } : {}),
      ...(filters.advertiserId ? { advertiserId: filters.advertiserId } : {}),
      ...(filters.channel ? { channel: filters.channel } : {}),
      ...(filters.status ? { status: filters.status } : {}),
      sort: filters.sort,
      direction: filters.direction,
      page: filters.page > 1 ? String(filters.page) : undefined,
    },
  })
}

function sortBy(field: string) {
  if (filters.sort === field) {
    filters.direction = filters.direction === 'asc' ? 'desc' : 'asc'
  } else {
    filters.sort = field
    filters.direction = 'asc'
  }
  apply()
}

function goTo(next: number) {
  filters.page = next
  apply()
}

const totalPages = computed(() =>
  page.value ? Math.max(1, Math.ceil(page.value.total / page.value.pageSize)) : 1,
)

onMounted(async () => {
  syncFromQuery()
  try {
    advertisers.value = await api.get<Advertiser[]>('/advertisers')
  } catch {
    advertisers.value = []
  }
  await load()
})

watch(
  () => route.query,
  () => {
    syncFromQuery()
    void load()
  },
)

function onSaved() {
  drawerOpen.value = false
  ui.notify('Campaign saved.')
  void load()
}
</script>

<template>
  <section class="space-y-4">
    <div class="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-3">
      <div class="min-w-[12rem] flex-1">
        <label for="campaign-search" class="block text-[11px] font-medium text-ink-secondary">Search</label>
        <div class="relative mt-1">
          <Search :size="15" class="absolute left-2 top-2.5 text-ink-secondary" aria-hidden="true" />
          <input
            id="campaign-search"
            v-model="filters.search"
            class="w-full rounded border border-line py-1.5 pl-8 pr-2 text-sm"
            placeholder="Campaign name"
            @keyup.enter="apply"
          />
        </div>
      </div>

      <div v-if="!auth.isViewer">
        <label for="filter-advertiser" class="block text-[11px] font-medium text-ink-secondary">Advertiser</label>
        <select
          id="filter-advertiser"
          v-model="filters.advertiserId"
          class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
          @change="apply"
        >
          <option value="">All</option>
          <option v-for="advertiser in advertisers" :key="advertiser.id" :value="advertiser.id">
            {{ advertiser.name }}
          </option>
        </select>
      </div>

      <div>
        <label for="filter-channel" class="block text-[11px] font-medium text-ink-secondary">Channel</label>
        <select
          id="filter-channel"
          v-model="filters.channel"
          class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
          @change="apply"
        >
          <option value="">All</option>
          <option v-for="channel in ['Search', 'Social', 'Display', 'Video']" :key="channel" :value="channel">
            {{ channel }}
          </option>
        </select>
      </div>

      <div>
        <label for="filter-status" class="block text-[11px] font-medium text-ink-secondary">Status</label>
        <select
          id="filter-status"
          v-model="filters.status"
          class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
          @change="apply"
        >
          <option value="">All</option>
          <option v-for="status in ['Draft', 'Active', 'Paused', 'Completed']" :key="status" :value="status">
            {{ status }}
          </option>
        </select>
      </div>

      <button
        type="button"
        class="text-sm text-ink-secondary underline"
        @click="((filters.search = ''), (filters.advertiserId = ''), (filters.channel = ''), (filters.status = ''), apply())"
      >
        Clear
      </button>

      <button
        v-if="auth.canWriteCampaigns"
        type="button"
        class="ml-auto inline-flex items-center gap-1.5 rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-indigo-600"
        @click="drawerOpen = true"
      >
        <Plus :size="16" aria-hidden="true" />
        New campaign
      </button>
    </div>

    <InlineError v-if="error" :message="error" @retry="load" />

    <EmptyState
      v-if="!loading && page && page.items.length === 0"
      title="No campaigns found"
      description="Adjust the filters, or create a draft campaign to get started."
    />

    <div v-if="page && page.items.length > 0" class="rounded-card border border-line bg-surface">
      <div class="overflow-x-auto">
        <table class="w-full min-w-[900px] text-left text-sm">
          <thead class="bg-page text-[11px] uppercase tracking-wide text-ink-secondary">
            <tr>
              <th class="px-4 py-2 font-medium">
                <button type="button" class="inline-flex items-center gap-1" @click="sortBy('name')">
                  Campaign
                  <component
                    :is="filters.direction === 'asc' ? ArrowUp : ArrowDown"
                    v-if="filters.sort === 'name'"
                    :size="12"
                    aria-hidden="true"
                  />
                </button>
              </th>
              <th class="px-4 py-2 font-medium">Advertiser</th>
              <th class="px-4 py-2 font-medium">Channel</th>
              <th class="px-4 py-2 font-medium">Status</th>
              <th class="px-4 py-2 font-medium">Dates (UTC)</th>
              <th class="px-4 py-2 font-medium">Budget used</th>
              <th class="px-4 py-2 text-right font-medium">
                <button type="button" class="inline-flex items-center gap-1" @click="sortBy('spent')">
                  Spend
                  <component
                    :is="filters.direction === 'asc' ? ArrowUp : ArrowDown"
                    v-if="filters.sort === 'spent'"
                    :size="12"
                    aria-hidden="true"
                  />
                </button>
              </th>
              <th class="px-4 py-2 text-right font-medium">Budget</th>
            </tr>
          </thead>
          <tbody class="divide-y divide-line">
            <tr v-for="campaign in page.items" :key="campaign.id" class="hover:bg-page">
              <td class="px-4 py-2">
                <RouterLink :to="`/campaigns/${campaign.id}`" class="font-medium text-brand hover:underline">
                  {{ campaign.name }}
                </RouterLink>
              </td>
              <td class="px-4 py-2 text-ink-secondary">{{ campaign.advertiserName }}</td>
              <td class="px-4 py-2 text-ink-secondary">{{ campaign.channel }}</td>
              <td class="px-4 py-2"><StatusBadge :status="campaign.status" /></td>
              <td class="px-4 py-2 text-xs text-ink-secondary">
                {{ date(campaign.startDate) }} – {{ date(campaign.endDate) }}
              </td>
              <td class="px-4 py-2">
                <div class="flex items-center gap-2">
                  <div class="h-1.5 w-24 overflow-hidden rounded-full bg-page">
                    <div
                      class="h-full rounded-full"
                      :class="campaign.budgetUsedPercent >= 90 ? 'bg-danger' : 'bg-brand'"
                      :style="{ width: `${Math.min(100, campaign.budgetUsedPercent)}%` }"
                    />
                  </div>
                  <span class="text-xs tabular text-ink-secondary">
                    {{ campaign.budgetUsedPercent.toFixed(1) }}%
                  </span>
                </div>
              </td>
              <td class="px-4 py-2 text-right tabular">{{ money(campaign.spent) }}</td>
              <td class="px-4 py-2 text-right tabular">{{ money(campaign.budget) }}</td>
            </tr>
          </tbody>
        </table>
      </div>

      <div class="flex items-center justify-between border-t border-line px-4 py-3 text-xs text-ink-secondary">
        <p>
          {{ page.total }} campaign{{ page.total === 1 ? '' : 's' }} · page {{ page.page }} of {{ totalPages }}
        </p>
        <div class="flex gap-2">
          <button
            type="button"
            class="rounded border border-line px-2 py-1 disabled:opacity-40"
            :disabled="page.page <= 1"
            @click="goTo(page.page - 1)"
          >
            Previous
          </button>
          <button
            type="button"
            class="rounded border border-line px-2 py-1 disabled:opacity-40"
            :disabled="page.page >= totalPages"
            @click="goTo(page.page + 1)"
          >
            Next
          </button>
        </div>
      </div>
    </div>

    <div v-if="loading" class="text-sm text-ink-secondary">Loading campaigns…</div>

    <p v-if="page && page.items.length" class="text-[11px] text-ink-secondary">
      Last refreshed {{ DASH }} budget changes use row versions; stale edits return a conflict.
    </p>

    <CampaignDrawer
      v-if="drawerOpen"
      :campaign="null"
      :advertisers="advertisers"
      @close="drawerOpen = false"
      @saved="onSaved"
    />
  </section>
</template>
