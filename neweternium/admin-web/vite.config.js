import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// 打包产物直接输出到 server/admin_dist,由游戏服务器在 /admin 下提供
// 本地开发:npm run dev,接口代理到线上私服(ADMIN_API 可覆盖)
const API = process.env.ADMIN_API || 'https://gamemm.scddcx.com'

export default defineConfig({
  base: '/admin/',
  plugins: [vue()],
  build: { outDir: '../server/admin_dist', emptyOutDir: true },
  server: {
    proxy: {
      '/admin/api': { target: API, changeOrigin: true, secure: true }
    }
  }
})
