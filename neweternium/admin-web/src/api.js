// 所有接口都在 /admin/api 下;登录态是服务器下发的 httponly cookie,前端不保存密码/token
import router from './router'
import { qs } from './usePaged'

async function request(method, path, body) {
  const res = await fetch('/admin/api' + path, {
    method,
    credentials: 'same-origin',
    headers: body ? { 'Content-Type': 'application/json' } : {},
    body: body ? JSON.stringify(body) : undefined
  })
  let data = {}
  try { data = await res.json() } catch (e) { data = { ok: false, msg: 'HTTP ' + res.status } }
  if (res.status === 401 && path !== '/login') {
    router.replace({ name: 'login', query: { redirect: router.currentRoute.value.fullPath } })
  }
  if (!res.ok && data.ok === undefined) data.ok = false
  return data
}

export const api = {
  login: (password) => request('POST', '/login', { password }),
  logout: () => request('POST', '/logout'),
  me: () => request('GET', '/me'),
  profiles: (q) => request('GET', '/profiles?' + qs(q)),
  profile: (uuid) => request('GET', '/profile?uuid=' + encodeURIComponent(uuid)),
  profileRaw: (uuid) => request('GET', '/profile/raw?uuid=' + encodeURIComponent(uuid)),
  accounts: (q) => request('GET', '/accounts?' + qs(q)),
  resolve: (who) => request('GET', '/resolve?who=' + encodeURIComponent(who)),
  grant: (body) => request('POST', '/grant', body),
  mail: (body) => request('POST', '/mail', body),
  audit: (q) => request('GET', '/audit?' + qs(q))
}

export const fmtTime = (t) => (t ? new Date(t * 1000).toLocaleString('zh-CN', { hour12: false }) : '-')
