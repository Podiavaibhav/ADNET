import { defineStore } from 'pinia'
import { ref } from 'vue'

/** Shell-level UI state: navigation drawer and the assistant panel. */
export const useUiStore = defineStore('ui', () => {
  const sidebarOpen = ref(false)
  const assistantOpen = ref(false)
  const toast = ref<{ message: string; tone: 'ok' | 'danger' } | null>(null)
  const notifications = ref<{ id: string; message: string; tone: 'warn' | 'info' }[]>([])
  const notificationOpen = ref(false)
  const searchOpen = ref(false)
  const filtersOpen = ref(false)
  let toastTimer: ReturnType<typeof setTimeout> | null = null

  function openSidebar() {
    sidebarOpen.value = true
  }

  function closeSidebar() {
    sidebarOpen.value = false
  }

  function toggleSidebar() {
    sidebarOpen.value = !sidebarOpen.value
  }

  function openAssistant() {
    assistantOpen.value = true
  }

  function closeAssistant() {
    assistantOpen.value = false
  }

  function notify(message: string, tone: 'ok' | 'danger' = 'ok') {
    toast.value = { message, tone }
    if (toastTimer) clearTimeout(toastTimer)
    toastTimer = setTimeout(() => {
      toast.value = null
    }, 4000)
  }

  function setNotification(id: string, message: string, tone: 'warn' | 'info' = 'info') {
    const idx = notifications.value.findIndex((n) => n.id === id)
    if (idx >= 0) notifications.value[idx] = { id, message, tone }
    else notifications.value.push({ id, message, tone })
  }

  function clearNotification(id: string) {
    notifications.value = notifications.value.filter((n) => n.id !== id)
  }

  return {
    sidebarOpen,
    assistantOpen,
    toast,
    notifications,
    notificationOpen,
    searchOpen,
    filtersOpen,
    openSidebar,
    closeSidebar,
    toggleSidebar,
    openAssistant,
    closeAssistant,
    notify,
    setNotification,
    clearNotification,
  }
})
