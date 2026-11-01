import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import Components from 'unplugin-vue-components/vite'
import { ElementPlusResolver } from 'unplugin-vue-components/resolvers'
import AutoImport from 'unplugin-auto-import/vite'
import { fileURLToPath, URL } from 'node:url'

export default defineConfig({
  plugins: [
    vue(),
    /**
     * Element Plus 按需引入（JS）：模板里的 el-* 组件由本插件逐个注入 import，
     * 配合 main.ts 移除 `app.use(ElementPlus)` 全量注册，EP 的 JS 只打包
     * 实际用到的组件（首屏 chunk 1112KB → 按用量缩减）。
     *
     * 🔴 `importStyle: false` 是刻意的：样式仍走 main.ts 的全量
     *    `element-plus/dist/index.css`（+ 暗色 css-vars）。全量 CSS 只有 ~360KB
     *    gzip 不到 60KB，换零样式回归（按需样式有「不补 ElMessage 样式 / CSS
     *    chunk 先后序漂移」两类历史坑，本项目 212 处 ElMessage、深浅双主题，
     *    不值得冒）。
     *
     * 🔴 `dirs: []`：只解析 el-*，**不**自动注册 src/components 下的本地组件
     *    （它们全部显式 import，保持现状可避免隐式行为变化）。
     *    `dts: false`：不生成 components.d.ts —— 生成了会让 vue-tsc 对 el-* 严格
     *    校验，198 个页面一次性暴露海量 props 类型错误，与现状（全局组件不校验）不一致。
     *
     * 212 处 `import { ElMessage } from 'element-plus'` 等程序化调用**不需要**
     * unplugin-auto-import：包入口 sideEffects 干净，命名导入会被 tree-shake
     * 到只剩用到的组件，全量 CSS 已覆盖其样式。
     */
    /**
     * Element Plus 反馈类 API（ElMessage / ElMessageBox / ElNotification / ElLoading）
     * 自动导入：源码里**不再手写** `import { ElMessage } from 'element-plus'`，
     * 用到的标识符由本插件注入（212 处旧显式导入已全部移除，见 2026-10-31 改造）。
     *
     * 🔴 只覆盖这四个命令式 API —— EP 组件走下面的 Components 插件；
     *    `FormInstance` 等**类型**仍需显式 `import type`（resolver 不补类型）。
     *    `importStyle: false` 与 Components 侧同理：全量 CSS 在 main.ts。
     *
     * 🔴 `imports: ['vue','vue-router','vue-i18n','pinia']`：unimport 内置预设，
     *    覆盖 Composition API（ref/computed/watch/onMounted/nextTick/h/markRaw…）、
     *    路由 composables（useRouter/useRoute/onBeforeRouteLeave…）、useI18n、
     *    defineStore/storeToRefs —— 源码不再手写这些导入（2026-10-31 批量移除）。
     *    `import type`（Ref/PropType 等）与 `as` 别名导入不归预设管，仍显式书写。
     */
    AutoImport({
      imports: ['vue', 'vue-router', 'vue-i18n', 'pinia'],
      resolvers: [ElementPlusResolver({ importStyle: false })],
      dts: 'src/types/auto-imports.d.ts',
    }),
    Components({
      resolvers: [ElementPlusResolver({ importStyle: false })],
      dirs: [],
      dts: false,
    }),
  ],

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
    // 压缩器用 esbuild（#21 引入）：
    //    #24 复盘（WSL cgroup 2G 实测）：rendering chunks 的内存大头是 rolldown
    //    原生侧（模块图+AST ~2.2GiB），minify 用 esbuild/oxc/false 峰值几乎不变，
    //    CI 2GiB OOM 只能靠升 Gitee Go 构建规格解决（见 .workflow/master-pipeline.yml）。
    //    保留 esbuild：独立 Go 进程压缩，与 Node 进程内存隔离，4G 容器更稳。
    minify: 'esbuild',
    // 🔴 关闭构建结束的 gzip 体积统计：对每个 chunk 跑一遍 gzip 是 render 阶段
    //    的内存大头，CI 2GiB 容器里正是被 OOM 击穿的最后一根稻草（#18 实测：
    //    transform 完成后 5 秒静默死亡）。体积报告本地看即可，CI 不需要。
    reportCompressedSize: false,
  },

  server: {
    port: 8868,
    strictPort: true,
  },
})
