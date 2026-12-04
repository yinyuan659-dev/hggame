import axios, { AxiosError, type AxiosRequestConfig } from 'axios'
import { ElMessage } from 'element-plus'
import { getToken } from '@/utils/token'

export class ApiError extends Error {
  status?: number

  constructor(message: string, status?: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

export interface RequestOptions {
  /** 为 true 时不自动弹出错误提示（由调用方自行处理，例如后台轮询） */
  silent?: boolean
}

interface InternalOptions extends AxiosRequestConfig {
  silent?: boolean
}

const http = axios.create({
  baseURL: import.meta.env.VITE_API_BASE || '/api',
  timeout: 60_000,
})

let unauthorizedHandler: (() => void) | null = null

/** 由 main.ts 注册：登录态失效（401）时的处理，避免 http 层直接依赖路由/状态库造成循环引用 */
export function setUnauthorizedHandler(handler: () => void): void {
  unauthorizedHandler = handler
}

http.interceptors.request.use((config) => {
  const token = getToken()
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

function defaultMessage(status: number): string {
  switch (status) {
    case 400:
      return '请求参数有误'
    case 401:
      return '登录已失效，请重新登录'
    case 403:
      return '没有权限执行该操作'
    case 404:
      return '请求的资源不存在'
    case 409:
      return '数据冲突，请刷新后重试'
    case 413:
      return '提交的数据过大'
    default:
      return status >= 500 ? '服务器内部错误' : `请求失败（${status}）`
  }
}

http.interceptors.response.use(
  (response) => response,
  (error: AxiosError<{ message?: string }>) => {
    const status = error.response?.status
    const config = error.config as InternalOptions | undefined
    const isLogin = config?.url?.endsWith('/auth/login') ?? false

    let message: string
    if (status) {
      const serverMessage = error.response?.data?.message
      message = typeof serverMessage === 'string' && serverMessage ? serverMessage : defaultMessage(status)
    } else if (error.code === 'ECONNABORTED') {
      message = '请求超时，请稍后重试'
    } else {
      message = '网络异常，无法连接服务器'
    }

    if (status === 401 && !isLogin) {
      unauthorizedHandler?.()
    }
    if (!config?.silent) {
      ElMessage({ type: 'error', message, grouping: true })
    }
    return Promise.reject(new ApiError(message, status))
  },
)

export async function get<T>(url: string, params?: object, options?: RequestOptions): Promise<T> {
  const config: InternalOptions = { params, silent: options?.silent }
  return (await http.get<T>(url, config)).data
}

export async function post<T>(url: string, data?: unknown, options?: RequestOptions): Promise<T> {
  const config: InternalOptions = { silent: options?.silent }
  return (await http.post<T>(url, data, config)).data
}

export async function put<T>(url: string, data?: unknown, options?: RequestOptions): Promise<T> {
  const config: InternalOptions = { silent: options?.silent }
  return (await http.put<T>(url, data, config)).data
}

export async function del<T>(url: string, options?: RequestOptions): Promise<T> {
  const config: InternalOptions = { silent: options?.silent }
  return (await http.delete<T>(url, config)).data
}

export default http
