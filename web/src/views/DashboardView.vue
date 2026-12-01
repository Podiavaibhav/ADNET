<script setup lang="ts">
import { BadgeIndianRupee, Coins, Eye, Target, TrendingUp } from 'lucide-vue-next'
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
import type { Advertiser, BudgetSuggestion, Dashboard, FailedEvent, Paged } from '@/types'

const SERIES = ['#4F7DF3', '#FBBF24', '#2DD4BF', '#F87171', '#A78BFA', '#FB923C']
const INK_SECONDARY = '#a1a8b4'
const INK_TERTIARY = '#6f7885'
const LINE_COLOR = '#262c36'
const TOOLTIP_BG = '#14171d'
const TOOLTIP_BORDER = '#262c36'
const TOOLTIP_TEXT = '#f3f4f6'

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
  from: daysAgoUtc(89),
  to: todayUtc(),
  advertiserId: '',
  channel: '',
  model: 'last-touch',
})

function syncFromQuery() {
  const q = route.query
  filters.from = typeof q.from === 'string' ? q.from : daysAgoUtc(89)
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

    // Neither request needs the other, so run them concurrently rather than
    // making the slower one wait for the faster one to finish.
    const suggestionsRequest = suggestionsFor
      ? api.get<BudgetSuggestion>(
          `/budget-suggestions${query({ advertiserId: suggestionsFor, model: filters.model })}`,
        )
      : Promise.resolve<BudgetSuggestion | null>(null)
    const failuresRequest = auth.isViewer
      ? Promise.resolve<Paged<FailedEvent> | null>(null)
      : api.get<Paged<FailedEvent>>(`/failed-events${query({ page: 1, pageSize: 1 })}`)
          .catch(() => null)

    const [nextSuggestion, failures] = await Promise.all([suggestionsRequest, failuresRequest])
    if (id !== requestId) return

    suggestion.value = nextSuggestion
    if (failures === null) {
      failedCount.value = null
      failedCountBlocked.value = true
    } else {
      failedCount.value = failures.total
      failedCountBlocked.value = false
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
  ui.filtersOpen = false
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

const seriesVisible = reactive({ spend: true, revenue: true })

const spendSparkData = computed(() => aggregatedTrend.value.map((p) => p.spend))
const revenueSparkData = computed(() => aggregatedTrend.value.map((p) => p.revenue))
const roasSparkData = computed(() => {
  return aggregatedTrend.value.map((p) => (p.spend > 0 ? p.revenue / p.spend : 0))
})
const conversionsSparkData = computed(() => {
  const points = data.value?.trend ?? []
  if (trendGranularity.value === 'daily') return points.map((p) => p.conversions)
  const map = new Map<string, number>()
  const order: string[] = []
  for (const p of points) {
    const key = bucketKey(p.date, trendGranularity.value)
    map.set(key, (map.get(key) ?? 0) + p.conversions)
    if (!order.includes(key)) order.push(key)
  }
  return order.map((k) => map.get(k)!)
})
const clicksSparkData = computed(() => {
  const points = data.value?.trend ?? []
  if (trendGranularity.value === 'daily') return points.map((p) => p.clicks)
  const map = new Map<string, number>()
  const order: string[] = []
  for (const p of points) {
    const key = bucketKey(p.date, trendGranularity.value)
    map.set(key, (map.get(key) ?? 0) + p.clicks)
    if (!order.includes(key)) order.push(key)
  }
  return order.map((k) => map.get(k)!)
})

type SortKey = 'spend' | 'revenue' | 'roas'
const sortKey = ref<SortKey>('spend')
const sortDir = ref<'asc' | 'desc'>('desc')

function setSort(key: SortKey) {
  if (sortKey.value === key) {
    sortDir.value = sortDir.value === 'desc' ? 'asc' : 'desc'
  } else {
    sortKey.value = key
    sortDir.value = 'desc'
  }
}

const sortedCampaigns = computed(() => {
  const rows = [...(data.value?.topCampaigns ?? [])]
  const dir = sortDir.value === 'asc' ? 1 : -1
  const value = (row: (typeof rows)[number]) => {
    if (sortKey.value === 'spend') return row.spent
    if (sortKey.value === 'revenue') return row.revenue
    return row.roas ?? -1
  }
  return rows.sort((a, b) => (value(a) - value(b)) * dir)
})

type RoasTag = 'high' | 'low' | 'normal'
function roasTag(row: { roas: number | null }): RoasTag {
  if (row.roas === null || row.roas === undefined) return 'normal'
  if (row.roas >= 2) return 'high'
  if (row.roas < 1) return 'low'
  return 'normal'
}

const failedCount = ref<number | null>(null)
const failedCountBlocked = ref(false)

const spendTotal = computed(() =>
  (data.value?.channels ?? []).reduce((sum, row) => sum + (row.spend ?? 0), 0),
)

// --- Chart options ---

const trendOption = computed(() => ({
  grid: { left: 8, right: 8, top: 36, bottom: 8, containLabel: true },
  tooltip: {
    trigger: 'axis',
    backgroundColor: TOOLTIP_BG,
    borderColor: TOOLTIP_BORDER,
    textStyle: { color: TOOLTIP_TEXT, fontSize: 12 },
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
  series: (
    [
      seriesVisible.spend
        ? {
            name: 'Spend',
            type: 'line',
            smooth: true,
            showSymbol: false,
            data: aggregatedTrend.value.map((p) => p.spend),
            lineStyle: { color: SERIES[0], width: 2 },
            itemStyle: { color: SERIES[0] },
            areaStyle: { color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: 'rgba(79,125,243,0.15)' }, { offset: 1, color: 'rgba(79,125,243,0)' }] } },
          }
        : null,
      seriesVisible.revenue
        ? {
            name: 'Revenue',
            type: 'line',
            smooth: true,
            showSymbol: false,
            data: aggregatedTrend.value.map((p) => p.revenue),
            lineStyle: { color: SERIES[1], width: 2 },
            itemStyle: { color: SERIES[1] },
            areaStyle: { color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: 'rgba(251,191,36,0.12)' }, { offset: 1, color: 'rgba(251,191,36,0)' }] } },
          }
        : null,
    ].filter((s) => s !== null) as any
  ),
}))

const channelSpendPieOption = computed(() => {
  const channels = data.value?.channels ?? []
  return {
    tooltip: {
      trigger: 'item',
      backgroundColor: TOOLTIP_BG,
      borderColor: TOOLTIP_BORDER,
      textStyle: { color: TOOLTIP_TEXT, fontSize: 12 },
      formatter: (params: { name: string; value: number; percent: number }) =>
        `${params.name}<br/>Spend: ${money(params.value)}<br/>Share: ${params.percent.toFixed(1)}%`,
    },
    legend: {
      bottom: 0,
      textStyle: { color: INK_SECONDARY, fontSize: 11 },
      itemWidth: 10,
      itemHeight: 10,
      icon: 'circle',
    },
    series: [{
      type: 'pie',
      radius: ['52%', '78%'],
      center: ['50%', '45%'],
      avoidLabelOverlap: true,
      itemStyle: { borderColor: TOOLTIP_BG, borderWidth: 2, borderRadius: 4 },
      label: { show: false },
      data: channels.map((row, i) => ({
        name: row.channel,
        value: row.spend ?? 0,
        itemStyle: { color: SERIES[i % SERIES.length] },
      })),
    }],
  }
})

const channelRoasOption = computed(() => {
  const sorted = [...(data.value?.channels ?? [])].sort((a, b) => (b.roas ?? -1) - (a.roas ?? -1))
  return {
    grid: { left: 8, right: 40, top: 8, bottom: 8, containLabel: true },
    tooltip: {
      trigger: 'axis',
      axisPointer: { type: 'shadow' },
      backgroundColor: TOOLTIP_BG,
      borderColor: TOOLTIP_BORDER,
      textStyle: { color: TOOLTIP_TEXT, fontSize: 12 },
      valueFormatter: (value: number) => ratio(Number(value)),
    },
    xAxis: {
      type: 'value',
      axisLabel: { color: INK_TERTIARY, fontSize: 10, formatter: (value: number) => `${value.toFixed(1)}×` },
      splitLine: { lineStyle: { color: LINE_COLOR, type: 'dashed' } },
      axisLine: { show: false },
      axisTick: { show: false },
    },
    yAxis: {
      type: 'category',
      data: sorted.map((row) => row.channel),
      axisLabel: { color: INK_SECONDARY, fontSize: 10 },
      axisLine: { lineStyle: { color: LINE_COLOR } },
      axisTick: { show: false },
    },
    series: [{
      name: 'ROAS',
      type: 'bar',
      data: sorted.map((row) => ({
        value: row.roas ?? 0,
        itemStyle: {
          color: (row.roas ?? 0) >= 1 ? SERIES[2] : SERIES[3],
          borderRadius: [0, 4, 4, 0],
        },
      })),
      barMaxWidth: 22,
      label: { show: true, position: 'right', color: INK_SECONDARY, fontSize: 10, formatter: (p: { value: number }) => ratio(Number(p.value)) },
    }],
  }
})

const channelRadarOption = computed(() => {
  const channels = data.value?.channels ?? []
  const indicators = channels.map((row) => ({
    name: row.channel,
    max: Math.max(...channels.map((c) => Math.max(c.conversions ?? 0, c.clicks ?? 0, 1))) * 1.2,
  }))
  return {
    tooltip: {
      backgroundColor: TOOLTIP_BG,
      borderColor: TOOLTIP_BORDER,
      textStyle: { color: TOOLTIP_TEXT, fontSize: 12 },
    },
    legend: { bottom: 0, textStyle: { color: INK_SECONDARY, fontSize: 10 }, itemWidth: 10, itemHeight: 10, icon: 'circle' },
    radar: {
      indicator: indicators,
      shape: 'polygon',
      splitNumber: 4,
      axisName: { color: INK_SECONDARY, fontSize: 10 },
      splitLine: { lineStyle: { color: LINE_COLOR } },
      splitArea: { show: false },
      axisLine: { lineStyle: { color: LINE_COLOR } },
    },
    series: [{
      type: 'radar',
      data: [
        {
          name: 'Conversions',
          value: channels.map((row) => row.conversions ?? 0),
          lineStyle: { color: SERIES[0], width: 2 },
          itemStyle: { color: SERIES[0] },
          areaStyle: { color: `${SERIES[0]}22` },
        },
        {
          name: 'Clicks',
          value: channels.map((row) => row.clicks ?? 0),
          lineStyle: { color: SERIES[1], width: 2 },
          itemStyle: { color: SERIES[1] },
          areaStyle: { color: `${SERIES[1]}22` },
        },
      ],
    }],
  }
})

const publisherScatterOption = computed(() => {
  const channels = data.value?.channels ?? []
  const maxRoas = Math.max(...channels.map((c) => c.roas ?? 0), 1)
  return {
    grid: { left: 12, right: 12, top: 12, bottom: 8, containLabel: true },
    tooltip: {
      trigger: 'item',
      backgroundColor: TOOLTIP_BG,
      borderColor: TOOLTIP_BORDER,
      textStyle: { color: TOOLTIP_TEXT, fontSize: 12 },
      formatter: (params: any) => {
        const d = params.data?.value ?? params.value ?? params.data
        return `${d[3]}<br/>Spend: ${money(d[0])}<br/>Revenue: ${money(d[1])}<br/>ROAS: ${ratio(d[2])}`
      },
    },
    xAxis: {
      name: 'Spend',
      nameTextStyle: { color: INK_TERTIARY, fontSize: 10 },
      axisLabel: { color: INK_TERTIARY, fontSize: 10, formatter: (v: number) => `₹${(v / 1000).toFixed(0)}k` },
      splitLine: { lineStyle: { color: LINE_COLOR, type: 'dashed' } },
      axisLine: { lineStyle: { color: LINE_COLOR } },
      axisTick: { show: false },
    },
    yAxis: {
      name: 'Revenue',
      nameTextStyle: { color: INK_TERTIARY, fontSize: 10 },
      axisLabel: { color: INK_TERTIARY, fontSize: 10, formatter: (v: number) => `₹${(v / 1000).toFixed(0)}k` },
      splitLine: { lineStyle: { color: LINE_COLOR, type: 'dashed' } },
      axisLine: { show: false },
      axisTick: { show: false },
    },
    series: [{
      type: 'scatter',
      symbolSize: (val: number[]) => Math.max(14, (val[2] / maxRoas) * 40),
      data: channels.map((row, i) => ({
        value: [row.spend ?? 0, row.revenue ?? 0, row.roas ?? 0, row.channel],
        itemStyle: { color: SERIES[i % SERIES.length], shadowBlur: 6, shadowColor: `${SERIES[i % SERIES.length]}44` },
      })),
      label: {
        show: true,
        position: 'right',
        color: INK_SECONDARY,
        fontSize: 10,
        formatter: (p: { data: { value: (string | number)[] } }) => String(p.data.value[3]),
      },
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
    <!-- Collapsible filter bar (toggled by header search button) -->
    <Transition
      enter-active-class="transition-all duration-200 ease-out"
      enter-from-class="opacity-0 -translate-y-2 max-h-0"
      enter-to-class="opacity-100 translate-y-0 max-h-[200px]"
      leave-active-class="transition-all duration-150 ease-in"
      leave-from-class="opacity-100 translate-y-0 max-h-[200px]"
      leave-to-class="opacity-0 -translate-y-2 max-h-0"
    >
      <div v-if="ui.filtersOpen" class="overflow-hidden rounded-card border border-line bg-surface p-3">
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
        </form>
      </div>
    </Transition>

    <InlineError v-if="error" :message="error" @retry="load" />

    <!-- Loading skeleton -->
    <div v-if="loading && !data" class="grid grid-cols-2 gap-3 lg:grid-cols-5">
      <div v-for="index in 5" :key="index" class="h-[120px] animate-pulse rounded-card border border-line bg-surface" />
    </div>

    <template v-if="data">
      <!-- 5 Metric cards with sparklines -->
      <div class="grid grid-cols-2 gap-3 lg:grid-cols-5">
        <div class="rounded-card border border-line bg-surface p-4 shadow-card" v-gsap-hover>
          <MetricCard
            label="Spend"
            :value="money(totals?.spend)"
            :change="changes.spend"
            :icon="Coins"
            detail="Total media cost"
            accent="#4F7DF3"
            :sparkData="spendSparkData"
          />
        </div>
        <div class="rounded-card border border-line bg-surface p-4 shadow-card" v-gsap-hover>
          <MetricCard
            label="ROAS"
            :value="ratio(totals?.roas)"
            :change="changes.roas"
            :icon="TrendingUp"
            detail="Revenue ÷ spend"
            accent="#2DD4BF"
            :sparkData="roasSparkData"
          />
        </div>
        <div class="col-span-2 rounded-card border border-line bg-surface p-4 shadow-card lg:col-span-1" v-gsap-hover>
          <MetricCard
            label="Revenue"
            :value="money(totals?.revenue)"
            :change="changes.revenue"
            :icon="BadgeIndianRupee"
            detail="Attributed publisher revenue"
            accent="#FBBF24"
            :sparkData="revenueSparkData"
          />
        </div>
        <div class="rounded-card border border-line bg-surface p-4 shadow-card" v-gsap-hover>
          <MetricCard
            label="Conversions"
            :value="count(totals?.conversions)"
            :change="changes.conversions"
            :icon="Target"
            detail="Publisher-reported"
            accent="#A78BFA"
            :sparkData="conversionsSparkData"
          />
        </div>
        <div class="rounded-card border border-line bg-surface p-4 shadow-card" v-gsap-hover>
          <MetricCard
            label="Clicks"
            :value="count(totals?.clicks)"
            :change="changes.clicks"
            :icon="Eye"
            detail="Outbound clicks"
            accent="#2DD4BF"
            :sparkData="clicksSparkData"
          />
        </div>
      </div>

      <EmptyState
        v-if="!hasData && !loading"
        title="No data in this range"
        description="No spend or delivery was recorded for these filters. Try a wider date range or a different advertiser."
      />

      <template v-if="hasData">
        <!-- Spend & Revenue Trend (large) + Publisher Share (donut) -->
        <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
          <div class="rounded-card border border-line bg-surface p-4 xl:col-span-2" v-gsap-hover>
            <div class="flex flex-wrap items-center justify-between gap-2">
              <div>
                <h2 class="text-sm font-semibold">Spend and revenue</h2>
                <p class="text-micro text-ink-tertiary">Daily totals across the selected range</p>
              </div>
              <div class="flex items-center gap-2">
                <button
                  type="button"
                  class="rounded-full border px-2.5 py-0.5 text-micro font-medium transition-colors"
                  :class="seriesVisible.spend ? 'border-[#4F7DF3]/50 bg-[#4F7DF3]/15 text-[#4F7DF3]' : 'border-line text-ink-tertiary hover:text-ink'"
                  @click="seriesVisible.spend = !seriesVisible.spend"
                >Spend</button>
                <button
                  type="button"
                  class="rounded-full border px-2.5 py-0.5 text-micro font-medium transition-colors"
                  :class="seriesVisible.revenue ? 'border-[#FBBF24]/50 bg-[#FBBF24]/15 text-[#FBBF24]' : 'border-line text-ink-tertiary hover:text-ink'"
                  @click="seriesVisible.revenue = !seriesVisible.revenue"
                >Revenue</button>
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
            </div>
            <EChart :option="trendOption" :height="280" :summary="summary" />
          </div>

          <!-- Publisher share donut -->
          <div class="rounded-card border border-line bg-surface p-4" v-gsap-hover>
            <h2 class="text-sm font-semibold">Publisher share</h2>
            <p class="text-micro text-ink-tertiary">Spend distribution</p>
            <div class="relative">
              <EChart
                :option="channelSpendPieOption"
                :height="240"
                :summary="`Spend distribution: ${data.channels.map((r) => `${r.channel} ${money(r.spend)}`).join(', ')}`"
              />
              <div class="pointer-events-none absolute inset-0 flex flex-col items-center justify-center" style="top: -24px">
                <span class="text-[1.5rem] font-bold tabular">{{ money(spendTotal) }}</span>
                <span class="text-[10px] font-semibold uppercase tracking-widest text-ink-tertiary">Total Spend</span>
              </div>
            </div>
          </div>
        </div>

        <!-- ROAS by Channel + Conversions by Channel + Publisher Performance -->
        <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
          <div class="rounded-card border border-line bg-surface p-4" v-gsap-hover>
            <h2 class="text-sm font-semibold">ROAS by Channel</h2>
            <p class="text-micro text-ink-tertiary">Highest to lowest · {{ data.model }}</p>
            <EChart
              :option="channelRoasOption"
              :height="220"
              :summary="`ROAS by channel: ${[...data.channels].sort((a, b) => (b.roas ?? -1) - (a.roas ?? -1)).map((r) => `${r.channel} ${ratio(r.roas)}`).join(', ')}`"
            />
          </div>
          <div class="rounded-card border border-line bg-surface p-4" v-gsap-hover>
            <h2 class="text-sm font-semibold">Channel Radar</h2>
            <p class="text-micro text-ink-tertiary">Conversions & clicks · {{ data.model }}</p>
            <EChart
              :option="channelRadarOption"
              :height="220"
              :summary="`Channel radar: ${data.channels.map((r) => `${r.channel} ${count(r.conversions)} conv, ${count(r.clicks)} clicks`).join(', ')}`"
            />
          </div>
          <div class="rounded-card border border-line bg-surface p-4" v-gsap-hover>
            <h2 class="text-sm font-semibold">Spend vs Revenue</h2>
            <p class="text-micro text-ink-tertiary">Bubble size = ROAS</p>
            <EChart
              :option="publisherScatterOption"
              :height="220"
              :summary="`Publisher scatter: ${data.channels.map((r) => `${r.channel}: spend ${money(r.spend)}, revenue ${money(r.revenue)}`).join(', ')}`"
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
            <table class="w-full min-w-[780px] text-left text-body">
              <thead class="border-b border-line bg-page text-micro uppercase tracking-wide text-ink-tertiary">
                <tr>
                  <th class="px-4 py-2 font-medium">Campaign</th>
                  <th class="px-4 py-2 font-medium">Channel</th>
                  <th class="px-4 py-2 font-medium">Status</th>
                  <th class="px-4 py-2 font-medium">Budget utilization</th>
                  <th class="px-4 py-2 text-right font-medium">
                    <button type="button" class="inline-flex items-center gap-1 hover:text-ink" @click="setSort('spend')">
                      Spend <span aria-hidden="true">{{ sortKey === 'spend' ? (sortDir === 'desc' ? '↓' : '↑') : '↕' }}</span>
                    </button>
                  </th>
                  <th class="px-4 py-2 text-right font-medium">
                    <button type="button" class="inline-flex items-center gap-1 hover:text-ink" @click="setSort('revenue')">
                      Revenue <span aria-hidden="true">{{ sortKey === 'revenue' ? (sortDir === 'desc' ? '↓' : '↑') : '↕' }}</span>
                    </button>
                  </th>
                  <th class="px-4 py-2 text-right font-medium">
                    <button type="button" class="inline-flex items-center gap-1 hover:text-ink" @click="setSort('roas')">
                      ROAS <span aria-hidden="true">{{ sortKey === 'roas' ? (sortDir === 'desc' ? '↓' : '↑') : '↕' }}</span>
                    </button>
                  </th>
                  <th class="px-4 py-2 text-right font-medium">Conversions</th>
                </tr>
              </thead>
              <tbody class="divide-y divide-line">
                <tr v-for="campaign in sortedCampaigns" :key="campaign.id" class="hover:bg-page/50">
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
                  <td class="px-4 py-2.5 text-right">
                    <span
                      class="inline-flex items-center rounded-pill px-1.5 py-0.5 text-micro font-medium tabular"
                      :class="{
                        'bg-ok/15 text-ok': roasTag(campaign) === 'high',
                        'bg-danger/15 text-danger': roasTag(campaign) === 'low',
                        'text-ink': roasTag(campaign) === 'normal',
                      }"
                    >{{ ratio(campaign.roas) }}</span>
                  </td>
                  <td class="px-4 py-2.5 text-right tabular">{{ count(campaign.conversions) }}</td>
                </tr>
                <tr v-if="sortedCampaigns.length === 0">
                  <td colspan="8" class="px-4 py-6 text-center text-ink-secondary">
                    No campaigns match these filters.
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </template>

      <!-- Budget suggestion -->
      <div v-if="suggestion" class="rounded-card border border-line bg-surface p-4" v-gsap-hover>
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
