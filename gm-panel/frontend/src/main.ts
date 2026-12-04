import { createApp } from 'vue'
import { createPinia } from 'pinia'
import ElementPlus from 'element-plus'
import * as ElementPlusIcons from '@element-plus/icons-vue'
import 'element-plus/dist/index.css'
import 'element-plus/theme-chalk/dark/css-vars.css'
import 'dayjs/locale/zh-cn'
import dayjs from 'dayjs'

import App from './App.vue'
import router from './router'
import { setUnauthorizedHandler } from './api/http'
import { useAppStore } from './stores/app'
import { handleUnauthorized } from './utils/session'
import './styles/main.css'

dayjs.locale('zh-cn')

const app = createApp(App)
const pinia = createPinia()

app.use(pinia)
app.use(router)
app.use(ElementPlus)

for (const [name, component] of Object.entries(ElementPlusIcons)) {
  app.component(name, component)
}

useAppStore(pinia).init()
setUnauthorizedHandler(handleUnauthorized)

app.mount('#app')
