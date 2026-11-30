import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

import { api, clearApiCache, prefetchDashboard, refreshSession, setAccessToken } from '@/lib/api'
import type { LoginResponse, Role, UserSummary } from '@/types'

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
  }

  function clear() {
    setAccessToken(null)
    clearApiCache()
    user.value = null
  }

  async function login(email: string, password: string) {
    const response = await api.post<LoginResponse>('/auth/login', { email, password })
    apply(response)
  }

  async function restore() {
    if (ready.value) return
    try {
      const response = await refreshSession()
      if (response) {
        apply(response)
        prefetchDashboard()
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
