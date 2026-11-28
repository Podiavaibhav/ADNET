import { defineStore } from 'pinia'
import { ref } from 'vue'

/** Shell-level UI state: the navigation drawer below the lg breakpoint. */
export const useUiStore = defineStore('ui', () => {
  const sidebarOpen = ref(false)

  function openSidebar() {
    sidebarOpen.value = true
  }

  function closeSidebar() {
    sidebarOpen.value = false
  }

  function toggleSidebar() {
    sidebarOpen.value = !sidebarOpen.value
  }

  return { sidebarOpen, openSidebar, closeSidebar, toggleSidebar }
})
