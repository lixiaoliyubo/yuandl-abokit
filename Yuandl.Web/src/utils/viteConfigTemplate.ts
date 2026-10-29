/**
 * `vite.config.ts` 生成器（#61）—— 纯函数，无任何宿主依赖。
 *
 * ## 为什么不用模板字符串
 * 生成物里满是 `{ }`、`/^\/api/`、`JSON.stringify(...)`，用模板字符串插值要层层转义，
 * 改一次错一次。这里统一用「行数组 + 显式缩进」拼装：每段只在被勾选时才 push，
 * 引号与正则都按 JS 源码字面量写死，不做二次转义。
 *
 * ## 生成物约定
 * · 注释与标识符全为英文 —— 生成的文件会进用户仓库，不能带中文（历史坑：生成物 CJK 泄漏）；
 * · `@` 别名用 `fileURLToPath(new URL('./src', import.meta.url))`，与 create-vue 官方模板一致，
 *   不用 `__dirname`（ESM 下不存在）；
 * · 代理的 `rewrite` 只在「剥离前缀」勾选且前缀不是 `/` 时生成，正则里的 `/` 转义成 `\/`；
 * · `secure: false` 只在目标是 `https://` 时出现（http 目标写它没有意义）。
 */

/** 单条开发代理规则 */
export interface ViteProxyRule {
  /** 稳定标识（列表 key，生成时不用） */
  id: string
  /** 匹配前缀，必须以 `/` 开头，例如 `/api` */
  prefix: string
  /** 目标地址，`http(s)://host:port` */
  target: string
  /** 是否改写 Origin（后端按域名校验时必开） */
  changeOrigin: boolean
  /** 是否剥离前缀后再转发 */
  stripPrefix: boolean
  /** 是否忽略后端自签证书（仅 https 目标生效） */
  ignoreCert: boolean
}

/** 分包组标识 */
export type ViteChunkKey = 'vue' | 'elementPlus' | 'vendor'

/** 插件开关 */
export interface VitePluginOptions {
  /** `@vitejs/plugin-vue`：Vue 项目必备 */
  vue: boolean
  /** `@vitejs/plugin-vue-jsx`：需要写 JSX / TSX 时 */
  vueJsx: boolean
  /** `unplugin-auto-import`：自动引入 `ref`、`computed` 等 */
  autoImport: boolean
  /** `unplugin-vue-components` + `ElementPlusResolver`：按需注册组件 */
  components: boolean
}

/** 生成参数 */
export interface ViteConfigOptions {
  /** 是否生成 `@` → `./src` 别名 */
  aliasAt: boolean
  /** 别名指向的目录（相对项目根，默认 `src`） */
  aliasDir: string
  /** 开发服务器端口 */
  serverPort: number
  /** 是否监听 0.0.0.0（局域网可访问） */
  serverHost: boolean
  /** 启动后是否自动打开浏览器 */
  serverOpen: boolean
  /** 代理规则 */
  proxy: ViteProxyRule[]
  /** 构建目标 */
  buildTarget: 'es2015' | 'es2020' | 'esnext' | 'modules'
  /** 是否生成 sourcemap */
  sourcemap: boolean
  /** 是否启用 `manualChunks` 分包 */
  manualChunks: boolean
  /** 勾选的分包组 */
  chunks: ViteChunkKey[]
  /** 环境变量前缀（空串表示不写该字段） */
  envPrefix: string
  /** 插件开关 */
  plugins: VitePluginOptions
}

/** 校验问题（页面负责翻译成文案） */
export interface ViteConfigIssue {
  /** 问题码：`port` / `proxyPrefix` / `proxyTarget` / `proxyDuplicate` / `aliasDir` / `envPrefix` / `chunkEmpty` */
  code: string
  /** 出问题的代理规则下标（非代理问题为 -1） */
  index: number
}

/** 分包组 → 包名清单（顺序即生成顺序） */
const CHUNK_PACKAGES: Record<ViteChunkKey, string[]> = {
  vue: ['vue', 'vue-router', 'pinia'],
  elementPlus: ['element-plus', '@element-plus/icons-vue'],
  vendor: ['axios'],
}

/** 分包组 → `manualChunks` 的键名 */
const CHUNK_NAMES: Record<ViteChunkKey, string> = {
  vue: 'vue',
  elementPlus: 'element-plus',
  vendor: 'vendor',
}

/** 默认参数：Vue 3 + TS 项目的常见起点 */
export const DEFAULT_VITE_CONFIG: ViteConfigOptions = {
  aliasAt: true,
  aliasDir: 'src',
  serverPort: 5173,
  serverHost: false,
  serverOpen: false,
  proxy: [],
  buildTarget: 'es2020',
  sourcemap: false,
  manualChunks: true,
  chunks: ['vue', 'elementPlus', 'vendor'],
  envPrefix: 'VITE_',
  plugins: {
    vue: true,
    vueJsx: false,
    autoImport: false,
    components: false,
  },
}

/** 创建一条空的代理规则 */
export function createProxyRule(id: string): ViteProxyRule {
  return {
    id,
    prefix: '/api',
    target: 'http://127.0.0.1:8080',
    changeOrigin: true,
    stripPrefix: false,
    ignoreCert: false,
  }
}

/**
 * 校验参数。
 *
 * 只拦「生成出来就是错的」情况：端口越界会起不来、前缀不带 `/` 匹配不到、
 * 目标不是 http(s) 会静默失败、前缀重复时后者覆盖前者。
 */
export function validateViteConfig(options: ViteConfigOptions): ViteConfigIssue[] {
  const issues: ViteConfigIssue[] = []

  if (!Number.isInteger(options.serverPort) || options.serverPort < 1 || options.serverPort > 65535) {
    issues.push({ code: 'port', index: -1 })
  }

  if (options.aliasAt && !options.aliasDir.trim().replace(/^\.?\//, '')) {
    issues.push({ code: 'aliasDir', index: -1 })
  }

  if (options.envPrefix !== '' && !/^[A-Z_][A-Z0-9_]*$/.test(options.envPrefix)) {
    issues.push({ code: 'envPrefix', index: -1 })
  }

  const seen = new Set<string>()
  options.proxy.forEach((rule, index) => {
    const prefix = rule.prefix.trim()
    if (!prefix.startsWith('/')) {
      issues.push({ code: 'proxyPrefix', index })
    }

    if (!/^https?:\/\/[^\s]+$/i.test(rule.target.trim())) {
      issues.push({ code: 'proxyTarget', index })
    }

    if (seen.has(prefix)) {
      issues.push({ code: 'proxyDuplicate', index })
    }
    seen.add(prefix)
  })

  if (options.manualChunks && options.chunks.length === 0) {
    issues.push({ code: 'chunkEmpty', index: -1 })
  }

  return issues
}

/**
 * 生成 `vite.config.ts` 全文。
 *
 * 调用方需先跑 {@link validateViteConfig}；本函数对非法输入不做兜底，
 * 直接按原样输出（便于用户看到自己填错的内容再改）。
 */
export function generateViteConfig(options: ViteConfigOptions): string {
  const lines: string[] = []

  // ---- import 段：只引入实际用到的包，避免生成物带着未安装的依赖 ----
  const imports: string[] = []
  if (options.aliasAt) {
    imports.push("import { fileURLToPath, URL } from 'node:url'")
  }
  imports.push("import { defineConfig } from 'vite'")
  if (options.plugins.vue) {
    imports.push("import vue from '@vitejs/plugin-vue'")
  }
  if (options.plugins.vueJsx) {
    imports.push("import vueJsx from '@vitejs/plugin-vue-jsx'")
  }
  if (options.plugins.autoImport) {
    imports.push("import AutoImport from 'unplugin-auto-import/vite'")
  }
  if (options.plugins.components) {
    imports.push("import Components from 'unplugin-vue-components/vite'")
    imports.push("import { ElementPlusResolver } from 'unplugin-vue-components/resolvers'")
  }

  lines.push(...imports)
  lines.push('')
  lines.push('// Generated by Yuandl Vite Config Generator')
  lines.push('export default defineConfig({')

  // ---- plugins ----
  const pluginLines: string[] = []
  if (options.plugins.vue) {
    pluginLines.push('    vue(),')
  }
  if (options.plugins.vueJsx) {
    pluginLines.push('    vueJsx(),')
  }
  if (options.plugins.autoImport) {
    pluginLines.push('    AutoImport({')
    pluginLines.push("      imports: ['vue', 'vue-router'],")
    if (options.plugins.components) {
      pluginLines.push('      resolvers: [ElementPlusResolver()],')
    }
    pluginLines.push('    }),')
  }
  if (options.plugins.components) {
    pluginLines.push('    Components({')
    pluginLines.push('      resolvers: [ElementPlusResolver()],')
    pluginLines.push('    }),')
  }

  if (pluginLines.length > 0) {
    lines.push('  plugins: [')
    lines.push(...pluginLines)
    lines.push('  ],')
  }

  // ---- resolve.alias ----
  if (options.aliasAt) {
    const dir = options.aliasDir.trim().replace(/\\/g, '/').replace(/^\.?\//, '').replace(/\/$/, '')
    lines.push('  resolve: {')
    lines.push('    alias: {')
    lines.push(`      '@': fileURLToPath(new URL('./${dir}', import.meta.url)),`)
    lines.push('    },')
    lines.push('  },')
  }

  // ---- server ----
  const serverLines: string[] = []
  serverLines.push(`    port: ${options.serverPort},`)
  if (options.serverHost) {
    serverLines.push('    host: true,')
  }
  if (options.serverOpen) {
    serverLines.push('    open: true,')
  }

  if (options.proxy.length > 0) {
    serverLines.push('    proxy: {')
    options.proxy.forEach((rule) => {
      const prefix = rule.prefix.trim()
      const target = rule.target.trim()
      serverLines.push(`      '${prefix}': {`)
      serverLines.push(`        target: '${target}',`)
      if (rule.changeOrigin) {
        serverLines.push('        changeOrigin: true,')
      }
      if (rule.ignoreCert && /^https:/i.test(target)) {
        serverLines.push('        secure: false,')
      }
      if (rule.stripPrefix && prefix !== '/') {
        serverLines.push(`        rewrite: (path) => path.replace(/^${escapeRegexInPattern(prefix)}/, ''),`)
      }
      serverLines.push('      },')
    })
    serverLines.push('    },')
  }

  lines.push('  server: {')
  lines.push(...serverLines)
  lines.push('  },')

  // ---- build ----
  lines.push('  build: {')
  lines.push(`    target: '${options.buildTarget}',`)
  lines.push(`    sourcemap: ${options.sourcemap},`)
  if (options.manualChunks && options.chunks.length > 0) {
    lines.push('    rollupOptions: {')
    lines.push('      output: {')
    lines.push('        manualChunks: {')
    options.chunks.forEach((key) => {
      const name = CHUNK_NAMES[key]
      const quote = /^[a-z]+$/.test(name) ? '' : "'"
      const packages = CHUNK_PACKAGES[key].map((pkg) => `'${pkg}'`).join(', ')
      lines.push(`          ${quote}${name}${quote}: [${packages}],`)
    })
    lines.push('        },')
    lines.push('      },')
    lines.push('    },')
  }
  lines.push('  },')

  // ---- envPrefix ----
  if (options.envPrefix !== '') {
    lines.push(`  envPrefix: '${options.envPrefix}',`)
  }

  lines.push('})')
  lines.push('')

  return lines.join('\n')
}

/**
 * 生成需要安装的开发依赖（只列勾选项对应的包）。
 *
 * 生成的配置 import 了哪个包，就必须装哪个包 —— 少装一个会直接启动失败，
 * 所以这里和 {@link generateViteConfig} 共用同一组开关判断。
 */
export function viteConfigDependencies(options: ViteConfigOptions): string[] {
  const deps: string[] = []
  if (options.plugins.vue) {
    deps.push('@vitejs/plugin-vue')
  }
  if (options.plugins.vueJsx) {
    deps.push('@vitejs/plugin-vue-jsx')
  }
  if (options.plugins.autoImport) {
    deps.push('unplugin-auto-import')
  }
  if (options.plugins.components) {
    deps.push('unplugin-vue-components')
  }
  if (options.aliasAt) {
    // fileURLToPath 来自 node:url，类型声明要 @types/node
    deps.push('@types/node')
  }
  return deps
}

/**
 * 把前缀转成能直接放进正则字面量的片段。
 *
 * 正则元字符与 `/` 都要加反斜杠；返回的是**源码里看到的文本**（`\/api`），
 * 由调用方拼进 `/^.../` 中，不再二次转义。
 */
function escapeRegexInPattern(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\/]/g, (char) => `\\${char}`)
}
