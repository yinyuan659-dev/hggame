import { fileURLToPath, URL } from 'node:url'
import { defineConfig, loadEnv } from 'vite'
import vue from '@vitejs/plugin-vue'

// 开发时把 /api 代理到 GM 后端（默认 http://127.0.0.1:5080，与 backend/appsettings.json 的 Urls 一致），可用 VITE_API_PROXY 覆盖
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '')
  const apiTarget = env.VITE_API_PROXY || 'http://127.0.0.1:5080'

  return {
    plugins: [vue()],
    resolve: {
      alias: {
        '@': fileURLToPath(new URL('./src', import.meta.url)),
      },
    },
    server: {
      // 默认只监听本机；需要局域网访问时用 `npm run dev -- --host`
      port: 5173,
      proxy: {
        '/api': {
          target: apiTarget,
          changeOrigin: true,
        },
      },
    },
    build: {
      outDir: 'dist',
      chunkSizeWarningLimit: 1500,
      rollupOptions: {
        output: {
          manualChunks: {
            'element-plus': ['element-plus', '@element-plus/icons-vue'],
            echarts: ['echarts/core', 'echarts/charts', 'echarts/components', 'echarts/renderers'],
            vue: ['vue', 'vue-router', 'pinia'],
          },
        },
      },
    },
  }
})
