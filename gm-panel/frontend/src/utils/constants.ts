import type { AnnouncementType, AttachmentType, GmRole, InventoryKind, LangKey, LocalizedText } from '@/api/types'

/** 游戏支持的 8 种语言（与 MaintenanceMessage 的 KoKR/EnUS/JaJP/ZhCN/ZhTW/IdID/ViVN/ThTH 对应） */
export const LANGS: { key: LangKey; label: string }[] = [
  { key: 'zhCN', label: '简体中文' },
  { key: 'zhTW', label: '繁體中文' },
  { key: 'enUS', label: 'English' },
  { key: 'jaJP', label: '日本語' },
  { key: 'koKR', label: '한국어' },
  { key: 'thTH', label: 'ไทย' },
  { key: 'viVN', label: 'Tiếng Việt' },
  { key: 'idID', label: 'Bahasa Indonesia' },
]

export function emptyLocalized(): LocalizedText {
  return { koKR: '', enUS: '', jaJP: '', zhCN: '', zhTW: '', idID: '', viVN: '', thTH: '' }
}

/** 取一段多语言文本用于列表展示：优先简体中文，其次英文，再取任意已填写的语言 */
export function pickLocalized(text: LocalizedText | null | undefined): string {
  if (!text) return ''
  if (text.zhCN) return text.zhCN
  if (text.enUS) return text.enUS
  for (const lang of LANGS) {
    if (text[lang.key]) return text[lang.key]
  }
  return ''
}

export function filledLangCount(text: LocalizedText): number {
  return LANGS.filter((l) => text[l.key]?.trim()).length
}

export const ROLE_LABELS: Record<GmRole, string> = {
  SuperAdmin: '超级管理员',
  Admin: '管理员',
  Operator: '运营（只读）',
}

export const ROLE_TAG_TYPES: Record<GmRole, 'danger' | 'warning' | 'info'> = {
  SuperAdmin: 'danger',
  Admin: 'warning',
  Operator: 'info',
}

export const MODULE_LABELS: Record<string, string> = {
  Auth: '账号认证',
  Player: '玩家管理',
  Ban: '封号管理',
  Mail: '邮件系统',
  GameConfig: '游戏配置',
  Gacha: '抽卡配置',
  Shop: '商店配置',
  Announcement: '公告管理',
  Maintenance: '维护模式',
  System: '系统设置',
}

export function moduleLabel(module: string): string {
  return MODULE_LABELS[module] ?? module
}

export const GAME_LOG_TYPE_LABELS: Record<string, string> = {
  REGISTER: '注册',
  LOGIN: '登录',
  LOGOUT: '登出',
  GACHA: '抽卡',
  SHOP: '商店交易',
  STAGE: '关卡',
  ITEM: '道具变动',
  CURRENCY: '货币变动',
  MAIL: '邮件领取',
  CHARACTER: '角色变动',
  GUILD: '公会',
}

export function gameLogTypeLabel(type: string): string {
  return GAME_LOG_TYPE_LABELS[type] ?? type
}

/** 邮件附件类型：货币不需要 ID，道具需要填道具 TID */
export const ATTACHMENT_TYPES: { value: AttachmentType; label: string; needId: boolean }[] = [
  { value: 'Gold', label: '金币', needId: false },
  { value: 'Gem', label: '钻石', needId: false },
  { value: 'Stamina', label: '体力', needId: false },
  { value: 'Item', label: '道具', needId: true },
]

export function attachmentLabel(type: string): string {
  return ATTACHMENT_TYPES.find((t) => t.value === type)?.label ?? type
}

export const ANNOUNCEMENT_TYPES: { value: AnnouncementType; label: string; tag: 'primary' | 'success' | 'warning' }[] = [
  { value: 'Notice', label: '公告', tag: 'primary' },
  { value: 'Event', label: '活动', tag: 'success' },
  { value: 'Update', label: '更新', tag: 'warning' },
]

/** EMaintenanceActionType */
export const MAINTENANCE_ACTIONS: { value: number; label: string }[] = [
  { value: 0, label: '无动作（仅提示）' },
  { value: 1, label: '返回标题界面' },
  { value: 2, label: '返回大厅' },
  { value: 3, label: '退出游戏' },
]

/** TGachaType */
export const GACHA_TYPES: { value: string; label: string }[] = [
  { value: 'NORMAL', label: '普通池' },
  { value: 'PICKUP', label: 'UP 池' },
  { value: 'STEP', label: '阶梯池' },
  { value: 'ALWAYS', label: '常驻池' },
  { value: 'ROTATION', label: '轮换池' },
]

/** TGachaUseCurrencyType（CASHDIAMOND 属付费钻石，后台不提供） */
export const GACHA_CURRENCY_TYPES: { value: string; label: string }[] = [
  { value: 'ITEM', label: '道具（抽卡券）' },
  { value: 'ALL', label: '钻石或道具' },
]

/** TGachaRewardType */
export const GACHA_REWARD_TYPES: { value: string; label: string }[] = [
  { value: 'CHARACTER', label: '角色' },
  { value: 'MEMORYPIECE', label: '记忆碎片' },
]

/** TProductType 中与游戏内货币兑换相关的类型（现金/网页商店/广告类不在后台范围内） */
export const PRODUCT_TYPES: { value: string; label: string }[] = [
  { value: 'ITEM', label: '道具' },
  { value: 'REWARD', label: '奖励组' },
  { value: 'CHARACTERCOSTUME', label: '角色时装' },
]

export function optionLabel(options: { value: string; label: string }[], value: string): string {
  return options.find((o) => o.value === value)?.label ?? value
}

/** TStageType：枚举值按客户端元数据顺序（NONE = 0，其后从 1 递增），与游戏服生成的枚举一致 */
export const STAGE_TYPES: { value: number; label: string }[] = [
  { value: 1, label: '冒险' },
  { value: 2, label: '成长' },
  { value: 3, label: 'Boss 战' },
  { value: 4, label: '技能强化' },
  { value: 5, label: '主线剧情' },
  { value: 6, label: '支线剧情' },
  { value: 7, label: '角色剧情' },
  { value: 8, label: '道具剧情' },
  { value: 9, label: '降临' },
  { value: 10, label: '训练' },
  { value: 11, label: '角色战' },
  { value: 12, label: '召唤兽战' },
  { value: 13, label: '多队战' },
  { value: 14, label: '剧情活动' },
  { value: 15, label: '公会战' },
  { value: 16, label: '角色体验' },
  { value: 17, label: '战斗测试' },
  { value: 18, label: '遗迹' },
  { value: 19, label: '无尽模式' },
]

export function stageTypeLabel(type: number): string {
  return STAGE_TYPES.find((t) => t.value === type)?.label ?? `类型 ${type}`
}

/** 背包条目大类（游戏服 inventory.Kind） */
export const INVENTORY_KINDS: { value: InventoryKind; label: string }[] = [
  { value: 'ITEM', label: '道具' },
  { value: 'EQUIPMENT', label: '装备' },
  { value: 'MEMORYPIECE', label: '记忆碎片' },
  { value: 'ARTIFACT', label: '神器' },
  { value: 'PET', label: '召唤兽' },
]

export function inventoryKindLabel(kind: string): string {
  return INVENTORY_KINDS.find((k) => k.value === kind)?.label ?? kind
}

/** EAppPlatformType */
export const PLATFORM_LABELS: Record<number, string> = {
  1: 'Apple',
  2: 'Google',
  3: 'Apple (Test)',
  4: 'PC Windows',
}

export function platformLabel(platform: number): string {
  return PLATFORM_LABELS[platform] ?? `未知(${platform})`
}

export const PAGE_SIZES = [20, 50, 100]
