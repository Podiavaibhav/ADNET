import { defineStore } from 'pinia'
import { ref } from 'vue'

/** Shell-level UI state: navigation drawer and the assistant panel. */
export const useUiStore = defineStore('ui', () => {
  const sidebarOpen = ref(false)
  const assistantOpen = ref(false)
  const toast = ref<{ message: string; tone: 'ok' | 'danger' } | null>(null)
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

  return {
    sidebarOpen,
    assistantOpen,
    toast,
    openSidebar,
    closeSidebar,
    toggleSidebar,
    openAssistant,
    closeAssistant,
    notify,
  }
})
