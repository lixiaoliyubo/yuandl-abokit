import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import { fileURLToPath, URL } from 'node:url'

export default defineConfig({
  plugins: [vue()],

  /**
   * 相对路径 base —— 关键配置。
   * 宿主通过 WebView2 的 SetVirtualHostNameToFolderMapping 把 dist 目录映射为
   * https://app.yuandl/ ，相对路径可避免虚拟主机前缀写死，也便于直接用浏览器打开 dist/index.html 排查。
   */
  base: './',

  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },

  build: {
    outDir: 'dist',
    emptyOutDir: true,
    target: 'es2022',
    // UX 方案 #11：生产关 sourcemap —— dist 73MB 里约 40MB 是 .map，
    // 桌面端不需要线上调试符号；排障时本地临时打开即可
    sourcemap: false,
    // 首屏瘦身（方案 §4.2 策略 6）：把 Element Plus / Vue 运行时拆出独立 chunk
    // 注：Rollup 5（Vite 8）的 manualChunks 只接受函数形式，不再接受映射对象
    rollupOptions: {
      output: {
        manualChunks(id: string) {
          if (!id.includes('node_modules')) {
            return undefined
          }
          if (id.includes('element-plus') || id.includes('@element-plus')) {
            return 'element-plus'
          }
          if (
            id.includes('/vue/') ||
            id.includes('@vue/') ||
            id.includes('vue-router') ||
            id.includes('pinia')
          ) {
            return 'vue'
          }
          return undefined
        },
      },
    },
    // 单 chunk 警告阈值上调（Element Plus 体积本就较大）
    chunkSizeWarningLimit: 1200,
  },

  server: {
    port: 8868,
    strictPort: true,
  },
})
