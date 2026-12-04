import { get, post } from './http'
import type { BanItem, PageQuery, Paged } from './types'

export interface BanQuery extends PageQuery {
  keyword?: string
  /** '' 全部 / Active 封禁中 / Expired 已到期 / Lifted 已解封 */
  status?: string
}

export function listBans(query: BanQuery) {
  return get<Paged<BanItem>>('/bans', query)
}

export function listPlayerBans(userUid: string) {
  return get<BanItem[]>(`/bans/player/${userUid}`)
}

/** endAt 为 null 表示永久封禁 */
export function banPlayer(data: { userUid: string; endAt: string | null; reason: string }) {
  return post<BanItem>('/bans', data)
}

export function unbanPlayer(id: number, reason: string) {
  return post<BanItem>(`/bans/${id}/unban`, { reason })
}
