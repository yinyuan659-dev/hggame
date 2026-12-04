/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** API 基础路径，默认 /api（同源部署或走 Vite 代理） */
  readonly VITE_API_BASE?: string
  /** 仅开发时使用：/api 代理目标，默认 http://127.0.0.1:5080 */
  readonly VITE_API_PROXY?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}

declare module '*.vue' {
  import type { DefineComponent } from 'vue'
  const component: DefineComponent<object, object, unknown>
  export default component
}
