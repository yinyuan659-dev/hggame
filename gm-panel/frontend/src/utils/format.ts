import dayjs from 'dayjs'

export function formatDateTime(value: string | Date | null | undefined, fallback = '-'): string {
  if (!value) return fallback
  const d = dayjs(value)
  return d.isValid() ? d.format('YYYY-MM-DD HH:mm:ss') : fallback
}

export function formatDate(value: string | Date | null | undefined, fallback = '-'): string {
  if (!value) return fallback
  const d = dayjs(value)
  return d.isValid() ? d.format('YYYY-MM-DD') : fallback
}

export function formatNumber(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) return '-'
  return value.toLocaleString('zh-CN')
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || bytes < 0) return '-'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let index = 0
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index++
  }
  return `${value.toFixed(index === 0 ? 0 : 1)} ${units[index]}`
}

/** 秒 → “3天 4小时 5分” */
export function formatDuration(totalSeconds: number | null | undefined): string {
  if (totalSeconds === null || totalSeconds === undefined || totalSeconds < 0) return '-'
  const seconds = Math.floor(totalSeconds)
  const days = Math.floor(seconds / 86400)
  const hours = Math.floor((seconds % 86400) / 3600)
  const minutes = Math.floor((seconds % 3600) / 60)
  if (days > 0) return `${days}天 ${hours}小时 ${minutes}分`
  if (hours > 0) return `${hours}小时 ${minutes}分`
  if (minutes > 0) return `${minutes}分 ${seconds % 60}秒`
  return `${seconds}秒`
}

/** 万分比 → 百分比字符串，如 150 → “1.5%” */
export function formatRate(rate: number): string {
  return `${Number((rate / 100).toFixed(2))}%`
}

/** Date 或 null → ISO 字符串（带时区），用于提交给后端 */
export function toIso(value: Date | string | null | undefined): string | null {
  if (!value) return null
  const d = dayjs(value)
  return d.isValid() ? d.toISOString() : null
}

/** 把日志里的 JSON 字符串格式化成便于阅读的文本 */
export function prettyJson(text: string | null | undefined): string {
  if (!text) return ''
  try {
    return JSON.stringify(JSON.parse(text), null, 2)
  } catch {
    return text
  }
}
