<script setup lang="ts">
import { ArrowRight, BarChart3, TrendingUp, Zap } from 'lucide-vue-next'
import { onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import gsap from 'gsap'
import { TextPlugin } from 'gsap/TextPlugin'

import { ApiError, prefetchDashboard } from '@/lib/api'
import { useAuthStore } from '@/stores/auth'

gsap.registerPlugin(TextPlugin)

const auth = useAuthStore()
const taglineRef = ref<HTMLElement>()
const subtitleRef = ref<HTMLElement>()

onMounted(() => {
  const tl = gsap.timeline()
  tl.from('.brand-logo', { opacity: 0, y: -20, duration: 0.5, ease: 'power2.out' })
  tl.to(taglineRef.value!, { duration: 1.4, text: 'See further.', ease: 'none' }, 0.3)
  tl.to(subtitleRef.value!, { duration: 1.2, text: 'Spend smarter.', ease: 'none' }, 1.0)
  tl.from('.feature-card', { opacity: 0, y: 30, stagger: 0.15, duration: 0.5, ease: 'power2.out' }, 1.8)
  tl.from('.login-panel', { opacity: 0, x: 30, duration: 0.6, ease: 'power2.out' }, 0.2)
})
const router = useRouter()
const route = useRoute()

const email = ref('')
const password = ref('')
const error = ref('')
const busy = ref(false)

async function submit() {
  error.value = ''
  busy.value = true
  try {
    await auth.login(email.value.trim(), password.value)
    prefetchDashboard()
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
</script>

<template>
  <div class="flex min-h-screen">
    <!-- Left: Brand panel -->
    <div class="hidden w-1/2 flex-col justify-between bg-ink p-12 lg:flex">
      <div>
        <div class="brand-logo flex items-center gap-3">
          <div class="flex size-9 items-center justify-center rounded-[8px] bg-white/15">
            <svg viewBox="0 0 32 32" fill="none" class="size-6" aria-hidden="true">
              <path d="M7 22 L12 14 L17 17 L25 8" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>
              <path d="M21 8 L25 8 L25 12" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>
            </svg>
          </div>
          <p class="text-[2rem] font-bold tracking-tight text-white">Vantage</p>
        </div>
        <p class="mt-1 text-sm text-white/50">Campaign intelligence platform</p>
      </div>

      <div class="space-y-10">
        <h2 class="max-w-md text-[2.75rem] font-semibold leading-[1.1] tracking-tight text-white">
          <span ref="taglineRef" class="block">&nbsp;</span>
          <span ref="subtitleRef" class="block">&nbsp;</span>
        </h2>
        <div class="grid grid-cols-3 gap-6">
          <div class="feature-card space-y-3">
            <div class="flex size-10 items-center justify-center rounded-[10px] bg-white/10">
              <BarChart3 :size="20" class="text-white/80" />
            </div>
            <p class="text-xs leading-relaxed text-white/60">
              Real-time dashboards across every campaign and channel.
            </p>
          </div>
          <div class="feature-card space-y-3">
            <div class="flex size-10 items-center justify-center rounded-[10px] bg-white/10">
              <TrendingUp :size="20" class="text-white/80" />
            </div>
            <p class="text-xs leading-relaxed text-white/60">
              Multi-touch attribution models for precise ROI measurement.
            </p>
          </div>
          <div class="feature-card space-y-3">
            <div class="flex size-10 items-center justify-center rounded-[10px] bg-white/10">
              <Zap :size="20" class="text-white/80" />
            </div>
            <p class="text-xs leading-relaxed text-white/60">
              AI-guided budget optimization across your portfolio.
            </p>
          </div>
        </div>
      </div>

      <p class="text-micro text-white/30">
        Multi-tenant ad platform · Synthetic demo data
      </p>
    </div>

    <!-- Right: Sign-in form -->
    <div class="login-panel flex flex-1 flex-col justify-center bg-surface px-6 py-10 lg:px-16">
      <div class="mx-auto w-full max-w-sm">
        <p class="text-xl font-bold tracking-tight lg:hidden">Vantage</p>
        <h1 class="mt-6 text-title font-semibold tracking-tight lg:mt-0">Sign in to your account</h1>
        <p class="mt-2 text-sm text-ink-secondary">
          Enter your credentials to access the dashboard.
        </p>

        <form class="mt-8 space-y-5" @submit.prevent="submit">
          <div>
            <label for="email" class="block text-micro font-medium text-ink-secondary">Email address</label>
            <input
              id="email"
              v-model="email"
              type="email"
              autocomplete="username"
              required
              class="mt-1.5 w-full rounded-[8px] border border-line bg-page px-3.5 py-2.5 text-sm placeholder:text-ink-tertiary focus:border-brand focus:bg-surface focus:outline-none"
              placeholder="you@company.test"
            />
          </div>
          <div>
            <label for="password" class="block text-micro font-medium text-ink-secondary">Password</label>
            <input
              id="password"
              v-model="password"
              type="password"
              autocomplete="current-password"
              required
              class="mt-1.5 w-full rounded-[8px] border border-line bg-page px-3.5 py-2.5 text-sm placeholder:text-ink-tertiary focus:border-brand focus:bg-surface focus:outline-none"
              placeholder="••••••••"
            />
          </div>

          <p v-if="error" role="alert" class="rounded-[8px] bg-red-50 px-3 py-2 text-sm text-danger">
            {{ error }}
          </p>

          <button
            type="submit"
            :disabled="busy"
            class="inline-flex w-full items-center justify-center gap-2 rounded-[8px] bg-brand px-4 py-2.5 text-sm font-medium text-white shadow-sm hover:bg-brand-hover disabled:opacity-60"
          >
            {{ busy ? 'Signing in…' : 'Sign in' }}
            <ArrowRight v-if="!busy" :size="16" aria-hidden="true" />
          </button>
        </form>

        <div class="mt-8 rounded-[8px] border border-line-subtle bg-page p-4">
          <p class="text-micro font-medium text-ink-secondary">Demo credentials</p>
          <div class="mt-2 space-y-1.5 text-micro text-ink-secondary">
            <p><span class="text-ink font-medium">Admin:</span> admin@alpha.test</p>
            <p><span class="text-ink font-medium">Manager:</span> manager@alpha.test</p>
            <p><span class="text-ink font-medium">Viewer:</span> viewer@alpha.test</p>
            <p class="pt-1 text-ink-tertiary">Password for all: Demo_Passw0rd!2026</p>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
