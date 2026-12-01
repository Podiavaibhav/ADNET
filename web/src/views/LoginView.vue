<script setup lang="ts">
import { ArrowRight, BarChart3, TrendingUp, Zap } from 'lucide-vue-next'
import { onMounted, ref } from 'vue'

import gsap from 'gsap'
import { TextPlugin } from 'gsap/TextPlugin'
gsap.registerPlugin(TextPlugin)

import { useRouter } from 'vue-router'

import { ApiError, prefetchDashboard } from '@/lib/api'
import { useAuthStore } from '@/stores/auth'
import MagicRings from '@/components/MagicRings.vue'

const auth = useAuthStore()
const router = useRouter()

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
    router.replace('/')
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
  <div class="relative min-h-screen w-full overflow-hidden bg-black">
    <!-- LAYER 1: Full-screen background ripple -->
    <div class="fixed inset-0 z-0 h-full w-full pointer-events-none">
      <MagicRings
        class="absolute inset-0"
        :color="'#A855F7'"
        :colorTwo="'#6366F1'"
        :ringCount="6"
        :motion="'pulse'"
        :speed="1"
        :glow="1"
        :lineThickness="2"
        :baseRadius="0.35"
        :theme="'dark'"
      />
    </div>

    <!-- LAYER 2: 2-Column Content Grid -->
    <div class="relative z-10 grid min-h-screen w-full grid-cols-1 lg:grid-cols-2">

      <!-- LEFT COLUMN: Branding & features -->
      <div class="flex flex-col justify-between p-8 pb-4 lg:p-16">
        <div class="brand-logo"></div>

        <div class="-mt-8 space-y-10">
          <p class="text-4xl font-extrabold uppercase tracking-widest text-white lg:hidden">Vantage</p>
          <h2 class="max-w-lg text-[2.5rem] font-extrabold leading-[1] tracking-[-0.03em] text-white lg:text-[4.5rem]" style="font-family: 'Space Grotesk Variable', sans-serif;">
            <span ref="taglineRef" class="block">&nbsp;</span>
            <span ref="subtitleRef" class="block">&nbsp;</span>
          </h2>
          <div class="hidden grid-cols-3 gap-6 lg:grid">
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

        <p class="hidden text-xs text-zinc-500 lg:block">
          Multi-tenant ad platform · Synthetic demo data
        </p>
      </div>

      <!-- RIGHT COLUMN: Centered Login Form -->
      <div class="login-panel flex items-center justify-center p-8 -mt-12 lg:mt-0 lg:p-16">
        <div class="w-full max-w-md space-y-6">
          <h1 class="login-title text-2xl font-semibold tracking-tight text-white">
            Sign in to your account
          </h1>
          <p class="text-zinc-400">
            Enter your credentials to access the dashboard.
          </p>

          <form class="space-y-5" @submit.prevent="submit">
            <div>
              <label for="email" class="block text-zinc-300 font-medium">
                Email address
              </label>
              <input
                id="email"
                v-model="email"
                type="email"
                autocomplete="username"
                required
                class="mt-1.5 w-full rounded-[8px] border border-white/10 bg-white/5 px-3.5 py-2.5 text-sm placeholder:text-zinc-500 focus:border-brand focus:bg-white/10 focus:outline-none"
                placeholder="you@company.test"
              />
            </div>
            <div>
              <label for="password" class="block text-zinc-300 font-medium">
                Password
              </label>
              <input
                id="password"
                v-model="password"
                type="password"
                autocomplete="current-password"
                required
                class="mt-1.5 w-full rounded-[8px] border border-white/10 bg-white/5 px-3.5 py-2.5 text-sm placeholder:text-zinc-500 focus:border-brand focus:outline-none"
                placeholder="••••••••"
              />
            </div>

            <p v-if="error" role="alert" class="mt-4 rounded-lg bg-white/10 border border-white/10 px-4 py-2 text-sm text-red-400">
              {{ error }}
            </p>

            <button
              type="submit"
              :disabled="busy"
              class="w-full inline-flex items-center justify-center gap-2 whitespace-nowrap rounded-[8px] bg-brand px-4 py-2.5 text-sm font-medium text-white shadow-sm hover:bg-brand-hover disabled:opacity-60"
            >
              {{ busy ? 'Signing in…' : 'Sign in' }}
              <ArrowRight v-if="!busy" :size="16" aria-hidden="true" />
            </button>
          </form>

          <p class="mt-4 text-zinc-400">
            Demo credentials
          </p>
          <div class="mt-2 text-zinc-500 text-xs">
            <p><span class="text-white font-medium">Admin:</span> admin@alpha.test</p>
            <p><span class="text-white font-medium">Manager:</span> manager@alpha.test</p>
            <p><span class="text-white font-medium">Viewer:</span> viewer@alpha.test</p>
            <p class="pt-1 text-zinc-400">Password for all: Demo_Passw0rd!2026</p>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>