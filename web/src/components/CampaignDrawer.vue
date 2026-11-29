<script setup lang="ts">
import { ref } from 'vue'

import Drawer from '@/components/Drawer.vue'
import { ApiError, api } from '@/lib/api'
import type { Advertiser, Campaign } from '@/types'

const props = defineProps<{
  campaign: Campaign | null
  advertisers: Advertiser[]
}>()

const emit = defineEmits<{ close: []; saved: [] }>()

const editing = props.campaign !== null
const form = ref({
  name: props.campaign?.name ?? '',
  advertiserId: props.campaign?.advertiserId ?? props.advertisers[0]?.id ?? '',
  channel: props.campaign?.channel ?? 'Search',
  startDate: props.campaign?.startDate ?? new Date().toISOString().slice(0, 10),
  endDate:
    props.campaign?.endDate ??
    new Date(Date.now() + 21 * 86_400_000).toISOString().slice(0, 10),
  budget: props.campaign?.budget ?? 100000,
})

const errors = ref<Record<string, string>>({})
const conflict = ref('')
const busy = ref(false)

function validate(): boolean {
  const next: Record<string, string> = {}
  if (form.value.name.trim().length < 1 || form.value.name.trim().length > 120) {
    next.name = 'Name must be 1 to 120 characters.'
  }
  if (!form.value.advertiserId) next.advertiserId = 'Choose an advertiser.'
  if (!form.value.startDate || !form.value.endDate) {
    next.endDate = 'Both dates are required.'
  } else if (form.value.endDate < form.value.startDate) {
    next.endDate = 'End date cannot precede start date.'
  }
  const budget = Number(form.value.budget)
  if (!Number.isFinite(budget) || budget <= 0) {
    next.budget = 'Budget must be positive.'
  } else if (Math.round(budget * 100) !== budget * 100) {
    next.budget = 'Budget allows at most two decimals.'
  } else if (props.campaign && budget < props.campaign.spent) {
    next.budget = 'Budget cannot be below recorded spend.'
  }
  errors.value = next
  return Object.keys(next).length === 0
}

async function submit() {
  conflict.value = ''
  if (!validate()) return
  busy.value = true
  try {
    const body = {
      name: form.value.name.trim(),
      advertiserId: form.value.advertiserId,
      channel: form.value.channel,
      startDate: form.value.startDate,
      endDate: form.value.endDate,
      budget: Number(form.value.budget),
      rowVersion: props.campaign?.rowVersion ?? null,
    }
    if (editing && props.campaign) {
      await api.put(`/campaigns/${props.campaign.id}`, body)
    } else {
      await api.post('/campaigns', body)
    }
    emit('saved')
  } catch (caught) {
    if (caught instanceof ApiError && caught.status === 409) {
      conflict.value = caught.message
    } else if (caught instanceof ApiError && caught.field) {
      errors.value = { [caught.field]: caught.message }
    } else {
      errors.value = { form: caught instanceof Error ? caught.message : 'Save failed.' }
    }
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <Drawer
    :title="editing ? 'Edit campaign' : 'New campaign'"
    :description="editing ? 'Changes use a row version; a stale edit is rejected.' : 'New campaigns start as drafts.'"
    @close="emit('close')"
  >
    <form class="space-y-4" novalidate @submit.prevent="submit">
      <div>
        <label for="campaign-name" class="block text-xs font-medium text-ink-secondary">Name</label>
        <input
          id="campaign-name"
          v-model="form.name"
          maxlength="120"
          class="mt-1 w-full rounded border px-3 py-2 text-sm"
          :class="errors.name ? 'border-danger' : 'border-line'"
          :aria-invalid="Boolean(errors.name)"
          aria-describedby="campaign-name-error"
        />
        <p v-if="errors.name" id="campaign-name-error" class="mt-1 text-xs text-danger">{{ errors.name }}</p>
      </div>

      <div>
        <label for="campaign-advertiser" class="block text-xs font-medium text-ink-secondary">Advertiser</label>
        <select
          id="campaign-advertiser"
          v-model="form.advertiserId"
          class="mt-1 w-full rounded border border-line bg-surface px-3 py-2 text-sm"
        >
          <option v-for="advertiser in advertisers" :key="advertiser.id" :value="advertiser.id">
            {{ advertiser.name }}
          </option>
        </select>
        <p v-if="errors.advertiserId" class="mt-1 text-xs text-danger">{{ errors.advertiserId }}</p>
      </div>

      <div>
        <label for="campaign-channel" class="block text-xs font-medium text-ink-secondary">Channel</label>
        <select
          id="campaign-channel"
          v-model="form.channel"
          class="mt-1 w-full rounded border border-line bg-surface px-3 py-2 text-sm"
        >
          <option v-for="channel in ['Search', 'Social', 'Display', 'Video']" :key="channel" :value="channel">
            {{ channel }}
          </option>
        </select>
      </div>

      <div class="grid grid-cols-2 gap-3">
        <div>
          <label for="campaign-start" class="block text-xs font-medium text-ink-secondary">Start date</label>
          <input
            id="campaign-start"
            v-model="form.startDate"
            type="date"
            class="mt-1 w-full rounded border border-line px-3 py-2 text-sm"
          />
        </div>
        <div>
          <label for="campaign-end" class="block text-xs font-medium text-ink-secondary">End date</label>
          <input
            id="campaign-end"
            v-model="form.endDate"
            type="date"
            class="mt-1 w-full rounded border px-3 py-2 text-sm"
            :class="errors.endDate ? 'border-danger' : 'border-line'"
          />
          <p v-if="errors.endDate" class="mt-1 text-xs text-danger">{{ errors.endDate }}</p>
        </div>
      </div>

      <div>
        <label for="campaign-budget" class="block text-xs font-medium text-ink-secondary">
          Budget (INR)
        </label>
        <input
          id="campaign-budget"
          v-model.number="form.budget"
          type="number"
          min="1"
          step="0.01"
          class="mt-1 w-full rounded border px-3 py-2 text-sm tabular"
          :class="errors.budget ? 'border-danger' : 'border-line'"
        />
        <p v-if="errors.budget" class="mt-1 text-xs text-danger">{{ errors.budget }}</p>
      </div>

      <p v-if="errors.form" role="alert" class="text-sm text-danger">{{ errors.form }}</p>

      <div v-if="conflict" role="alert" class="rounded border border-amber-200 bg-amber-50 p-3 text-sm text-warn">
        {{ conflict }}
        <button type="button" class="ml-2 font-medium underline" @click="emit('saved')">
          Reload
        </button>
      </div>

      <div class="flex justify-end gap-2 border-t border-line pt-4">
        <button
          type="button"
          class="rounded border border-line px-3 py-2 text-sm hover:bg-page"
          @click="emit('close')"
        >
          Cancel
        </button>
        <button
          type="submit"
          :disabled="busy"
          class="rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-brand-hover disabled:opacity-60"
        >
          {{ busy ? 'Saving…' : editing ? 'Save changes' : 'Create draft' }}
        </button>
      </div>
    </form>
  </Drawer>
</template>
