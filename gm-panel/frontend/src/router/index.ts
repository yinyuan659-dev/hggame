import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import { useAuthStore } from '@/stores/auth'

declare module 'vue-router' {
  interface RouteMeta {
    title?: string
    /** Element Plus 图标组件名（已全局注册） */
    icon?: string
    /** 不在侧边菜单显示 */
    hidden?: boolean
    /** 无需登录 */
    public?: boolean
    /** 隐藏路由对应高亮的菜单路径 */
    activeMenu?: string
  }
}

/** 侧边菜单即由这些子路由生成 */
export const menuRoutes: RouteRecordRaw[] = [
  {
    path: 'dashboard',
    name: 'dashboard',
    component: () => import('@/views/Dashboard.vue'),
    meta: { title: '仪表盘', icon: 'Odometer' },
  },
  {
    path: 'players',
    name: 'players',
    component: () => import('@/views/Players.vue'),
    meta: { title: '玩家管理', icon: 'User' },
  },
  {
    path: 'players/:userUid',
    name: 'player-detail',
    component: () => import('@/views/PlayerDetail.vue'),
    props: true,
    meta: { title: '玩家详情', hidden: true, activeMenu: '/players' },
  },
  {
    path: 'bans',
    name: 'bans',
    component: () => import('@/views/BanList.vue'),
    meta: { title: '封号管理', icon: 'Lock' },
  },
  {
    path: 'mail',
    name: 'mail',
    component: () => import('@/views/Mail.vue'),
    meta: { title: '邮件系统', icon: 'Message' },
  },
  {
    path: 'shop',
    name: 'shop',
    component: () => import('@/views/Shop.vue'),
    meta: { title: '商店配置', icon: 'ShoppingCart' },
  },
  {
    path: 'gacha',
    name: 'gacha',
    component: () => import('@/views/Gacha.vue'),
    meta: { title: '抽卡配置', icon: 'MagicStick' },
  },
  {
    path: 'game-config',
    name: 'game-config',
    component: () => import('@/views/GameConfig.vue'),
    meta: { title: '游戏配置', icon: 'Grid' },
  },
  {
    path: 'announcement',
    name: 'announcement',
    component: () => import('@/views/Announcement.vue'),
    meta: { title: '公告与维护', icon: 'Bell' },
  },
  {
    path: 'logs',
    name: 'logs',
    component: () => import('@/views/Logs.vue'),
    meta: { title: '日志查询', icon: 'Document' },
  },
  {
    path: 'settings',
    name: 'settings',
    component: () => import('@/views/Settings.vue'),
    meta: { title: '系统设置', icon: 'Setting' },
  },
]

const routes: RouteRecordRaw[] = [
  {
    path: '/login',
    name: 'login',
    component: () => import('@/views/Login.vue'),
    meta: { title: '登录', public: true },
  },
  {
    path: '/',
    component: () => import('@/components/layout/AppLayout.vue'),
    redirect: '/dashboard',
    children: menuRoutes,
  },
  { path: '/:pathMatch(.*)*', redirect: '/dashboard' },
]

const router = createRouter({
  history: createWebHistory(),
  routes,
})

router.beforeEach(async (to) => {
  const auth = useAuthStore()

  if (to.meta.public) {
    // 已登录再访问登录页，直接回首页
    return to.name === 'login' && auth.isLoggedIn ? { path: '/dashboard' } : true
  }

  if (!auth.isLoggedIn) {
    return { name: 'login', query: to.fullPath === '/' ? {} : { redirect: to.fullPath } }
  }

  if (!auth.user) {
    try {
      await auth.loadUser()
    } catch {
      // token 无效或后端不可用：清理登录态回到登录页（错误提示已由 http 层给出）
      auth.logout()
      return { name: 'login', query: { redirect: to.fullPath } }
    }
  }
  return true
})

router.afterEach((to) => {
  document.title = to.meta.title ? `${to.meta.title} - GM 管理后台` : 'GM 管理后台'
})

export default router
