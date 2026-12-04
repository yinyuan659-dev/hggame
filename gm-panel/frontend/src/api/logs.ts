import { get } from './http'
import type { GachaLogItem, GameLogItem, LogMeta, OperationLogItem, PageQuery, Paged } from './types'

export interface OperationLogQuery extends PageQuery {
  module?: string
  gmUsername?: string
  keyword?: string
  from?: string
  to?: string
}

export interface GameLogQuery extends PageQuery {
  userUid?: string
  logType?: string
  from?: string
  to?: string
}

export interface GachaLogQuery extends PageQuery {
  userUid?: string
  gachaTid?: number
  from?: string
  to?: string
}

export function listOperationLogs(query: OperationLogQuery) {
  return get<Paged<OperationLogItem>>('/logs/operations', query)
}

/** 游戏行为日志（由游戏服写入 game_log 表） */
export function listGameLogs(query: GameLogQuery) {
  return get<Paged<GameLogItem>>('/logs/game', query)
}

/** 全服抽卡记录（游戏服的 gacha_history 表） */
export function listGachaLogs(query: GachaLogQuery) {
  return get<Paged<GachaLogItem>>('/logs/gacha', query)
}

export function fetchLogMeta() {
  return get<LogMeta>('/logs/meta')
}
