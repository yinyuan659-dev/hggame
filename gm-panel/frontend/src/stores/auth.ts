import { computed, ref } from 'vue'
import { defineStore } from 'pinia'
import * as authApi from '@/api/auth'
import type { GmUser } from '@/api/types'
import { clearToken, getToken, setToken } from '@/utils/token'

export const useAuthStore = defineStore('auth', () => {
  const token = ref<string | null>(getToken())
  const user = ref<GmUser | null>(null)

  const isLoggedIn = computed(() => !!token.value)
  const role = computed(() => user.value?.role ?? null)
  /** SuperAdmin / Admin 可执行写操作；Operator 只读 */
  const canWrite = computed(() => role.value === 'SuperAdmin' || role.value === 'Admin')
  const isSuperAdmin = computed(() => role.value === 'SuperAdmin')

  /** 登录失败时抛出 ApiError，由登录页在表单内展示（不弹全局消息） */
  async function login(username: string, password: string): Promise<void> {
    const result = await authApi.login(username, password, { silent: true })
    token.value = result.token
    user.value = result.user
    setToken(result.token)
  }

  async function loadUser(): Promise<void> {
    user.value = await authApi.fetchMe()
  }

  function logout(): void {
    token.value = null
    user.value = null
    clearToken()
  }

  return { token, user, isLoggedIn, role, canWrite, isSuperAdmin, login, loadUser, logout }
})
