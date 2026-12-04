import { get, post } from './http'
import type {
  CurrencyResult,
  CurrencyType,
  GachaLogItem,
  PageQuery,
  Paged,
  PlayerCharacterItem,
  PlayerDetail,
  PlayerItemItem,
  PlayerListItem,
  PlayerMailItem,
  PlayerStageItem,
} from './types'

export interface PlayerQuery extends PageQuery {
  keyword?: string
  /** '' 全部 / online 在线 / banned 封禁中 */
  status?: string
  /** userUid / level / gold / diamond / createdAt / lastLoginAt */
  sortBy?: string
  sortOrder?: 'asc' | 'desc'
}

export function listPlayers(query: PlayerQuery) {
  return get<Paged<PlayerListItem>>('/players', query)
}

export function fetchPlayer(userUid: string) {
  return get<PlayerDetail>(`/players/${userUid}`)
}

export function listPlayerCharacters(userUid: string) {
  return get<PlayerCharacterItem[]>(`/players/${userUid}/characters`)
}

export function listPlayerItems(userUid: string, query: PageQuery & { kind?: string; tid?: number }) {
  return get<Paged<PlayerItemItem>>(`/players/${userUid}/items`, query)
}

export function listPlayerStages(userUid: string, query: PageQuery & { stageType?: number }) {
  return get<Paged<PlayerStageItem>>(`/players/${userUid}/stages`, query)
}

export function listPlayerGachaLogs(userUid: string, query: PageQuery) {
  return get<Paged<GachaLogItem>>(`/players/${userUid}/gacha-logs`, query)
}

export function listPlayerMails(userUid: string, query: PageQuery) {
  return get<Paged<PlayerMailItem>>(`/players/${userUid}/mails`, query)
}

/** amount 为变动量：正数增加，负数扣除 */
export function modifyCurrency(userUid: string, data: { type: CurrencyType; amount: number; reason: string }) {
  return post<CurrencyResult>(`/players/${userUid}/currency`, data)
}

export function setPlayerLevel(userUid: string, data: { level: number; reason: string }) {
  return post<void>(`/players/${userUid}/level`, data)
}

export function addPlayerCharacter(userUid: string, data: { tid: number; level: number; reason: string }) {
  return post<PlayerCharacterItem>(`/players/${userUid}/characters`, data)
}

export function addPlayerItem(userUid: string, data: { tid: number; amount: number; reason: string }) {
  return post<PlayerItemItem>(`/players/${userUid}/items`, data)
}
