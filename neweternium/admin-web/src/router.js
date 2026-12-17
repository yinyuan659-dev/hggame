import { createRouter, createWebHistory } from 'vue-router'
import Layout from './layout/Layout.vue'

// meta.title 用于面包屑与页面标题;meta.group 为左侧一级菜单名
const routes = [
  { path: '/login', name: 'login', component: () => import('./views/Login.vue'), meta: { title: '登录' } },
  {
    path: '/',
    component: Layout,
    redirect: '/players/profiles',
    children: [
      { path: 'players/profiles', name: 'profiles', component: () => import('./views/Profiles.vue'), meta: { group: '玩家管理', title: '存档列表' } },
      { path: 'players/profiles/:uuid', name: 'profile', component: () => import('./views/ProfileDetail.vue'), meta: { group: '玩家管理', title: '存档详情', parent: 'profiles' } },
      { path: 'players/accounts', name: 'accounts', component: () => import('./views/Accounts.vue'), meta: { group: '玩家管理', title: '账号列表' } },
      { path: 'gm/grant', name: 'grant', component: () => import('./views/Grant.vue'), meta: { group: 'GM 运营', title: '宝石发放' } },
      { path: 'gm/audit', name: 'audit', component: () => import('./views/Audit.vue'), meta: { group: 'GM 运营', title: '发放记录' } }
    ]
  },
  { path: '/:pathMatch(.*)*', redirect: '/' }
]

const router = createRouter({ history: createWebHistory('/admin/'), routes })
router.afterEach((to) => { document.title = (to.meta.title ? to.meta.title + ' - ' : '') + 'Eternium Admin' })
export default router
