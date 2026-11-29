<script setup lang="ts">
import { ArrowRight } from 'lucide-vue-next'
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { ApiError } from '@/lib/api'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
const router = useRouter()
const route = useRoute()

const email = ref('')
const password = ref('')
const error = ref('')
const busy = ref(false)

const demoMode = true // Local demo build — demo accounts always shown
const demoAccounts = [
  { label: 'Agency admin — Alpha', email: 'admin@alpha.test', detail: 'Nova Digital · all tenant data' },
  { label: 'Campaign manager — Alpha', email: 'manager@alpha.test', detail: 'Nova Digital · campaigns and spend' },
  { label: 'Advertiser viewer — Alpha', email: 'viewer@alpha.test', detail: 'Aster Mobile only' },
  { label: 'Agency admin — Beta', email: 'admin@beta.test', detail: 'Meridian Media · all tenant data' },
  { label: 'Campaign manager — Beta', email: 'manager@beta.test', detail: 'Meridian Media · campaigns and spend' },
  { label: 'Advertiser viewer — Beta', email: 'viewer@beta.test', detail: 'Drift Travel only' },
]

async function submit() {
  error.value = ''
  busy.value = true
  try {
    await auth.login(email.value.trim(), password.value)
    const redirect = typeof route.query.redirect === 'string' ? route.query.redirect : '/'
    await router.replace(redirect)
  } catch (caught) {
    error.value =
      caught instanceof ApiError && caught.status === 429
        ? 'Too many attempts. Wait a minute and try again.'
        : caught instanceof ApiError
          ? caught.message
          : 'Sign-in failed.'
  } finally {
    busy.value = false
  }
}

async function useDemo(account: string) {
  email.value = account
  password.value = 'Demo_Passw0rd!2026'
  await submit()
  // Ensure navigation even if the router guard hasn't redirected yet
  const redirect = typeof route.query.redirect === 'string' ? route.query.redirect : '/'
  if (router.currentRoute.value.path === '/login') {
    await router.replace(redirect)
  }
}
</script>

<template>
  <div class="flex min-h-screen flex-col justify-center bg-page px-4 py-10">
    <div class="mx-auto w-full max-w-sm">
      <p class="text-xs font-semibold uppercase tracking-wider text-brand">AdPilot</p>
      <h1 class="mt-1 text-title font-semibold tracking-tight">Campaign performance, without the guesswork.</h1>
      <p class="mt-2 text-sm text-ink-secondary">
        Multi-tenant spend, delivery and attribution on synthetic demo data.
      </p>

      <form class="mt-6 space-y-4 rounded-card border border-line bg-surface p-5 shadow-card" @submit.prevent="submit">
        <div>
          <label for="email" class="block text-xs font-medium text-ink-secondary">Email</label>
          <input
            id="email"
            v-model="email"
            type="email"
            autocomplete="username"
            required
            class="mt-1 w-full rounded border border-line px-3 py-2 text-sm focus:border-brand focus:outline-none"
          />
        </div>
        <div>
          <label for="password" class="block text-xs font-medium text-ink-secondary">Password</label>
          <input
            id="password"
            v-model="password"
            type="password"
            autocomplete="current-password"
            required
            class="mt-1 w-full rounded border border-line px-3 py-2 text-sm focus:border-brand focus:outline-none"
          />
        </div>

        <p v-if="error" role="alert" class="text-sm text-danger">{{ error }}</p>

        <button
          type="submit"
          :disabled="busy"
          class="inline-flex w-full items-center justify-center gap-2 rounded bg-brand px-3 py-2 text-sm font-medium text-white hover:bg-indigo-600 disabled:opacity-60"
        >
          {{ busy ? 'Signing in…' : 'Sign in' }}
          <ArrowRight v-if="!busy" :size="16" aria-hidden="true" />
        </button>
      </form>

      <div v-if="demoMode" class="mt-5 rounded-card border border-line bg-surface p-4">
        <p class="text-xs font-medium text-ink-secondary">Local demo accounts</p>
        <ul class="mt-2 space-y-2">
          <li v-for="account in demoAccounts" :key="account.email">
            <button
              type="button"
              class="w-full rounded border border-line px-3 py-2 text-left text-sm hover:border-brand hover:bg-brand-soft"
              @click="useDemo(account.email)"
            >
              <span class="font-medium">{{ account.label }}</span>
              <span class="block text-xs text-ink-secondary">{{ account.detail }}</span>
            </button>
          </li>
        </ul>
      </div>

      <p class="mt-6 text-center text-xs text-ink-secondary">
        Synthetic data only. Demo passwords are local and never used outside this machine.
      </p>
    </div>
  </div>
</template>
