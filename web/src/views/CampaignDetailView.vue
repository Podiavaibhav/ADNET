<script setup lang="ts">
import { Pencil, Trash2 } from 'lucide-vue-next'
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import CampaignDrawer from '@/components/CampaignDrawer.vue'
import EChart from '@/components/EChart.vue'
import InlineError from '@/components/InlineError.vue'
import MetricCard from '@/components/MetricCard.vue'
import StatusBadge from '@/components/StatusBadge.vue'
import { ApiError, api } from '@/lib/api'
import { count, date, dateTime, money, percent, ratio } from '@/lib/format'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import type { Advertiser, CampaignDetail, CampaignPerformance } from '@/types'

const auth = useAuthStore()
const ui = useUiStore()
const route = useRoute()
const router = useRouter()

const id = computed(() => String(route.params.id))
const detail = ref<CampaignDetail | null>(null)
const performance = ref<CampaignPerformance | null>(null)
const advertisers = ref<Advertiser[]>([])
const loading = ref(true)
const error = ref('')
const conflict = ref('')
const editOpen = ref(false)
const amount = ref<number | null>(null)
const spendError = ref('')
const spendBusy = ref(false)
const spendKey = ref<string | null>(null)
const lifecycleBusy = ref(false)

async function load() {
  loading.value = true
  error.value = ''
  try {
    detail.value = await api.get<CampaignDetail>(`/campaigns/${id.value}`)
    performance.value = await api.get<CampaignPerformance>(
      `/campaigns/${id.value}/performance?model=last-touch`,
    )
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not load the campaign.'
  } finally {
    loading.value = false
  }
}

const deliveryOption = computed(() => ({
  grid: { left: 8, right: 8, top: 28, bottom: 8, containLabel: true },
  tooltip: { trigger: 'axis', backgroundColor: '#fff', borderColor: '#e5e7eb', textStyle: { color: '#111', fontSize: 12 } },
  legend: { top: 0, textStyle: { color: '#6b7280', fontSize: 11 }, itemWidth: 12, itemHeight: 2 },
  xAxis: {
    type: 'category',
    data: (detail.value?.delivery ?? []).map((point) => date(point.date)),
    axisLabel: { color: '#9ca3af', fontSize: 10 },
    axisLine: { lineStyle: { color: '#e5e7eb' } },
    axisTick: { show: false },
  },
  yAxis: {
    type: 'value',
    axisLabel: { color: '#9ca3af', fontSize: 10 },
    splitLine: { lineStyle: { color: '#e5e7eb', type: 'dashed' } },
    axisLine: { show: false },
    axisTick: { show: false },
  },
  series: [
    {
      name: 'Impressions',
      type: 'bar',
      data: (detail.value?.delivery ?? []).map((point) => point.impressions),
      itemStyle: { color: '#257de0', borderRadius: [4, 4, 0, 0] },
      barMaxWidth: 24,
    },
    {
      name: 'Clicks',
      type: 'bar',
      data: (detail.value?.delivery ?? []).map((point) => point.clicks),
      itemStyle: { color: '#00b894', borderRadius: [4, 4, 0, 0] },
      barMaxWidth: 24,
    },
  ],
}))

async function changeStatus(status: string) {
  if (!detail.value) return
  conflict.value = ''
  lifecycleBusy.value = true
  try {
    await api.post(`/campaigns/${id.value}/status`, {
      status,
      rowVersion: detail.value.campaign.rowVersion,
    })
    ui.notify(`Campaign moved to ${status}.`)
    await load()
  } catch (caught) {
    conflict.value =
      caught instanceof ApiError && caught.status === 409
        ? caught.message
        : caught instanceof Error
          ? caught.message
          : 'Status change failed.'
  } finally {
    lifecycleBusy.value = false
  }
}

async function recordSpend() {
  spendError.value = ''
  if (!amount.value || amount.value <= 0) {
    spendError.value = 'Enter a positive amount.'
    return
  }

  // Reuse one key while retrying; a new action gets a new key.
  spendKey.value ??= crypto.randomUUID()
  spendBusy.value = true
  try {
    await api.post(
      `/campaigns/${id.value}/spend`,
      { amount: amount.value },
      { 'Idempotency-Key': spendKey.value },
    )
    spendKey.value = null
    amount.value = null
    ui.notify('Spend recorded.')
    await load()
  } catch (caught) {
    spendError.value = caught instanceof Error ? caught.message : 'Spend was not recorded.'
  } finally {
    spendBusy.value = false
  }
}

async function remove() {
  if (!detail.value) return
  if (!window.confirm('Delete this draft campaign? This cannot be undone.')) return
  try {
    await api.delete(`/campaigns/${id.value}`)
    ui.notify('Draft campaign deleted.')
    await router.replace('/campaigns')
  } catch (caught) {
    conflict.value = caught instanceof Error ? caught.message : 'Delete failed.'
  }
}

onMounted(async () => {
  try {
    advertisers.value = await api.get<Advertiser[]>('/advertisers')
  } catch {
    advertisers.value = []
  }
  await load()
})

const campaign = computed(() => detail.value?.campaign ?? null)
const editable = computed(
  () => auth.canWriteCampaigns && campaign.value !== null && campaign.value.status !== 'Completed',
)
</script>

<template>
  <section class="space-y-5">
    <InlineError v-if="error" :message="error" @retry="load" />

    <div v-if="loading && !detail" class="text-sm text-ink-secondary">Loading campaign…</div>

    <template v-if="detail && campaign">
      <div class="flex flex-wrap items-start justify-between gap-3 rounded-card border border-line bg-surface p-5">
        <div>
          <div class="flex flex-wrap items-center gap-2">
            <h2 class="text-section font-semibold">{{ campaign.name }}</h2>
            <StatusBadge :status="campaign.status" />
          </div>
          <p class="mt-1 text-xs text-ink-secondary">
            {{ campaign.advertiserName }} · {{ campaign.channel }} · {{ date(campaign.startDate) }} –
            {{ date(campaign.endDate) }} (UTC)
          </p>
        </div>

        <div v-if="auth.canWriteCampaigns" class="flex flex-wrap gap-2">
          <button
            v-for="status in campaign.allowedStatuses"
            :key="status"
            type="button"
            :disabled="lifecycleBusy"
            class="rounded border border-line px-3 py-1.5 text-xs font-medium hover:bg-page disabled:opacity-50"
            @click="changeStatus(status)"
          >
            Move to {{ status }}
          </button>
          <button
            v-if="editable"
            type="button"
            class="inline-flex items-center gap-1 rounded border border-line px-3 py-1.5 text-xs font-medium hover:bg-page"
            @click="editOpen = true"
          >
            <Pencil :size="14" aria-hidden="true" />
            Edit
          </button>
          <button
            v-if="campaign.status === 'Draft'"
            type="button"
            class="inline-flex items-center gap-1 rounded border border-line px-3 py-1.5 text-xs font-medium text-danger hover:bg-red-50"
            @click="remove"
          >
            <Trash2 :size="14" aria-hidden="true" />
            Delete
          </button>
        </div>
      </div>

      <div
        v-if="conflict"
        role="alert"
        class="rounded-card border border-amber-200 bg-amber-50 p-3 text-sm text-warn"
      >
        {{ conflict }}
        <button type="button" class="ml-2 font-medium underline" @click="load">Reload campaign</button>
      </div>

      <div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <MetricCard label="Spend" :value="money(performance?.metrics.spend ?? campaign.spent)" />
        <MetricCard label="Revenue" :value="money(performance?.metrics.revenue)" detail="Attributed, last-touch" />
        <MetricCard label="ROAS" :value="ratio(performance?.metrics.roas)" />
        <MetricCard label="Conversions" :value="count(performance?.metrics.conversions)" />
      </div>

      <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <div class="rounded-card border border-line bg-surface p-4 xl:col-span-2">
          <div class="flex items-center justify-between">
            <h3 class="text-section font-semibold">Delivery, last 30 days</h3>
            <span class="text-micro text-ink-secondary">UTC days</span>
          </div>
          <EChart
            :option="deliveryOption"
            :height="230"
            :summary="`Impressions and clicks per day. ${detail.delivery.reduce((sum, point) => sum + point.impressions, 0)} impressions and ${detail.delivery.reduce((sum, point) => sum + point.clicks, 0)} clicks in the last 30 days.`"
          />
        </div>

        <div class="rounded-card border border-line bg-surface p-4">
          <h3 class="text-section font-semibold">Budget</h3>
          <p class="mt-2 text-2xl font-semibold tabular">{{ money(campaign.spent) }}</p>
          <p class="text-xs text-ink-secondary">of {{ money(campaign.budget) }} ({{ campaign.budgetUsedPercent.toFixed(1) }}%)</p>
          <div class="mt-3 h-2 overflow-hidden rounded-full bg-page">
            <div
              class="h-full rounded-full"
              :class="campaign.budgetUsedPercent >= 90 ? 'bg-danger' : 'bg-brand'"
              :style="{ width: `${Math.min(100, campaign.budgetUsedPercent)}%` }"
            />
          </div>
          <p class="mt-2 text-xs text-ink-secondary">Remaining {{ money(campaign.remaining) }}</p>
          <p class="mt-3 text-micro text-ink-secondary">
            Spend comes only from the ledger. The database check constraint keeps 0 ≤ spent ≤ budget.
          </p>
        </div>
      </div>

      <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <div class="rounded-card border border-line bg-surface p-4">
          <h3 class="text-section font-semibold">Record spend</h3>
          <p class="mt-1 text-xs text-ink-secondary">
            Requires an idempotency key, sent once per action and reused when you retry the same request.
            A breach of the remaining budget saves nothing.
          </p>
          <form class="mt-3 space-y-3" @submit.prevent="recordSpend">
            <div>
              <label for="spend-amount" class="block text-xs font-medium text-ink-secondary">Amount (INR)</label>
              <input
                id="spend-amount"
                v-model.number="amount"
                type="number"
                min="0.01"
                step="0.01"
                class="mt-1 w-full rounded border border-line px-3 py-2 text-sm tabular"
                :disabled="campaign.status !== 'Active'"
              />
            </div>
            <p v-if="spendError" role="alert" class="text-xs text-danger">{{ spendError }}</p>
            <p v-if="campaign.status !== 'Active'" class="text-xs text-ink-secondary">
              Spend can only be recorded on an active campaign.
            </p>
            <button
              type="submit"
              :disabled="spendBusy || campaign.status !== 'Active'"
              class="w-full rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-brand-hover disabled:opacity-50"
            >
              {{ spendBusy ? 'Recording…' : 'Record spend' }}
            </button>
            <p v-if="spendKey" class="text-micro text-ink-secondary">
              Retrying with key <code class="break-all">{{ spendKey }}</code>
            </p>
          </form>
        </div>

        <div class="rounded-card border border-line bg-surface xl:col-span-2">
          <div class="flex items-center justify-between border-b border-line px-4 py-3">
            <h3 class="text-section font-semibold">Spend ledger</h3>
            <span class="text-micro text-ink-secondary">{{ detail.spendEntryCount }} entries</span>
          </div>
          <div class="overflow-x-auto">
            <table class="w-full min-w-[520px] text-left text-sm">
              <thead class="bg-page text-micro uppercase tracking-wide text-ink-secondary">
                <tr>
                  <th class="px-4 py-2 font-medium">Recorded (UTC)</th>
                  <th class="px-4 py-2 text-right font-medium">Amount</th>
                  <th class="px-4 py-2 font-medium">Idempotency key</th>
                </tr>
              </thead>
              <tbody class="divide-y divide-line">
                <tr v-for="entry in detail.spend" :key="entry.id">
                  <td class="px-4 py-2 text-xs text-ink-secondary">{{ dateTime(entry.occurredAt) }}</td>
                  <td class="px-4 py-2 text-right tabular">{{ money(entry.amount, true) }}</td>
                  <td class="px-4 py-2 text-xs text-ink-secondary">
                    <span class="break-all">{{ entry.idempotencyKey }}</span>
                  </td>
                </tr>
                <tr v-if="detail.spend.length === 0">
                  <td colspan="3" class="px-4 py-6 text-center text-ink-secondary">No spend recorded yet.</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </div>

      <p class="text-micro text-ink-secondary">
        CTR {{ percent(performance?.metrics.ctr) }} · CPC {{ money(performance?.metrics.cpc, true) }} ·
        CPA {{ money(performance?.metrics.cpa, true) }} · ROI {{ percent(performance?.metrics.roi) }}
      </p>

      <CampaignDrawer
        v-if="editOpen"
        :campaign="campaign"
        :advertisers="advertisers"
        @close="editOpen = false"
        @saved="((editOpen = false), ui.notify('Campaign updated.'), load())"
      />
    </template>
  </section>
</template>
