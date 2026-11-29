<script setup lang="ts">
import { BadgeIndianRupee, Coins, Target, TrendingUp } from 'lucide-vue-next'
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import EChart from '@/components/EChart.vue'
import EmptyState from '@/components/ui/EmptyState.vue'
import InlineError from '@/components/InlineError.vue'
import MetricCard from '@/components/MetricCard.vue'
import StatusBadge from '@/components/StatusBadge.vue'
import { api, query } from '@/lib/api'
import { count, DASH, date, daysAgoUtc, money, percent, ratio, todayUtc } from '@/lib/format'
import { useAuthStore } from '@/stores/auth'
import type { Advertiser, BudgetSuggestion, Dashboard } from '@/types'

const auth = useAuthStore()
const route = useRoute()
const router = useRouter()

const advertisers = ref<Advertiser[]>([])
const data = ref<Dashboard | null>(null)
const suggestion = ref<BudgetSuggestion | null>(null)
const loading = ref(true)
const error = ref('')
let requestId = 0

const filters = reactive({
  from: daysAgoUtc(29),
  to: todayUtc(),
  advertiserId: '',
  channel: '',
  model: 'last-touch',
})

function syncFromQuery() {
  const q = route.query
  filters.from = typeof q.from === 'string' ? q.from : daysAgoUtc(29)
  filters.to = typeof q.to === 'string' ? q.to : todayUtc()
  filters.advertiserId = typeof q.advertiserId === 'string' ? q.advertiserId : ''
  filters.channel = typeof q.channel === 'string' ? q.channel : ''
  filters.model = typeof q.model === 'string' ? q.model : 'last-touch'
}

async function load() {
  const id = ++requestId
  loading.value = true
  error.value = ''
  try {
    const dashboard = await api.get<Dashboard>(
      `/dashboard${query({
        from: filters.from,
        to: filters.to,
        advertiserId: filters.advertiserId || undefined,
        channel: filters.channel || undefined,
        model: filters.model,
      })}`,
    )
    if (id !== requestId) return
    data.value = dashboard

    const suggestionsFor = filters.advertiserId || (auth.isViewer ? auth.user?.advertiserId ?? '' : '')
    suggestion.value = null
    if (suggestionsFor) {
      suggestion.value = await api.get<BudgetSuggestion>(
        `/budget-suggestions${query({ advertiserId: suggestionsFor, model: filters.model })}`,
      )
    }
  } catch (caught) {
    if (id === requestId) {
      error.value = caught instanceof Error ? caught.message : 'Could not load the dashboard.'
    }
  } finally {
    if (id === requestId) loading.value = false
  }
}

function applyFilters() {
  void router.replace({
    query: {
      from: filters.from,
      to: filters.to,
      ...(filters.advertiserId ? { advertiserId: filters.advertiserId } : {}),
      ...(filters.channel ? { channel: filters.channel } : {}),
      model: filters.model,
    },
  })
}

const totals = computed(() => data.value?.totals.current)
const changes = computed(() => data.value?.totals.change ?? {})
const hasData = computed(
  () => (totals.value?.impressions ?? 0) > 0 || (totals.value?.spend ?? 0) > 0,
)

const trendOption = computed(() => ({
  grid: { left: 8, right: 8, top: 32, bottom: 8, containLabel: true },
  tooltip: {
    trigger: 'axis',
    valueFormatter: (value: number) => money(Number(value)),
  },
  legend: { top: 0, textStyle: { color: '#475569', fontSize: 12 } },
  xAxis: {
    type: 'category',
    data: (data.value?.trend ?? []).map((point) => date(point.date)),
    axisLabel: { color: '#475569', fontSize: 11 },
    axisLine: { lineStyle: { color: '#e2e8f0' } },
  },
  yAxis: {
    type: 'value',
    axisLabel: { color: '#475569', fontSize: 11, formatter: (value: number) => `₹${value / 1000}k` },
    splitLine: { lineStyle: { color: '#e2e8f0' } },
  },
  series: [
    {
      name: 'Spend',
      type: 'line',
      smooth: false,
      showSymbol: false,
      data: (data.value?.trend ?? []).map((point) => point.spend),
      lineStyle: { color: '#4f46e5', width: 2 },
      itemStyle: { color: '#4f46e5' },
    },
    {
      name: 'Revenue',
      type: 'line',
      smooth: false,
      showSymbol: false,
      data: (data.value?.trend ?? []).map((point) => point.revenue),
      lineStyle: { color: '#15803d', width: 2 },
      itemStyle: { color: '#15803d' },
    },
  ],
}))

const channelOption = computed(() => ({
  grid: { left: 8, right: 8, top: 24, bottom: 8, containLabel: true },
  tooltip: { trigger: 'axis', valueFormatter: (value: number) => ratio(Number(value)) },
  xAxis: {
    type: 'category',
    data: (data.value?.channels ?? []).map((row) => row.channel),
    axisLabel: { color: '#475569', fontSize: 11 },
    axisLine: { lineStyle: { color: '#e2e8f0' } },
  },
  yAxis: {
    type: 'value',
    axisLabel: { color: '#475569', fontSize: 11 },
    splitLine: { lineStyle: { color: '#e2e8f0' } },
  },
  series: [
    {
      name: 'ROAS',
      type: 'bar',
      data: (data.value?.channels ?? []).map((row) => row.roas ?? 0),
      itemStyle: { color: '#4f46e5', borderRadius: [4, 4, 0, 0] },
      barMaxWidth: 42,
    },
  ],
}))

const summary = computed(() => {
  const value = totals.value
  if (!value) return 'No data yet.'
  return `Spend ${money(value.spend)}, attributed revenue ${money(value.revenue)}, ROAS ${ratio(value.roas)}, `
    + `${count(value.conversions)} attributed conversions, ${count(value.impressions)} impressions and ${count(value.clicks)} clicks.`
})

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
    const before = `${filters.from}|${filters.to}|${filters.advertiserId}|${filters.channel}|${filters.model}`
    syncFromQuery()
    const after = `${filters.from}|${filters.to}|${filters.advertiserId}|${filters.channel}|${filters.model}`
    if (before !== after || !data.value) {
      void load()
    }
  },
)
</script>

<template>
  <section class="space-y-5">
    <div class="rounded-card border border-line bg-surface p-3">
      <form
        class="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:flex lg:flex-wrap lg:items-end"
        @submit.prevent="applyFilters"
      >
        <div v-if="!auth.isViewer" class="min-w-[10rem]">
          <label for="advertiser" class="block text-[11px] font-medium text-ink-secondary">Advertiser</label>
          <select
            id="advertiser"
            v-model="filters.advertiserId"
            class="mt-1 w-full rounded border border-line bg-surface px-2 py-1.5 text-sm"
            @change="applyFilters"
          >
            <option value="">All advertisers</option>
            <option v-for="advertiser in advertisers" :key="advertiser.id" :value="advertiser.id">
              {{ advertiser.name }}
            </option>
          </select>
        </div>

        <div>
          <label for="from" class="block text-[11px] font-medium text-ink-secondary">From (UTC)</label>
          <input
            id="from"
            v-model="filters.from"
            type="date"
            class="mt-1 rounded border border-line px-2 py-1.5 text-sm"
            @change="applyFilters"
          />
        </div>
        <div>
          <label for="to" class="block text-[11px] font-medium text-ink-secondary">To (UTC)</label>
          <input
            id="to"
            v-model="filters.to"
            type="date"
            class="mt-1 rounded border border-line px-2 py-1.5 text-sm"
            @change="applyFilters"
          />
        </div>

        <div>
          <label for="channel" class="block text-[11px] font-medium text-ink-secondary">Channel</label>
          <select
            id="channel"
            v-model="filters.channel"
            class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
            @change="applyFilters"
          >
            <option value="">All channels</option>
            <option v-for="channel in ['Search', 'Social', 'Display', 'Video']" :key="channel" :value="channel">
              {{ channel }}
            </option>
          </select>
        </div>

        <div>
          <label for="model" class="block text-[11px] font-medium text-ink-secondary">Attribution</label>
          <select
            id="model"
            v-model="filters.model"
            class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
            @change="applyFilters"
          >
            <option value="last-touch">Last-touch</option>
            <option value="first-touch">First-touch</option>
            <option value="linear">Linear</option>
          </select>
        </div>

        <p class="text-[11px] text-ink-secondary lg:ml-auto">
          Daily totals use UTC dates. ROAS compares revenue by conversion date with spend by spend date.
        </p>
      </form>
    </div>

    <InlineError v-if="error" :message="error" @retry="load" />

    <div v-if="loading && !data" class="grid grid-cols-2 gap-3 lg:grid-cols-4">
      <div v-for="index in 4" :key="index" class="h-28 animate-pulse rounded-card border border-line bg-surface" />
    </div>

    <template v-if="data">
      <div
        v-if="data.attribution.stale"
        class="rounded-card border border-amber-200 bg-amber-50 px-4 py-2 text-xs text-warn"
      >
        Attribution is stale: newer events arrived after the last calculation. Recalculate on the
        Attribution screen for up-to-date revenue.
      </div>

      <div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <MetricCard label="Spend" :value="money(totals?.spend)" :change="changes.spend" :icon="Coins" />
        <MetricCard
          label="Revenue"
          :value="money(totals?.revenue)"
          :change="changes.revenue"
          :icon="BadgeIndianRupee"
          :detail="`Attributed, ${data.model}`"
        />
        <MetricCard label="ROAS" :value="ratio(totals?.roas)" :change="changes.roas" :icon="TrendingUp" />
        <MetricCard
          label="Conversions"
          :value="count(totals?.conversions)"
          :change="changes.conversions"
          :icon="Target"
        />
      </div>

      <div class="grid grid-cols-2 gap-3 rounded-card border border-line bg-surface p-4 sm:grid-cols-3 lg:grid-cols-6">
        <div>
          <p class="text-[11px] uppercase tracking-wide text-ink-secondary">Impressions</p>
          <p class="mt-1 text-section font-semibold tabular">{{ count(totals?.impressions) }}</p>
        </div>
        <div>
          <p class="text-[11px] uppercase tracking-wide text-ink-secondary">Clicks</p>
          <p class="mt-1 text-section font-semibold tabular">{{ count(totals?.clicks) }}</p>
        </div>
        <div>
          <p class="text-[11px] uppercase tracking-wide text-ink-secondary" title="CTR = clicks ÷ impressions">
            CTR
          </p>
          <p class="mt-1 text-section font-semibold tabular">{{ percent(totals?.ctr) }}</p>
        </div>
        <div>
          <p class="text-[11px] uppercase tracking-wide text-ink-secondary" title="CPC = spend ÷ clicks">CPC</p>
          <p class="mt-1 text-section font-semibold tabular">{{ money(totals?.cpc, true) }}</p>
        </div>
        <div>
          <p
            class="text-[11px] uppercase tracking-wide text-ink-secondary"
            title="CPA = spend ÷ attributed conversions"
          >
            CPA
          </p>
          <p class="mt-1 text-section font-semibold tabular">{{ money(totals?.cpa, true) }}</p>
        </div>
        <div>
          <p
            class="text-[11px] uppercase tracking-wide text-ink-secondary"
            title="ROI = (revenue − spend) ÷ spend"
          >
            ROI
          </p>
          <p class="mt-1 text-section font-semibold tabular">{{ percent(totals?.roi) }}</p>
        </div>
      </div>

      <EmptyState
        v-if="!hasData && !loading"
        title="No data in this range"
        description="No spend or delivery was recorded for these filters. Try a wider date range or a different advertiser."
      />

      <div v-else class="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <div class="rounded-card border border-line bg-surface p-4 xl:col-span-2">
          <div class="flex items-center justify-between">
            <h2 class="text-section font-semibold">Spend and revenue trend</h2>
            <span class="text-[11px] text-ink-secondary">UTC days</span>
          </div>
          <EChart :option="trendOption" :height="260" :summary="summary" />
        </div>
        <div class="rounded-card border border-line bg-surface p-4">
          <div class="flex items-center justify-between">
            <h2 class="text-section font-semibold">ROAS by channel</h2>
            <span class="text-[11px] text-ink-secondary">{{ data.model }}</span>
          </div>
          <EChart
            :option="channelOption"
            :height="260"
            :summary="`ROAS by channel: ${data.channels.map((row) => `${row.channel} ${ratio(row.roas)}`).join(', ')}`"
          />
        </div>
      </div>

      <div class="rounded-card border border-line bg-surface">
        <div class="flex items-center justify-between border-b border-line px-4 py-3">
          <h2 class="text-section font-semibold">Top campaigns</h2>
          <RouterLink to="/campaigns" class="text-xs font-medium text-brand hover:underline">
            All campaigns
          </RouterLink>
        </div>
        <div class="overflow-x-auto">
          <table class="w-full min-w-[720px] text-left text-sm">
            <thead class="bg-page text-[11px] uppercase tracking-wide text-ink-secondary">
              <tr>
                <th class="px-4 py-2 font-medium">Campaign</th>
                <th class="px-4 py-2 font-medium">Channel</th>
                <th class="px-4 py-2 font-medium">Status</th>
                <th class="px-4 py-2 font-medium">Budget used</th>
                <th class="px-4 py-2 text-right font-medium">Spend</th>
                <th class="px-4 py-2 text-right font-medium">Revenue</th>
                <th class="px-4 py-2 text-right font-medium" title="ROAS = revenue ÷ spend">ROAS</th>
              </tr>
            </thead>
            <tbody class="divide-y divide-line">
              <tr v-for="campaign in data.topCampaigns" :key="campaign.id" class="hover:bg-page">
                <td class="px-4 py-2">
                  <RouterLink :to="`/campaigns/${campaign.id}`" class="font-medium text-brand hover:underline">
                    {{ campaign.name }}
                  </RouterLink>
                </td>
                <td class="px-4 py-2 text-ink-secondary">{{ campaign.channel }}</td>
                <td class="px-4 py-2"><StatusBadge :status="campaign.status" /></td>
                <td class="px-4 py-2">
                  <div class="flex items-center gap-2">
                    <div class="h-1.5 w-20 overflow-hidden rounded-full bg-page">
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
                <td class="px-4 py-2 text-right tabular">{{ money(campaign.revenue) }}</td>
                <td class="px-4 py-2 text-right tabular">{{ ratio(campaign.roas) }}</td>
              </tr>
              <tr v-if="data.topCampaigns.length === 0">
                <td colspan="7" class="px-4 py-6 text-center text-ink-secondary">
                  No campaigns match these filters.
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div v-if="suggestion" class="rounded-card border border-line bg-surface p-4">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <h2 class="text-section font-semibold">Budget suggestion</h2>
          <span class="rounded-full border border-line px-2 py-0.5 text-[11px] text-ink-secondary">
            Rule-based · last 30 days · never applied automatically
          </span>
        </div>
        <p class="mt-2 text-sm text-ink-secondary">
          {{ suggestion.reason ?? 'No suggestion available.' }}
        </p>
        <div v-if="suggestion.hasSuggestion" class="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
          <div class="rounded border border-line p-3">
            <p class="text-[11px] uppercase tracking-wide text-ink-secondary">From</p>
            <p class="mt-1 font-medium">{{ suggestion.fromCampaignName }}</p>
            <p class="text-xs text-ink-secondary">ROAS {{ ratio(suggestion.lowestRoas) }}</p>
          </div>
          <div class="rounded border border-line p-3">
            <p class="text-[11px] uppercase tracking-wide text-ink-secondary">To</p>
            <p class="mt-1 font-medium">{{ suggestion.toCampaignName }}</p>
            <p class="text-xs text-ink-secondary">ROAS {{ ratio(suggestion.highestRoas) }}</p>
          </div>
          <div class="rounded border border-line p-3">
            <p class="text-[11px] uppercase tracking-wide text-ink-secondary">Move</p>
            <p class="mt-1 font-medium tabular">{{ money(suggestion.moveAmount, true) }}</p>
            <p class="text-xs text-ink-secondary">10% of unused budget</p>
          </div>
        </div>
        <p class="mt-3 text-[11px] text-ink-secondary">
          Past results do not predict future returns. Change budgets yourself on the campaign screen.
        </p>
      </div>
    </template>

    <p v-if="data" class="text-[11px] text-ink-secondary">
      Showing {{ date(data.from) }} – {{ date(data.to) }} · {{ data.timeZone }}
      <span v-if="data.advertiserName">· {{ data.advertiserName }}</span>
      <span v-if="data.attribution.calculatedAt">
        · attribution calculated {{ data.attribution.calculatedAt ? date(data.attribution.calculatedAt.slice(0, 10)) : DASH }}
      </span>
    </p>
  </section>
</template>
