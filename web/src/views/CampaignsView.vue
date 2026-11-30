<script setup lang="ts">
import { ArrowDown, ArrowUp, Plus, Search } from 'lucide-vue-next'
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import CampaignDrawer from '@/components/CampaignDrawer.vue'
import EmptyState from '@/components/ui/EmptyState.vue'
import InlineError from '@/components/InlineError.vue'
import StatusBadge from '@/components/StatusBadge.vue'
import { api, query } from '@/lib/api'
import { date, money } from '@/lib/format'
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

function budgetBarColor(pct: number) {
  if (pct >= 95) return 'bg-danger'
  if (pct >= 80) return 'bg-warn'
  return 'bg-brand'
}

onMounted(async () => {
  syncFromQuery()

  const cachedAds = api.getCached<Advertiser[]>('/advertisers')
  if (cachedAds) advertisers.value = cachedAds

  api.get<Advertiser[]>('/advertisers').then(a => advertisers.value = a).catch(() => {})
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
    <!-- Filter bar -->
    <div class="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-3">
      <div class="min-w-[12rem] flex-1">
        <label for="campaign-search" class="block text-micro font-medium text-ink-tertiary">Search</label>
        <div class="relative mt-1">
          <Search :size="14" class="absolute left-2.5 top-2.5 text-ink-tertiary" aria-hidden="true" />
          <input
            id="campaign-search"
            v-model="filters.search"
            class="w-full rounded-[6px] border border-line bg-page py-1.5 pl-8 pr-2 text-body placeholder:text-ink-tertiary focus:border-brand focus:bg-surface focus:outline-none"
            placeholder="Campaign name"
            @keyup.enter="apply"
          />
        </div>
      </div>

      <div v-if="!auth.isViewer">
        <label for="filter-advertiser" class="block text-micro font-medium text-ink-tertiary">Advertiser</label>
        <select
          id="filter-advertiser"
          v-model="filters.advertiserId"
          class="mt-1 rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
          @change="apply"
        >
          <option value="">All</option>
          <option v-for="advertiser in advertisers" :key="advertiser.id" :value="advertiser.id">
            {{ advertiser.name }}
          </option>
        </select>
      </div>

      <div>
        <label for="filter-channel" class="block text-micro font-medium text-ink-tertiary">Channel</label>
        <select
          id="filter-channel"
          v-model="filters.channel"
          class="mt-1 rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
          @change="apply"
        >
          <option value="">All</option>
          <option v-for="channel in ['Search', 'Social', 'Display', 'Video']" :key="channel" :value="channel">
            {{ channel }}
          </option>
        </select>
      </div>

      <div>
        <label for="filter-status" class="block text-micro font-medium text-ink-tertiary">Status</label>
        <select
          id="filter-status"
          v-model="filters.status"
          class="mt-1 rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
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
        class="text-body text-ink-tertiary hover:text-ink-secondary"
        @click="((filters.search = ''), (filters.advertiserId = ''), (filters.channel = ''), (filters.status = ''), apply())"
      >
        Clear filters
      </button>

      <button
        v-if="auth.canWriteCampaigns"
        type="button"
        class="ml-auto inline-flex items-center gap-1.5 rounded-[8px] bg-brand px-3.5 py-2 text-body font-medium text-white hover:bg-brand-hover"
        @click="drawerOpen = true"
      >
        <Plus :size="15" aria-hidden="true" />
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
        <table class="w-full min-w-[900px] text-left text-body">
          <thead class="border-b border-line bg-page text-micro uppercase tracking-wide text-ink-tertiary">
            <tr>
              <th class="px-4 py-2 font-medium">
                <button type="button" class="inline-flex items-center gap-1" @click="sortBy('name')">
                  Campaign
                  <component
                    :is="filters.direction === 'asc' ? ArrowUp : ArrowDown"
                    v-if="filters.sort === 'name'"
                    :size="11"
                    aria-hidden="true"
                  />
                </button>
              </th>
              <th class="px-4 py-2 font-medium">Advertiser</th>
              <th class="px-4 py-2 font-medium">Channel</th>
              <th class="px-4 py-2 font-medium">Status</th>
              <th class="px-4 py-2 font-medium">Dates</th>
              <th class="px-4 py-2 font-medium">Budget</th>
              <th class="px-4 py-2 text-right font-medium">
                <button type="button" class="inline-flex items-center gap-1" @click="sortBy('spent')">
                  Spend
                  <component
                    :is="filters.direction === 'asc' ? ArrowUp : ArrowDown"
                    v-if="filters.sort === 'spent'"
                    :size="11"
                    aria-hidden="true"
                  />
                </button>
              </th>
            </tr>
          </thead>
          <tbody class="divide-y divide-line">
            <tr v-for="campaign in page.items" :key="campaign.id" class="hover:bg-page/50">
              <td class="px-4 py-2.5">
                <RouterLink :to="`/campaigns/${campaign.id}`" class="font-medium text-brand hover:underline">
                  {{ campaign.name }}
                </RouterLink>
              </td>
              <td class="px-4 py-2.5 text-ink-secondary">{{ campaign.advertiserName }}</td>
              <td class="px-4 py-2.5 text-ink-secondary">{{ campaign.channel }}</td>
              <td class="px-4 py-2.5"><StatusBadge :status="campaign.status" /></td>
              <td class="px-4 py-2.5 text-micro text-ink-secondary">
                {{ date(campaign.startDate) }} – {{ date(campaign.endDate) }}
              </td>
              <td class="px-4 py-2.5">
                <div class="space-y-1">
                  <div class="flex items-center justify-between gap-2">
                    <span class="text-micro tabular text-ink-secondary">{{ money(campaign.budget) }}</span>
                    <span class="text-micro tabular" :class="campaign.budgetUsedPercent >= 90 ? 'text-danger font-medium' : 'text-ink-tertiary'">
                      {{ campaign.budgetUsedPercent.toFixed(1) }}%
                    </span>
                  </div>
                  <div class="h-1 w-full overflow-hidden rounded-pill bg-page">
                    <div
                      class="h-full rounded-pill transition-all"
                      :class="budgetBarColor(campaign.budgetUsedPercent)"
                      :style="{ width: `${Math.min(100, campaign.budgetUsedPercent)}%` }"
                    />
                  </div>
                </div>
              </td>
              <td class="px-4 py-2.5 text-right tabular font-medium">{{ money(campaign.spent) }}</td>
            </tr>
          </tbody>
        </table>
      </div>

      <div class="flex items-center justify-between border-t border-line px-4 py-3 text-micro text-ink-tertiary">
        <p>
          {{ page.total }} campaign{{ page.total === 1 ? '' : 's' }} · page {{ page.page }} of {{ totalPages }}
        </p>
        <div class="flex gap-1.5">
          <button
            type="button"
            class="rounded-[6px] border border-line px-2.5 py-1 text-micro hover:bg-page disabled:opacity-40"
            :disabled="page.page <= 1"
            @click="goTo(page.page - 1)"
          >
            Previous
          </button>
          <button
            type="button"
            class="rounded-[6px] border border-line px-2.5 py-1 text-micro hover:bg-page disabled:opacity-40"
            :disabled="page.page >= totalPages"
            @click="goTo(page.page + 1)"
          >
            Next
          </button>
        </div>
      </div>
    </div>

    <div v-if="loading" class="text-body text-ink-tertiary">Loading campaigns…</div>

    <CampaignDrawer
      v-if="drawerOpen"
      :campaign="null"
      :advertisers="advertisers"
      @close="drawerOpen = false"
      @saved="onSaved"
    />
  </section>
</template>
