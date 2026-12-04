// 与后端 GmPanel.Api 的 DTO 一一对应。
// 注意：游戏侧 64 位 ID（UserUID / SUID / 角色UID / 道具UID 等）在接口里一律是字符串，
// 因为它们可能超出 JS 的安全整数范围（例如 721000000000000000 这样的号段）。

export type GmRole = 'SuperAdmin' | 'Admin' | 'Operator'

export interface Paged<T> {
  items: T[]
  total: number
}

export interface PageQuery {
  page: number
  pageSize: number
}

// ---------- 认证 / GM 账号 ----------
export interface GmUser {
  id: number
  username: string
  displayName: string
  role: GmRole
}

export interface LoginResult {
  token: string
  expiresAt: string
  user: GmUser
}

export interface GmAccountItem extends GmUser {
  isEnabled: boolean
  createdAt: string
  lastLoginAt: string | null
  lastLoginIp: string | null
}

// ---------- 多语言 ----------
export interface LocalizedText {
  koKR: string
  enUS: string
  jaJP: string
  zhCN: string
  zhTW: string
  idID: string
  viVN: string
  thTH: string
}

export type LangKey = keyof LocalizedText

// ---------- 仪表盘 ----------
export interface DashboardOverview {
  onlinePlayers: number
  /** Heartbeat：按游戏服上报的心跳统计；LastLogin：游戏服未上报心跳，按最近登录时间估算 */
  onlineSource: 'Heartbeat' | 'LastLogin'
  onlineWindowMinutes: number
  todayRegistrations: number
  totalRegistrations: number
  /** 今日登录过的玩家数（始终可用） */
  todayLoginPlayers: number
  /** 游戏服是否写入过登录日志；false 时 todayLogins / totalLogins 没有数据来源 */
  loginLogAvailable: boolean
  todayLogins: number
  totalLogins: number
  activeBans: number
  maintenanceActive: boolean
  serverTime: string
}

export interface ServerStatus {
  cpuUsagePercent: number | null
  cpuCores: number
  memoryTotalBytes: number
  memoryUsedBytes: number
  memoryUsagePercent: number | null
  processMemoryBytes: number
  uptimeSeconds: number
  startedAt: string
  machineName: string
  osDescription: string
  runtimeVersion: string
  environment: string
  databaseOk: boolean
  databaseLatencyMs: number | null
  serverTime: string
}

export interface TrendPoint {
  date: string
  registrations: number
  logins: number
  activePlayers: number
}

export interface OperationLogItem {
  id: number
  gmUsername: string
  module: string
  action: string
  targetType: string | null
  targetId: string | null
  summary: string
  detail: string | null
  ip: string | null
  createdAt: string
}

export interface GameLogItem {
  id: string
  userUid: string
  userName: string | null
  logType: string
  detail: string | null
  ip: string | null
  createdAt: string
}

// ---------- 玩家 ----------
export interface PlayerListItem {
  /** game_user 主键，后台以它标识玩家 */
  userUid: string
  suid: string
  accountUid: string
  name: string
  level: number
  gold: number
  /** 免费钻石 */
  diamond: number
  curStamina: number
  maxStamina: number
  createdAt: string
  lastLoginAt: string
  isOnline: boolean
  isBanned: boolean
}

export interface BanItem {
  id: number
  userUid: string
  accountUid: string
  playerName: string
  reason: string
  startAt: string
  endAt: string | null
  status: 'Active' | 'Expired' | 'Lifted'
  createdBy: string
  createdAt: string
  liftedBy: string | null
  liftedAt: string | null
  liftReason: string | null
}

export interface PlayerDetail extends PlayerListItem {
  serverUid: string
  guildUid: string
  exp: number
  /** 付费钻石，只读 */
  cash: number
  lang: number
  country: number
  /** EAppPlatformType */
  platform: number
  deviceId: string
  accountCreatedAt: string
  activeBan: BanItem | null
  characterCount: number
  itemCount: number
  stageCount: number
  gachaCount: number
  mailCount: number
}

export interface PlayerCharacterItem {
  characterUid: string
  tid: number
  /** 角色目录中对应的资源编号（PC####），目录里没有则为 null */
  code: string | null
  level: number
  exp: number
  qualityValue: number
  relationshipExp: number
  favorite: boolean
  costumeId: number
}

export type InventoryKind = 'ITEM' | 'EQUIPMENT' | 'MEMORYPIECE' | 'ARTIFACT' | 'PET'

export interface PlayerItemItem {
  itemUid: string
  tid: number
  kind: string
  amount: number
  level: number
  equipCharUid: string
  isLock: boolean
  /** null = 永久 */
  endAt: string | null
}

export interface PlayerStageItem {
  id: string
  stageTid: number
  /** TStageType 枚举值 */
  stageType: number
  clearRank: number
  playCnt: number
  clearCnt: number
  bestTurn: number
  updatedAt: string
}

export interface GachaLogItem {
  id: string
  userUid: string
  /** 仅全服抽卡记录接口返回 */
  userName: string | null
  gachaTid: number
  rewardTid: number
  rewardQuality: number
  pityCount: number
  createdAt: string
}

export interface PlayerMailItem {
  mailUid: string
  title: string
  message: string
  rewards: { itemTid: number; amount: number }[]
  isRead: boolean
  isDelete: boolean
  createdAt: string
  expireAt: string
}

export type CurrencyType = 'Gold' | 'Gem' | 'Stamina'

export interface CurrencyResult {
  type: CurrencyType
  before: number
  after: number
}

// ---------- 邮件 ----------
/** 邮件附件只支持货币与道具（写入游戏服的 RewardItem[]） */
export type AttachmentType = 'Gold' | 'Gem' | 'Stamina' | 'Item'

export interface MailAttachment {
  type: AttachmentType
  /** 道具 TID；货币类型固定为 0 */
  id: number
  amount: number
}

export type MailTargetType = 'All' | 'Players'

export interface GmMailItem {
  id: number
  targetType: MailTargetType
  targetUserUids: string[]
  title: string
  content: string
  attachments: MailAttachment[]
  expireAt: string
  sentCount: number
  createdBy: string
  createdAt: string
}

export interface SendMailRequest {
  targetType: MailTargetType
  userUids: string[]
  title: string
  content: string
  expireDays: number
  attachments: MailAttachment[]
}

export interface MailTemplateItem {
  id: number
  name: string
  title: string
  content: string
  attachments: MailAttachment[]
  expireDays: number
  createdBy: string
  updatedAt: string
}

export interface MailTemplateInput {
  name: string
  title: string
  content: string
  attachments: MailAttachment[]
  expireDays: number
}

// ---------- 游戏配置 ----------
export interface GameTableInfo {
  name: string
  columnCount: number
  isStringTable: boolean
  rowCount: number
}

export interface GameTableSchema {
  name: string
  columns: string[]
  rowCount: number
}

export interface GameTableRow {
  id: number
  rowKey: string
  data: Record<string, unknown>
}

export interface GameConstItem {
  key: string
  value1: number
  value2: number
  value3: number
  description: string
  updatedBy: string | null
  updatedAt: string | null
}

export interface CharacterCatalogItem {
  tid: number
  code: string
}

export type GachaCountType = 'ONCE' | 'TENTH'

export interface GachaRateItem {
  countType: GachaCountType
  rewardType: string
  qualityValue: number
  /** 万分比：10000 = 100% */
  rate: number
  /** 该品质内 UP 目标占比，万分比 */
  pickUpRate: number
}

export interface GachaBannerItem {
  gachaTid: number
  name: string
  gachaType: string
  useCurrencyType: string
  useItemTid: number
  useItemCount: number
  useDiamondCount: number
  pityGachaPoint: number
  maxGachaCount: number
  startAt: string | null
  endAt: string | null
  isEnabled: boolean
  sortOrder: number
  updatedAt: string
  rates: GachaRateItem[]
}

export type GachaBannerInput = Omit<GachaBannerItem, 'updatedAt'>

// ---------- 商店 ----------
export interface ShopProductItem {
  productId: number
  shopId: number
  name: string
  productType: string
  rewardId: number
  rewardCount: number
  priceItemId: number
  priceItemCount: number
  productCount: number
  isSoldOut: boolean
  isDiscount: boolean
  discountRate: number
  startDate: string | null
  endDate: string | null
  isBonus: boolean
  bonusAmount: number
  displayOrder: number
  enablePurchase: boolean
  updatedAt: string
}

export type ShopProductInput = Omit<ShopProductItem, 'updatedAt'>

// ---------- 公告 / 维护 ----------
export type AnnouncementType = 'Notice' | 'Event' | 'Update'

export interface AnnouncementItem {
  id: number
  type: AnnouncementType
  title: LocalizedText
  content: LocalizedText
  startAt: string
  endAt: string | null
  isPublished: boolean
  priority: number
  createdBy: string
  createdAt: string
  updatedAt: string
}

export interface AnnouncementInput {
  type: AnnouncementType
  title: LocalizedText
  content: LocalizedText
  startAt: string
  endAt: string | null
  isPublished: boolean
  priority: number
}

export interface MaintenanceConfig {
  enabled: boolean
  startAt: string | null
  endAt: string | null
  message: LocalizedText
  /** EMaintenanceActionType: 0 NONE / 1 TITLE_INTRO / 2 LOBBY / 3 GAME_EXIT */
  actionType: number
}

export interface MaintenanceState extends MaintenanceConfig {
  /** 按当前服务器时间计算，维护是否正在生效 */
  isActive: boolean
  updatedBy: string | null
  updatedAt: string | null
}

// ---------- 日志 ----------
export interface LogMeta {
  modules: string[]
  gameLogTypes: string[]
}
