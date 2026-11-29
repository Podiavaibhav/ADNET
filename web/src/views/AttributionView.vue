<script setup lang="ts">
import { RefreshCw } from 'lucide-vue-next'
import { computed, onMounted, reactive, ref } from 'vue'

import EmptyState from '@/components/ui/EmptyState.vue'
import InlineError from '@/components/InlineError.vue'
import { ApiError, api, query } from '@/lib/api'
import { count, date, dateTime, daysAgoUtc, money, percent, todayUtc } from '@/lib/format'
import { useAuthStore } from '@/stores/auth'
import type {
  Advertiser,
  AttributionResult,
  AttributionRun,
  ConversionListItem,
  Journey,
} from '@/types'

const auth = useAuthStore()

const advertisers = ref<Advertiser[]>([])
const results = ref<AttributionResult | null>(null)
const conversions = ref<ConversionListItem[]>([])
const journey = ref<Journey | null>(null)
const selectedConversion = ref('')
const loading = ref(true)
const busy = ref(false)
const error = ref('')
const notice = ref('')

const filters = reactive({
  advertiserId: '',
  from: daysAgoUtc(89),
  to: todayUtc(),
  model: 'last-touch',
})

async function load() {
  if (!filters.advertiserId) {
    loading.value = false
    return
  }

  loading.value = true
  error.value = ''
  try {
    results.value = await api.get<AttributionResult>(
      `/attribution/results${query({
        advertiserId: filters.advertiserId,
        from: filters.from,
        to: filters.to,
      })}`,
    )
    conversions.value = await api.get<ConversionListItem[]>(
      `/attribution/conversions${query({
        advertiserId: filters.advertiserId,
        from: filters.from,
        to: filters.to,
        model: filters.model,
      })}`,
    )
    if (conversions.value.length > 0 && !selectedConversion.value) {
      selectedConversion.value = conversions.value[0].conversionId
    }
    await loadJourney()
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : 'Could not load attribution results.'
  } finally {
    loading.value = false
  }
}

async function loadJourney() {
  if (!selectedConversion.value) {
    journey.value = null
    return
  }

  try {
    journey.value = await api.get<Journey>(
      `/attribution/journey/${selectedConversion.value}${query({ model: filters.model })}`,
    )
  } catch {
    journey.value = null
  }
}

async function recalculate() {
  busy.value = true
  error.value = ''
  notice.value = ''
  try {
    const run = await api.post<AttributionRun>('/attribution/runs', {
      advertiserId: filters.advertiserId,
      from: filters.from,
      to: filters.to,
    })
    notice.value =
      run.status === 'Succeeded'
        ? `Recalculated ${run.conversionCount} conversions across all three models.`
        : `Run finished with status ${run.status}.`
    await load()
  } catch (caught) {
    error.value =
      caught instanceof ApiError && caught.status === 409
        ? 'A run is already in progress for this advertiser.'
        : caught instanceof ApiError && caught.status === 503
          ? 'Attribution service is warming up. Try again in a moment.'
          : caught instanceof Error
            ? caught.message
            : 'Recalculation failed.'
  } finally {
    busy.value = false
  }
}

const unattributed = computed(() => {
  const model = results.value?.models.find((row) => row.model === filters.model)
  return model ?? null
})

onMounted(async () => {
  try {
    advertisers.value = await api.get<Advertiser[]>('/advertisers')
    filters.advertiserId = auth.user?.advertiserId ?? advertisers.value[0]?.id ?? ''
  } catch {
    advertisers.value = []
  }
  await load()
})
</script>

<template>
  <section class="space-y-4">
    <div class="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-3">
      <div v-if="!auth.isViewer">
        <label for="attribution-advertiser" class="block text-micro font-medium text-ink-secondary">
          Advertiser
        </label>
        <select
          id="attribution-advertiser"
          v-model="filters.advertiserId"
          class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
          @change="load"
        >
          <option value="" disabled>Choose an advertiser</option>
          <option v-for="advertiser in advertisers" :key="advertiser.id" :value="advertiser.id">
            {{ advertiser.name }}
          </option>
        </select>
      </div>

      <div>
        <label for="attribution-from" class="block text-micro font-medium text-ink-secondary">From (UTC)</label>
        <input
          id="attribution-from"
          v-model="filters.from"
          type="date"
          class="mt-1 rounded border border-line px-2 py-1.5 text-sm"
          @change="load"
        />
      </div>
      <div>
        <label for="attribution-to" class="block text-micro font-medium text-ink-secondary">To (UTC)</label>
        <input
          id="attribution-to"
          v-model="filters.to"
          type="date"
          class="mt-1 rounded border border-line px-2 py-1.5 text-sm"
          @change="load"
        />
      </div>
      <div>
        <label for="attribution-model" class="block text-micro font-medium text-ink-secondary">
          Dashboard model
        </label>
        <select
          id="attribution-model"
          v-model="filters.model"
          class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm"
          @change="loadJourney"
        >
          <option value="last-touch">Last-touch</option>
          <option value="first-touch">First-touch</option>
          <option value="linear">Linear</option>
        </select>
      </div>

      <button
        type="button"
        :disabled="busy || !filters.advertiserId"
        class="ml-auto inline-flex items-center gap-1.5 rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-brand-hover disabled:opacity-50"
        @click="recalculate"
      >
        <RefreshCw :size="15" :class="busy ? 'animate-spin' : ''" aria-hidden="true" />
        {{ busy ? 'Recalculating…' : 'Recalculate' }}
      </button>
    </div>

    <InlineError v-if="error" :message="error" @retry="load" />
    <p v-if="notice" role="status" class="rounded-card border border-emerald-200 bg-emerald-50 p-3 text-sm text-ok">
      {{ notice }}
    </p>

    <div
      v-if="results"
      class="flex flex-wrap items-center gap-3 rounded-card border border-line bg-surface px-4 py-3 text-xs text-ink-secondary"
    >
      <span>Last successful run: <strong class="text-ink">{{ dateTime(results.lastRunAt) }}</strong></span>
      <span>Range: {{ date(results.from) }} – {{ date(results.to) }}</span>
      <span
        class="rounded-full border px-2 py-0.5"
        :class="results.stale ? 'border-amber-200 bg-amber-50 text-warn' : 'border-emerald-200 bg-emerald-50 text-ok'"
      >
        {{ results.stale ? 'Stale: newer events or range not fully covered' : 'Up to date' }}
      </span>
      <span v-if="results.runsRunning">A run is in progress.</span>
    </div>

    <div v-if="results" class="grid grid-cols-1 gap-3 md:grid-cols-3">
      <div
        v-for="model in results.models"
        :key="model.model"
        class="rounded-card border bg-surface p-4"
        :class="model.model === filters.model ? 'border-brand' : 'border-line'"
      >
        <div class="flex items-center justify-between">
          <h2 class="text-section font-semibold capitalize">{{ model.model.replace('-', ' ') }}</h2>
          <span v-if="model.model === filters.model" class="text-micro font-medium text-brand">Dashboard</span>
        </div>
        <p class="mt-2 text-2xl font-semibold tabular">{{ money(model.revenue) }}</p>
        <p class="text-xs text-ink-secondary">{{ count(model.conversions) }} attributed conversions</p>
        <p class="mt-2 text-xs text-ink-secondary">
          Unattributed: {{ count(model.unattributedConversions) }} conversions ·
          {{ money(model.unattributedRevenue) }}
        </p>
      </div>
    </div>

    <EmptyState
      v-if="!loading && !filters.advertiserId"
      title="Choose an advertiser"
      description="Attribution is calculated per advertiser: pick one to compare models and inspect an example journey."
    />

    <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
      <div class="rounded-card border border-line bg-surface">
        <div class="border-b border-line px-4 py-3">
          <h2 class="text-section font-semibold">Recent conversions</h2>
          <p class="text-xs text-ink-secondary">Select one to inspect its clicks and credit.</p>
        </div>
        <div class="max-h-80 overflow-y-auto">
          <table class="w-full text-left text-sm">
            <thead class="bg-page text-micro uppercase tracking-wide text-ink-secondary">
              <tr>
                <th class="px-4 py-2 font-medium">Conversion</th>
                <th class="px-4 py-2 text-right font-medium">Revenue</th>
                <th class="px-4 py-2 font-medium">Attributed</th>
              </tr>
            </thead>
            <tbody class="divide-y divide-line">
              <tr
                v-for="conversion in conversions"
                :key="conversion.conversionId"
                class="cursor-pointer hover:bg-page"
                :class="selectedConversion === conversion.conversionId ? 'bg-brand-soft' : ''"
                @click="((selectedConversion = conversion.conversionId), loadJourney())"
              >
                <td class="px-4 py-2 text-xs">
                  {{ dateTime(conversion.occurredAt) }}
                  <span class="block text-micro text-ink-secondary">
                    {{ conversion.campaignName ?? 'No eligible click' }}
                  </span>
                </td>
                <td class="px-4 py-2 text-right tabular">{{ money(conversion.revenue) }}</td>
                <td class="px-4 py-2 text-xs">
                  {{ conversion.attributed ? 'Yes' : 'Unattributed' }}
                </td>
              </tr>
              <tr v-if="conversions.length === 0">
                <td colspan="3" class="px-4 py-6 text-center text-ink-secondary">
                  No conversions in this range.
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div class="rounded-card border border-line bg-surface p-4">
        <h2 class="text-section font-semibold">Example journey</h2>
        <template v-if="journey">
          <p class="mt-1 text-xs text-ink-secondary">
            Conversion {{ dateTime(journey.conversionAt) }} · {{ money(journey.revenue) }} ·
            {{ journey.model }}
          </p>
          <ol class="mt-3 space-y-3">
            <li
              v-for="(touch, index) in journey.touches"
              :key="touch.eventId"
              class="relative border-l-2 border-brand/40 pl-4"
            >
              <span class="absolute -left-[5px] top-1 size-2 rounded-full bg-brand" aria-hidden="true" />
              <p class="text-sm font-medium">{{ touch.campaignName }}</p>
              <p class="text-xs text-ink-secondary">
                Click {{ index + 1 }} · {{ dateTime(touch.occurredAt) }}
              </p>
              <p class="text-xs text-ink-secondary">
                Credit {{ touch.fraction === null ? '—' : percent(touch.fraction, 1) }} ·
                {{ money(touch.revenue) }} · fraction {{ touch.fraction?.toFixed(6) ?? '—' }}
              </p>
            </li>
            <li v-if="journey.touches.length === 0" class="text-sm text-ink-secondary">
              This conversion has no eligible click in the previous 30 days, so it is unattributed.
            </li>
          </ol>
          <p class="mt-4 text-micro text-ink-secondary">
            Eligible clicks: same advertiser and user reference, previous 30 days including the boundary,
            strictly before the conversion. Sorted by time then event id.
          </p>
        </template>
        <p v-else class="mt-2 text-sm text-ink-secondary">Select a conversion to see its journey.</p>
        <p v-if="unattributed" class="mt-3 text-micro text-ink-secondary">
          Unattributed revenue is not credited to any campaign; it still counts as revenue in the
          dashboard only when a model has credited the conversion.
        </p>
      </div>
    </div>
  </section>
</template>
