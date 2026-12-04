import { get, type RequestOptions } from './http'
import type { DashboardOverview, OperationLogItem, ServerStatus, TrendPoint } from './types'

export function fetchOverview(options?: RequestOptions) {
  return get<DashboardOverview>('/dashboard/overview', undefined, options)
}

export function fetchServerStatus(options?: RequestOptions) {
  return get<ServerStatus>('/dashboard/server-status', undefined, options)
}

export function fetchTrend(days: number, options?: RequestOptions) {
  return get<TrendPoint[]>('/dashboard/trend', { days }, options)
}

export function fetchRecentLogs(count = 10, options?: RequestOptions) {
  return get<OperationLogItem[]>('/dashboard/recent-logs', { count }, options)
}
