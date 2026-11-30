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
import { count, date, daysAgoUtc, money, percent, ratio, todayUtc } from '@/lib/format'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import type { Advertiser, BudgetSuggestion, Dashboard } from '@/types'

const SERIES = ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#6a4ce2']
const INK_SECONDARY = '#6b7280'
const INK_TERTIARY = '#9ca3af'
const LINE_COLOR = '#e5e7eb'

const auth = useAuthStore()
const ui = useUiStore()
const route = useRoute()
const router = useRouter()

const advertisers = ref<Advertiser[]>([])
const data = ref<Dashboard | null>(null)
const suggestion = ref<BudgetSuggestion | null>(null)
const loading = ref(true)
const error = ref('')
let requestId = 0

type Granularity = 'daily' | 'weekly' | 'monthly' | 'quarterly' | 'yearly'
const trendGranularity = ref<Granularity>('daily')

function bucketKey(dateStr: string, granularity: Granularity): string {
  const d = new Date(`${dateStr}T00:00:00Z`)
  const y = d.getUTCFullYear()
  const m = d.getUTCMonth()
  switch (granularity) {
    case 'daily':
      return dateStr
    case 'weekly': {
      const day = d.getUTCDay()
      const monday = new Date(d)
      monday.setUTCDate(d.getUTCDate() - ((day + 6) % 7))
      return monday.toISOString().slice(0, 10)
    }
    case 'monthly':
      return `${y}-${String(m + 1).padStart(2, '0')}`
    case 'quarterly':
      return `${y} Q${Math.floor(m / 3) + 1}`
    case 'yearly':
      return `${y}`
  }
}

function bucketLabel(key: string, granularity: Granularity): string {
  switch (granularity) {
    case 'daily':
      return date(key)
    case 'weekly':
      return `W ${date(key)}`
    case 'monthly': {
      const [y, mo] = key.split('-')
      const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
      return `${months[Number(mo) - 1]} ${y}`
    }
    case 'quarterly':
    case 'yearly':
      return key
  }
}

interface AggregatedPoint { label: string; spend: number; revenue: number }

const aggregatedTrend = computed<AggregatedPoint[]>(() => {
  const points = data.value?.trend ?? []
  if (trendGranularity.value === 'daily') {
    return points.map((p) => ({ label: date(p.date), spend: p.spend, revenue: p.revenue }))
  }
  const map = new Map<string, { spend: number; revenue: number }>()
  const order: string[] = []
  for (const p of points) {
    const key = bucketKey(p.date, trendGranularity.value)
    const existing = map.get(key)
    if (existing) {
      existing.spend += p.spend
      existing.revenue += p.revenue
    } else {
      map.set(key, { spend: p.spend, revenue: p.revenue })
      order.push(key)
    }
  }
  return order.map((key) => {
    const v = map.get(key)!
    return { label: bucketLabel(key, trendGranularity.value), spend: v.spend, revenue: v.revenue }
  })
})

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

    if (dashboard.attribution.stale) {
      ui.setNotification('attribution-stale', 'Attribution is stale — newer events arrived since the last calculation.', 'warn')
    } else {
      ui.clearNotification('attribution-stale')
    }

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
  grid: { left: 8, right: 8, top: 36, bottom: 8, containLabel: true },
  tooltip: {
    trigger: 'axis',
    backgroundColor: '#fff',
    borderColor: LINE_COLOR,
    textStyle: { color: '#111', fontSize: 12 },
    valueFormatter: (value: number) => money(Number(value)),
  },
  legend: { top: 0, textStyle: { color: INK_SECONDARY, fontSize: 11 }, itemWidth: 12, itemHeight: 2 },
  xAxis: {
    type: 'category',
    data: aggregatedTrend.value.map((p) => p.label),
    axisLabel: { color: INK_TERTIARY, fontSize: 10 },
    axisLine: { lineStyle: { color: LINE_COLOR } },
    axisTick: { show: false },
  },
  yAxis: {
    type: 'value',
    axisLabel: { color: INK_TERTIARY, fontSize: 10, formatter: (value: number) => `₹${value / 1000}k` },
    splitLine: { lineStyle: { color: LINE_COLOR, type: 'dashed' } },
    axisLine: { show: false },
    axisTick: { show: false },
  },
  series: [
    {
      name: 'Spend',
      type: 'line',
      smooth: true,
      showSymbol: false,
      data: aggregatedTrend.value.map((p) => p.spend),
      lineStyle: { color: SERIES[0], width: 2 },
      itemStyle: { color: SERIES[0] },
      areaStyle: { color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: 'rgba(37,125,224,0.12)' }, { offset: 1, color: 'rgba(37,125,224,0)' }] } },
    },
    {
      name: 'Revenue',
      type: 'line',
      smooth: true,
      showSymbol: false,
      data: aggregatedTrend.value.map((p) => p.revenue),
      lineStyle: { color: SERIES[2], width: 2 },
      itemStyle: { color: SERIES[2] },
      areaStyle: { color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: 'rgba(0,184,148,0.12)' }, { offset: 1, color: 'rgba(0,184,148,0)' }] } },
    },
  ],
}))

const channelSpendPieOption = computed(() => {
  const channels = data.value?.channels ?? []
  return {
    tooltip: {
      trigger: 'item',
      backgroundColor: '#fff',
      borderColor: LINE_COLOR,
      textStyle: { color: '#111', fontSize: 12 },
      formatter: (params: { name: string; value: number; percent: number }) =>
        `${params.name}<br/>Spend: ${money(params.value)}<br/>Share: ${params.percent.toFixed(1)}%`,
    },
    legend: { show: false },
    series: [{
      type: 'pie',
      radius: ['48%', '72%'],
      center: ['50%', '50%'],
      avoidLabelOverlap: true,
      itemStyle: { borderColor: '#fff', borderWidth: 2, borderRadius: 4 },
      label: { show: true, fontSize: 10, color: INK_SECONDARY, formatter: '{b}\n{d}%' },
      labelLine: { length: 10, length2: 8 },
      data: channels.map((row, i) => ({
        name: row.channel,
        value: row.spend ?? 0,
        itemStyle: { color: SERIES[i % SERIES.length] },
      })),
    }],
  }
})

const channelRoasOption = computed(() => ({
  grid: { left: 8, right: 8, top: 8, bottom: 8, containLabel: true },
  tooltip: {
    trigger: 'axis',
    backgroundColor: '#fff',
    borderColor: LINE_COLOR,
    textStyle: { color: '#111', fontSize: 12 },
    valueFormatter: (value: number) => ratio(Number(value)),
  },
  xAxis: {
    type: 'category',
    data: (data.value?.channels ?? []).map((row) => row.channel),
    axisLabel: { color: INK_SECONDARY, fontSize: 10 },
    axisLine: { lineStyle: { color: LINE_COLOR } },
    axisTick: { show: false },
  },
  yAxis: {
    type: 'value',
    axisLabel: { color: INK_TERTIARY, fontSize: 10 },
    splitLine: { lineStyle: { color: LINE_COLOR, type: 'dashed' } },
    axisLine: { show: false },
    axisTick: { show: false },
  },
  series: [{
    name: 'ROAS',
    type: 'bar',
    data: (data.value?.channels ?? []).map((row, i) => ({
      value: row.roas ?? 0,
      itemStyle: { color: SERIES[i % SERIES.length], borderRadius: [4, 4, 0, 0] },
    })),
    barMaxWidth: 36,
  }],
}))

const channelConversionsPieOption = computed(() => {
  const channels = data.value?.channels ?? []
  return {
    tooltip: {
      trigger: 'item',
      backgroundColor: '#fff',
      borderColor: LINE_COLOR,
      textStyle: { color: '#111', fontSize: 12 },
      formatter: (params: { name: string; value: number; percent: number }) =>
        `${params.name}<br/>Conversions: ${count(params.value)}<br/>Share: ${params.percent.toFixed(1)}%`,
    },
    legend: { show: false },
    series: [{
      type: 'pie',
      radius: ['48%', '72%'],
      center: ['50%', '50%'],
      avoidLabelOverlap: true,
      itemStyle: { borderColor: '#fff', borderWidth: 2, borderRadius: 4 },
      label: { show: true, fontSize: 10, color: INK_SECONDARY, formatter: '{b}\n{d}%' },
      labelLine: { length: 10, length2: 8 },
      data: channels.map((row, i) => ({
        name: row.channel,
        value: row.conversions ?? 0,
        itemStyle: { color: SERIES[i % SERIES.length] },
      })),
    }],
  }
})

const summary = computed(() => {
  const value = totals.value
  if (!value) return 'No data yet.'
  return `Spend ${money(value.spend)}, attributed revenue ${money(value.revenue)}, ROAS ${ratio(value.roas)}, `
    + `${count(value.conversions)} attributed conversions, ${count(value.impressions)} impressions and ${count(value.clicks)} clicks.`
})

onMounted(async () => {
  syncFromQuery()

  const cachedAds = api.getCached<Advertiser[]>('/advertisers')
  if (cachedAds) advertisers.value = cachedAds

  const dashPath = `/dashboard${query({
    from: filters.from,
    to: filters.to,
    advertiserId: filters.advertiserId || undefined,
    channel: filters.channel || undefined,
    model: filters.model,
  })}`
  const cachedDash = api.getCached<Dashboard>(dashPath)
  if (cachedDash) {
    data.value = cachedDash
    loading.value = false
  }

  api.get<Advertiser[]>('/advertisers').then(a => advertisers.value = a).catch(() => {})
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
    <!-- Filter bar -->
    <div class="rounded-card border border-line bg-surface p-3">
      <form
        class="flex flex-wrap items-end gap-3"
        @submit.prevent="applyFilters"
      >
        <div v-if="!auth.isViewer" class="min-w-[10rem]">
          <label for="advertiser" class="block text-micro font-medium text-ink-tertiary">Advertiser</label>
          <select
            id="advertiser"
            v-model="filters.advertiserId"
            class="mt-1 w-full rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
            @change="applyFilters"
          >
            <option value="">All advertisers</option>
            <option v-for="advertiser in advertisers" :key="advertiser.id" :value="advertiser.id">
              {{ advertiser.name }}
            </option>
          </select>
        </div>

        <div>
          <label for="from" class="block text-micro font-medium text-ink-tertiary">From</label>
          <input
            id="from"
            v-model="filters.from"
            type="date"
            class="mt-1 rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
            @change="applyFilters"
          />
        </div>
        <div>
          <label for="to" class="block text-micro font-medium text-ink-tertiary">To</label>
          <input
            id="to"
            v-model="filters.to"
            type="date"
            class="mt-1 rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
            @change="applyFilters"
          />
        </div>

        <div>
          <label for="channel" class="block text-micro font-medium text-ink-tertiary">Channel</label>
          <select
            id="channel"
            v-model="filters.channel"
            class="mt-1 rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
            @change="applyFilters"
          >
            <option value="">All channels</option>
            <option v-for="channel in ['Search', 'Social', 'Display', 'Video']" :key="channel" :value="channel">
              {{ channel }}
            </option>
          </select>
        </div>

        <div>
          <label for="model" class="block text-micro font-medium text-ink-tertiary">Attribution</label>
          <select
            id="model"
            v-model="filters.model"
            class="mt-1 rounded-[6px] border border-line bg-page px-2.5 py-1.5 text-body"
            @change="applyFilters"
          >
            <option value="last-touch">Last-touch</option>
            <option value="first-touch">First-touch</option>
            <option value="linear">Linear</option>
          </select>
        </div>

        <p class="text-micro text-ink-tertiary lg:ml-auto">
          UTC dates · ROAS = revenue ÷ spend
        </p>
      </form>
    </div>

    <InlineError v-if="error" :message="error" @retry="load" />

    <!-- Loading skeleton -->
    <div v-if="loading && !data" class="grid grid-cols-2 gap-3 lg:grid-cols-4">
      <div v-for="index in 4" :key="index" class="h-[108px] animate-pulse rounded-card border border-line bg-surface" />
    </div>

    <template v-if="data">
      <!-- KPI Cards -->
      <div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <MetricCard label="Spend" :value="money(totals?.spend)" :change="changes.spend" :icon="Coins" />
        <MetricCard
          label="Revenue"
          :value="money(totals?.revenue)"
          :change="changes.revenue"
          :icon="BadgeIndianRupee"
          :detail="`Attributed · ${data.model}`"
        />
        <MetricCard label="ROAS" :value="ratio(totals?.roas)" :change="changes.roas" :icon="TrendingUp" />
        <MetricCard
          label="Conversions"
          :value="count(totals?.conversions)"
          :change="changes.conversions"
          :icon="Target"
        />
      </div>

      <!-- Secondary metrics strip -->
      <div class="grid grid-cols-3 gap-3 lg:grid-cols-6">
        <div class="rounded-card border border-line bg-surface px-3 py-3">
          <p class="text-micro text-ink-tertiary">Impressions</p>
          <p class="mt-1 text-section font-semibold tabular">{{ count(totals?.impressions) }}</p>
        </div>
        <div class="rounded-card border border-line bg-surface px-3 py-3">
          <p class="text-micro text-ink-tertiary">Clicks</p>
          <p class="mt-1 text-section font-semibold tabular">{{ count(totals?.clicks) }}</p>
        </div>
        <div class="rounded-card border border-line bg-surface px-3 py-3">
          <p class="text-micro text-ink-tertiary" title="CTR = clicks ÷ impressions">CTR</p>
          <p class="mt-1 text-section font-semibold tabular">{{ percent(totals?.ctr) }}</p>
        </div>
        <div class="rounded-card border border-line bg-surface px-3 py-3">
          <p class="text-micro text-ink-tertiary" title="CPC = spend ÷ clicks">CPC</p>
          <p class="mt-1 text-section font-semibold tabular">{{ money(totals?.cpc, true) }}</p>
        </div>
        <div class="rounded-card border border-line bg-surface px-3 py-3">
          <p class="text-micro text-ink-tertiary" title="CPA = spend ÷ attributed conversions">CPA</p>
          <p class="mt-1 text-section font-semibold tabular">{{ money(totals?.cpa, true) }}</p>
        </div>
        <div class="rounded-card border border-line bg-surface px-3 py-3">
          <p class="text-micro text-ink-tertiary" title="ROI = (revenue − spend) ÷ spend">ROI</p>
          <p class="mt-1 text-section font-semibold tabular">{{ percent(totals?.roi) }}</p>
        </div>
      </div>

      <EmptyState
        v-if="!hasData && !loading"
        title="No data in this range"
        description="No spend or delivery was recorded for these filters. Try a wider date range or a different advertiser."
      />

      <template v-if="hasData">
        <!-- Spend & Revenue Trend (full width) -->
        <div class="rounded-card border border-line bg-surface p-4">
          <div class="flex items-center justify-between">
            <h2 class="text-sm font-semibold">Spend & Revenue Trend</h2>
            <div class="flex gap-1 rounded-full border border-line bg-ground p-0.5">
              <button
                v-for="g in (['daily', 'weekly', 'monthly', 'quarterly', 'yearly'] as const)"
                :key="g"
                class="rounded-full px-2.5 py-0.5 text-micro font-medium capitalize transition-colors"
                :class="trendGranularity === g ? 'bg-brand text-white shadow-sm' : 'text-ink-secondary hover:text-ink'"
                @click="trendGranularity = g"
              >{{ g }}</button>
            </div>
          </div>
          <EChart :option="trendOption" :height="280" :summary="summary" />
        </div>

        <!-- Channel breakdown: 3-column grid -->
        <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
          <div class="rounded-card border border-line bg-surface p-4">
            <h2 class="text-sm font-semibold">Spend by Channel</h2>
            <p class="text-micro text-ink-tertiary">Share of total spend</p>
            <EChart
              :option="channelSpendPieOption"
              :height="220"
              :summary="`Spend distribution: ${data.channels.map((r) => `${r.channel} ${money(r.spend)}`).join(', ')}`"
            />
          </div>
          <div class="rounded-card border border-line bg-surface p-4">
            <h2 class="text-sm font-semibold">ROAS by Channel</h2>
            <p class="text-micro text-ink-tertiary">{{ data.model }}</p>
            <EChart
              :option="channelRoasOption"
              :height="220"
              :summary="`ROAS by channel: ${data.channels.map((r) => `${r.channel} ${ratio(r.roas)}`).join(', ')}`"
            />
          </div>
          <div class="rounded-card border border-line bg-surface p-4">
            <h2 class="text-sm font-semibold">Conversions by Channel</h2>
            <p class="text-micro text-ink-tertiary">Attributed conversions</p>
            <EChart
              :option="channelConversionsPieOption"
              :height="220"
              :summary="`Conversions: ${data.channels.map((r) => `${r.channel} ${count(r.conversions)}`).join(', ')}`"
            />
          </div>
        </div>

        <!-- Channel performance table -->
        <div class="rounded-card border border-line bg-surface">
          <div class="flex items-center justify-between px-4 py-3">
            <h2 class="text-sm font-semibold">Channel Performance</h2>
          </div>
          <div class="overflow-x-auto">
            <table class="w-full min-w-[640px] text-left text-body">
              <thead class="border-y border-line bg-page text-micro uppercase tracking-wide text-ink-tertiary">
                <tr>
                  <th class="px-4 py-2 font-medium">Channel</th>
                  <th class="px-4 py-2 text-right font-medium">Spend</th>
                  <th class="px-4 py-2 text-right font-medium">Revenue</th>
                  <th class="px-4 py-2 text-right font-medium">ROAS</th>
                  <th class="px-4 py-2 text-right font-medium">Impressions</th>
                  <th class="px-4 py-2 text-right font-medium">Clicks</th>
                  <th class="px-4 py-2 text-right font-medium">CTR</th>
                  <th class="px-4 py-2 text-right font-medium">Conv.</th>
                </tr>
              </thead>
              <tbody class="divide-y divide-line">
                <tr v-for="(ch, i) in data.channels" :key="ch.channel" class="hover:bg-page/50">
                  <td class="px-4 py-2">
                    <div class="flex items-center gap-2">
                      <span class="inline-block size-2 rounded-full" :style="{ backgroundColor: SERIES[i % SERIES.length] }" />
                      <span class="font-medium">{{ ch.channel }}</span>
                    </div>
                  </td>
                  <td class="px-4 py-2 text-right tabular">{{ money(ch.spend) }}</td>
                  <td class="px-4 py-2 text-right tabular">{{ money(ch.revenue) }}</td>
                  <td class="px-4 py-2 text-right tabular font-medium">{{ ratio(ch.roas) }}</td>
                  <td class="px-4 py-2 text-right tabular">{{ count(ch.impressions) }}</td>
                  <td class="px-4 py-2 text-right tabular">{{ count(ch.clicks) }}</td>
                  <td class="px-4 py-2 text-right tabular">{{ percent(ch.ctr) }}</td>
                  <td class="px-4 py-2 text-right tabular">{{ count(ch.conversions) }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- Top campaigns -->
        <div class="rounded-card border border-line bg-surface">
          <div class="flex items-center justify-between border-b border-line px-4 py-3">
            <h2 class="text-sm font-semibold">Top Campaigns</h2>
            <RouterLink to="/campaigns" class="text-micro font-medium text-brand hover:underline">
              View all
            </RouterLink>
          </div>
          <div class="overflow-x-auto">
            <table class="w-full min-w-[720px] text-left text-body">
              <thead class="border-b border-line bg-page text-micro uppercase tracking-wide text-ink-tertiary">
                <tr>
                  <th class="px-4 py-2 font-medium">Campaign</th>
                  <th class="px-4 py-2 font-medium">Channel</th>
                  <th class="px-4 py-2 font-medium">Status</th>
                  <th class="px-4 py-2 font-medium">Budget used</th>
                  <th class="px-4 py-2 text-right font-medium">Spend</th>
                  <th class="px-4 py-2 text-right font-medium">Revenue</th>
                  <th class="px-4 py-2 text-right font-medium">ROAS</th>
                </tr>
              </thead>
              <tbody class="divide-y divide-line">
                <tr v-for="campaign in data.topCampaigns" :key="campaign.id" class="hover:bg-page/50">
                  <td class="px-4 py-2.5">
                    <RouterLink :to="`/campaigns/${campaign.id}`" class="font-medium text-brand hover:underline">
                      {{ campaign.name }}
                    </RouterLink>
                  </td>
                  <td class="px-4 py-2.5 text-ink-secondary">{{ campaign.channel }}</td>
                  <td class="px-4 py-2.5"><StatusBadge :status="campaign.status" /></td>
                  <td class="px-4 py-2.5">
                    <div class="flex items-center gap-2">
                      <div class="h-1.5 w-16 overflow-hidden rounded-pill bg-page">
                        <div
                          class="h-full rounded-pill"
                          :class="campaign.budgetUsedPercent >= 90 ? 'bg-danger' : 'bg-brand'"
                          :style="{ width: `${Math.min(100, campaign.budgetUsedPercent)}%` }"
                        />
                      </div>
                      <span class="text-micro tabular text-ink-tertiary">
                        {{ campaign.budgetUsedPercent.toFixed(1) }}%
                      </span>
                    </div>
                  </td>
                  <td class="px-4 py-2.5 text-right tabular">{{ money(campaign.spent) }}</td>
                  <td class="px-4 py-2.5 text-right tabular">{{ money(campaign.revenue) }}</td>
                  <td class="px-4 py-2.5 text-right tabular font-medium">{{ ratio(campaign.roas) }}</td>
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
      </template>

      <!-- Budget suggestion -->
      <div v-if="suggestion" class="rounded-card border border-line bg-surface p-4">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <h2 class="text-sm font-semibold">Budget Suggestion</h2>
          <span class="rounded-pill bg-page px-2.5 py-0.5 text-micro text-ink-tertiary">
            Rule-based · last 30 days
          </span>
        </div>
        <p class="mt-2 text-body text-ink-secondary">
          {{ suggestion.reason ?? 'No suggestion available.' }}
        </p>
        <div v-if="suggestion.hasSuggestion" class="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
          <div class="rounded-[8px] bg-page p-3">
            <p class="text-micro text-ink-tertiary">From</p>
            <p class="mt-1 text-sm font-medium">{{ suggestion.fromCampaignName }}</p>
            <p class="text-micro text-ink-tertiary">ROAS {{ ratio(suggestion.lowestRoas) }}</p>
          </div>
          <div class="rounded-[8px] bg-page p-3">
            <p class="text-micro text-ink-tertiary">To</p>
            <p class="mt-1 text-sm font-medium">{{ suggestion.toCampaignName }}</p>
            <p class="text-micro text-ink-tertiary">ROAS {{ ratio(suggestion.highestRoas) }}</p>
          </div>
          <div class="rounded-[8px] bg-page p-3">
            <p class="text-micro text-ink-tertiary">Move</p>
            <p class="mt-1 text-sm font-medium tabular">{{ money(suggestion.moveAmount, true) }}</p>
            <p class="text-micro text-ink-tertiary">10% of unused budget</p>
          </div>
        </div>
        <p class="mt-3 text-micro text-ink-tertiary">
          Past results do not predict future returns. Change budgets yourself on the campaign screen.
        </p>
      </div>
    </template>

    <p v-if="data" class="text-micro text-ink-tertiary">
      {{ date(data.from) }} – {{ date(data.to) }} · {{ data.timeZone }}
      <span v-if="data.advertiserName">· {{ data.advertiserName }}</span>
    </p>
  </section>
</template>
