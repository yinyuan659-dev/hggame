import { del, get, post, put } from './http'
import type {
  CharacterCatalogItem,
  GachaBannerInput,
  GachaBannerItem,
  GameConstItem,
  GameTableInfo,
  GameTableRow,
  GameTableSchema,
  PageQuery,
  Paged,
} from './types'

// ----- 数值表 -----
export function listTables() {
  return get<GameTableInfo[]>('/game-config/tables')
}

export function fetchTable(name: string) {
  return get<GameTableSchema>(`/game-config/tables/${encodeURIComponent(name)}`)
}

export function listTableRows(name: string, query: PageQuery & { keyword?: string }) {
  return get<Paged<GameTableRow>>(`/game-config/tables/${encodeURIComponent(name)}/rows`, query)
}

/** 用 JSON 数组整表覆盖导入 */
export function importTableRows(name: string, rows: unknown[]) {
  return post<{ imported: number; constantsUpdated: number }>(
    `/game-config/tables/${encodeURIComponent(name)}/import`,
    rows,
  )
}

export function clearTableRows(name: string) {
  return del<void>(`/game-config/tables/${encodeURIComponent(name)}/rows`)
}

// ----- 游戏常量 -----
export function listConstants() {
  return get<GameConstItem[]>('/game-config/constants')
}

export function updateConstant(
  key: string,
  data: { value1: number; value2: number; value3: number; description: string },
) {
  return put<GameConstItem>(`/game-config/constants/${encodeURIComponent(key)}`, data)
}

// ----- 角色目录 -----
export function listCharacterCatalog() {
  return get<CharacterCatalogItem[]>('/game-config/characters')
}

// ----- 抽卡 -----
export function listGachaBanners() {
  return get<GachaBannerItem[]>('/game-config/gacha')
}

export function createGachaBanner(data: GachaBannerInput) {
  return post<GachaBannerItem>('/game-config/gacha', data)
}

export function updateGachaBanner(gachaTid: number, data: GachaBannerInput) {
  return put<GachaBannerItem>(`/game-config/gacha/${gachaTid}`, data)
}

export function deleteGachaBanner(gachaTid: number) {
  return del<void>(`/game-config/gacha/${gachaTid}`)
}
