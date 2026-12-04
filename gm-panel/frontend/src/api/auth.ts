import { del, get, post, put, type RequestOptions } from './http'
import type { GmAccountItem, GmRole, GmUser, LoginResult } from './types'

export function login(username: string, password: string, options?: RequestOptions) {
  return post<LoginResult>('/auth/login', { username, password }, options)
}

export function fetchMe() {
  return get<GmUser>('/auth/me')
}

export function changePassword(oldPassword: string, newPassword: string) {
  return post<void>('/auth/change-password', { oldPassword, newPassword })
}

export function listAccounts() {
  return get<GmAccountItem[]>('/auth/accounts')
}

export function createAccount(data: { username: string; password: string; displayName: string; role: GmRole }) {
  return post<GmAccountItem>('/auth/accounts', data)
}

export function updateAccount(id: number, data: { displayName: string; role: GmRole; isEnabled: boolean }) {
  return put<GmAccountItem>(`/auth/accounts/${id}`, data)
}

export function resetAccountPassword(id: number, newPassword: string) {
  return post<void>(`/auth/accounts/${id}/reset-password`, { newPassword })
}

export function deleteAccount(id: number) {
  return del<void>(`/auth/accounts/${id}`)
}
