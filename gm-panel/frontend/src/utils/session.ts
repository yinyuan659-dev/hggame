import router from '@/router'
import { useAuthStore } from '@/stores/auth'

/**
 * 任意接口返回 401（token 过期、账号被禁用、改过密码或角色）时的统一处理：
 * 清理登录态并回到登录页，登录后再跳回原页面。
 * 同一时刻多个请求一起 401 时只处理第一次。
 */
export function handleUnauthorized(): void {
  const auth = useAuthStore()
  if (!auth.isLoggedIn) return

  auth.logout()
  const current = router.currentRoute.value
  if (current.name !== 'login') {
    void router.replace({ name: 'login', query: { redirect: current.fullPath } })
  }
}
