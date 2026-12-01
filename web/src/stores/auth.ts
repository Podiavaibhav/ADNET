import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

import {
  api, clearApiCache, getAccessToken, prefetchAll, refreshSession, setAccessToken,
} from '@/lib/api'
import type { LoginResponse, Role, UserSummary } from '@/types'

const DEMO = (import.meta.env.VITE_DEMO_MODE as unknown) === true
const USER_KEY = 'adpilot_user'

export const useAuthStore = defineStore('auth', () => {
  const user = ref<UserSummary | null>(null)
  const ready = ref(false)

  const isAdmin = computed(() => user.value?.role === 'AgencyAdmin')
  const canWriteCampaigns = computed(
    () => user.value?.role === 'AgencyAdmin' || user.value?.role === 'CampaignManager',
  )
  const isViewer = computed(() => user.value?.role === 'AdvertiserViewer')

  function apply(response: LoginResponse) {
    setAccessToken(response.accessToken)
    user.value = response.user
    if (DEMO) {
      try { localStorage.setItem(USER_KEY, JSON.stringify(response.user)) } catch {}
    }
  }

  function clear() {
    setAccessToken(null)
    clearApiCache()
    user.value = null
    if (DEMO) localStorage.removeItem(USER_KEY)
  }

  async function login(email: string, password: string) {
    const response = await api.post<LoginResponse>('/auth/login', { email, password })
    apply(response)
    prefetchAll(response.user.advertiserId ?? undefined)
  }

  async function restore() {
    if (ready.value) return
    try {
      if (DEMO && getAccessToken()) {
        try {
          const cached = localStorage.getItem(USER_KEY)
          if (cached) {
            user.value = JSON.parse(cached) as UserSummary
            ready.value = true
            prefetchAll()
            refreshSession().then((r) => { if (r) apply(r); else clear() }).catch(() => clear())
            return
          }
        } catch {}
      }
      const response = await refreshSession()
      if (response) {
        apply(response)
        prefetchAll()
      }
    } finally {
      ready.value = true
    }
  }

  async function logout() {
    try {
      await api.post('/auth/logout')
    } catch {
      // Clearing local state is what matters; the cookie is short lived anyway.
    } finally {
      clear()
    }
  }

  function hasRole(...roles: Role[]) {
    return user.value !== null && roles.includes(user.value.role)
  }

  return {
    user,
    ready,
    isAdmin,
    canWriteCampaigns,
    isViewer,
    login,
    restore,
    logout,
    clear,
    hasRole,
  }
})
