import { ref } from 'vue'
import { defineStore } from 'pinia'

const COLLAPSE_KEY = 'gm_panel_sidebar_collapsed'
const MOBILE_QUERY = '(max-width: 768px)'

export const useAppStore = defineStore('app', () => {
  /** 桌面端：侧边栏是否折叠为图标栏 */
  const collapsed = ref(localStorage.getItem(COLLAPSE_KEY) === '1')
  /** 窄屏：侧边栏改为抽屉 */
  const isMobile = ref(false)
  const drawerOpen = ref(false)

  let initialized = false

  function init(): void {
    if (initialized) return
    initialized = true
    const media = window.matchMedia(MOBILE_QUERY)
    isMobile.value = media.matches
    media.addEventListener('change', (event) => {
      isMobile.value = event.matches
      if (!event.matches) drawerOpen.value = false
    })
  }

  function toggleSidebar(): void {
    if (isMobile.value) {
      drawerOpen.value = !drawerOpen.value
      return
    }
    collapsed.value = !collapsed.value
    localStorage.setItem(COLLAPSE_KEY, collapsed.value ? '1' : '0')
  }

  return { collapsed, isMobile, drawerOpen, init, toggleSidebar }
})
