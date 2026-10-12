<script setup lang="ts">
/**
 * 应用设置 —— 新增页（旧工程没有对应页面）。
 * ----------------------------------------------------------------------------
 * ## 配置的唯一落点与唯一读写通道
 *   - 落点：与 exe 同目录的 `appsettings.json`（宿主侧 `Services/Config/AppSettingsStore`）；
 *   - 通道：`native.GetAppSettings` / `native.SaveAppSettings`（前端只走这两个）。
 *
 * ## 能力边界（见宿主 `NativeBridge.Settings.cs` / `AppSettingsStore`）
 * | 段 | 读 | 写 |
 * | --- | --- | --- |
 * | `App` / `Features` / `Ffmpeg` / `Adb` / `Music` | ✅ 整树 | ✅ 按键合并 |
 * | `Database` / `AiApiKeys` / `AiProviders` | ⚠️ **仅脱敏/元信息快照** | ✅ 按键合并 |
 *
 * 🔴 密钥"可写不可读"：明文只出现在那一次写请求里，回读永远只有掩码 —— 不进渲染进程。
 *
 * ## 卡片（可折叠，折叠状态记在 localStorage）
 * 通用 → 功能开关 → 工具路径 → AI 模型配置 → 云音乐 → 数据库配置 → 关于。
 *
 * ## AI 模型配置
 * 供应商清单是**数据**（宿主 `AiProviderRegistry`）：内置 4 家 + 用户自定义项
 * （GLM / Kimi / MiniMax / 豆包 Seed / OpenAI / 任意 OpenAI 兼容端点）。
 * 每项含：供应商、API Key（旁挂「测试连接」）、模型名称。
 *
 * ## 云音乐
 * 只配一个「接口地址」（`Music:CloudApiBaseUrl`），即服务的**根地址**
 * （如 `http://localhost:5050`，不含路径）；控制器会拼成
 * `GET {地址}/api/search?keyword=关键字&page=页码`。搜索结果里已内联
 * `mp3Url`（音频直链）与 `lrcText`（LRC 歌词），无需再取第二次。
 * 不给保存时自动探测：连通性由用户点「测试连接」显式触发（探测本身要真实搜一次）。
 */

import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ArrowRight } from '@element-plus/icons-vue'

import { hostApi, isDomainAvailable } from '@/api/host'
import type {
  AboutInfo,
  AiConnectTestResult,
  AiProviderEntry,
  AiProviderTemplate,
  AppSettingsResult,
  DatabaseTestResult,
  MaskedSettingSection,
  ToolPathCheckResult,
} from '@/types/host'

const nativeBridgeAvailable = isDomainAvailable('native')
const fileBridgeAvailable = isDomainAvailable('file')

/* -------------------------------------------------------------------------- */
/* 卡片折叠（偏好记 localStorage —— 组件会被路由销毁重建）                        */
/* -------------------------------------------------------------------------- */

const COLLAPSE_KEY = 'yd-settings-collapsed'

type CardKey = 'app' | 'features' | 'tools' | 'ai' | 'cloud' | 'database' | 'about'

function readCollapsed(): Record<CardKey, boolean> {
  const fallback: Record<CardKey, boolean> = {
    app: false,
    features: true,
    tools: true,
    ai: false,
    // 新卡片默认展开，免得用户找不到入口
    cloud: false,
    database: true,
    about: true,
  }

  try {
    const raw = localStorage.getItem(COLLAPSE_KEY)
    if (!raw) return fallback
    return { ...fallback, ...(JSON.parse(raw) as Record<CardKey, boolean>) }
  } catch {
    return fallback
  }
}

const collapsed = ref<Record<CardKey, boolean>>(readCollapsed())

function toggleCard(key: CardKey): void {
  collapsed.value[key] = !collapsed.value[key]
  try {
    localStorage.setItem(COLLAPSE_KEY, JSON.stringify(collapsed.value))
  } catch {
    /* 存不了就算了，只是折叠状态记不住 */
  }
}

/** 全部展开 / 全部收起。 */
function toggleAll(expand: boolean): void {
  for (const key of Object.keys(collapsed.value) as CardKey[]) {
    collapsed.value[key] = !expand
  }
  try {
    localStorage.setItem(COLLAPSE_KEY, JSON.stringify(collapsed.value))
  } catch {
    /* 同上 */
  }
}

/* -------------------------------------------------------------------------- */
/* 状态                                                                         */
/* -------------------------------------------------------------------------- */

const loading = ref(false)
const saving = ref(false)

const settings = ref<AppSettingsResult | null>(null)

const appSettings = ref({
  restoreLastRoute: true,
  minimizeToTrayOnClose: true,
  enableDiagnostics: true,
})

const featureFlags = ref<Array<{ key: string; value: boolean }>>([])
const newFeatureKey = ref('')

/* ---- 工具路径 ---- */

const toolPaths = ref({ ffmpeg: '', adb: '' })
const toolChecks = ref<Record<string, ToolPathCheckResult | null>>({ ffmpeg: null, adb: null })

/* ---- AI 供应商 ---- */

/** 注册表里的供应商（内置 + 自定义）。 */
const providers = ref<AiProviderEntry[]>([])
/** 预置模板（一键填充）。 */
const templates = ref<AiProviderTemplate[]>([])

/** 每个供应商的表单态（Key 只写不读；模型名与基地址可改）。 */
const providerForms = ref<
  Record<string, { key: string; model: string; baseUrl: string; testing: boolean; result: AiConnectTestResult | null }>
>({})

/**
 * 基地址输入框的占位文案。
 * 🔴 走常量而不是直接写在模板属性里：模板静态属性值含 `//` 会被 Volar 误当注释，
 * 导致该行之后 `v-for` 作用域丢失（TS2304）。改成绑定表达式即可规避。
 */
const BASE_URL_PLACEHOLDER = 'https://api.example.com/v1/'

/** 新增供应商对话框。 */
const providerDialogVisible = ref(false)
const providerDraft = ref({ templateKey: '', name: '', baseUrl: '', model: '', apiKey: '' })
const providerSaving = ref(false)

/* ---- 云音乐 ---- */

/**
 * 云音乐接口地址的占位与说明文案。
 * 🔴 走常量而不是直接写在模板属性里：模板静态属性值含 `//` 会被 Volar 误当行注释，
 * 导致该行之后的作用域丢失（TS2304）。所有含 `//` 的文案都必须绑定。
 */
const CLOUD_API_PLACEHOLDER = 'http://localhost:5050'
const CLOUD_API_HINT = '填写云音乐服务的根地址（不含路径），例如 http://localhost:5050；播放器会请求 {地址}/api/search?keyword=关键字&page=1'

/** 云音乐接口连通性探测结果（宿主 `CloudProbe` 的 camelCase 投影）。 */
interface CloudProbeResult {
  ok: boolean
  message: string
  latencyMs: number
  songCount: number
}

const musicForm = ref({
  /** 接口基地址（`Music:CloudApiBaseUrl`）；空串 = 未配置。 */
  baseUrl: '',
  testing: false,
  result: null as CloudProbeResult | null,
})

/* ---- 数据库 ---- */

const DB_PROVIDERS = [
  { value: 'Sqlite', label: 'SQLite（本地文件）' },
  { value: 'MySql', label: 'MySQL / TiDB' },
  { value: 'SqlServer', label: 'SQL Server' },
  { value: 'PostgreSQL', label: 'PostgreSQL' },
] as const

const dbForm = ref({
  provider: 'Sqlite',
  connectionString: '',
  testing: false,
  result: null as DatabaseTestResult | null,
})

/* ---- 关于 ---- */

const about = ref<AboutInfo | null>(null)

/* -------------------------------------------------------------------------- */
/* 派生                                                                         */
/* -------------------------------------------------------------------------- */

const sensitiveSections = computed<MaskedSettingSection[]>(() => settings.value?.sensitive ?? [])
const database = computed(() => settings.value?.database ?? null)
const configPath = computed(() => settings.value?.path ?? '')

const dbProviderLabel = computed(() => {
  const db = database.value
  if (!db) return '—'
  return db.configured ? db.provider : '未配置'
})

/** 供应商键 → 已配置 Key 的掩码。 */
function maskedKeyOf(name: string): string {
  const section = sensitiveSections.value.find((s) => s.name === 'AiApiKeys')
  const entry = section?.entries.find((e) => e.key === name)
  return entry?.configured ? (entry.masked || '（已配置）') : ''
}

/** 内置供应商（不可删除）。 */
const builtInProviders = computed(() => providers.value.filter((p) => p.builtIn))
const customProviders = computed(() => providers.value.filter((p) => !p.builtIn))

/** 已存在的供应商键（用于模板去重）。 */
const existingKeys = computed(() => new Set(providers.value.map((p) => p.name.toLowerCase())))

/** 可添加的模板（把已存在的排后面并标注）。 */
const usableTemplates = computed(() =>
  templates.value.map((t) => ({ ...t, exists: t.key.length > 0 && existingKeys.value.has(t.key.toLowerCase()) })),
)

/* -------------------------------------------------------------------------- */
/* 载入                                                                         */
/* -------------------------------------------------------------------------- */

async function loadSettings(): Promise<void> {
  if (!nativeBridgeAvailable) return

  loading.value = true
  try {
    const [result, aboutResult, providerResult, templateResult] = await Promise.all([
      hostApi.native.getAppSettings(),
      hostApi.native.getAboutInfo().catch(() => null),
      hostApi.native.listAiProviders().catch(() => null),
      hostApi.native.listAiProviderTemplates().catch(() => null),
    ])

    settings.value = result
    about.value = aboutResult
    if (providerResult) providers.value = providerResult.providers
    if (templateResult) templates.value = templateResult.templates

    // 供应商表单：回填模型名/基地址，Key 永远留空（只写不读）
    const forms: typeof providerForms.value = {}
    for (const provider of providers.value) {
      const previous = providerForms.value[provider.name]
      forms[provider.name] = {
        key: '',
        model: previous?.model ?? provider.model ?? '',
        baseUrl: provider.baseUrl,
        testing: false,
        result: previous?.result ?? null,
      }
    }
    providerForms.value = forms

    const app = (result.sections.App ?? {}) as Record<string, unknown>
    if (typeof app.restoreLastRoute === 'boolean') appSettings.value.restoreLastRoute = app.restoreLastRoute
    if (typeof app.minimizeToTrayOnClose === 'boolean') appSettings.value.minimizeToTrayOnClose = app.minimizeToTrayOnClose
    if (typeof app.enableDiagnostics === 'boolean') appSettings.value.enableDiagnostics = app.enableDiagnostics

    const features = (result.sections.Features ?? {}) as Record<string, unknown>
    featureFlags.value = Object.entries(features)
      .filter(([, value]) => typeof value === 'boolean')
      .map(([key, value]) => ({ key, value: value as boolean }))

    const ffmpeg = (result.sections.Ffmpeg ?? {}) as Record<string, unknown>
    const adb = (result.sections.Adb ?? {}) as Record<string, unknown>
    toolPaths.value.ffmpeg = typeof ffmpeg.Path === 'string' ? ffmpeg.Path : ''
    toolPaths.value.adb = typeof adb.Path === 'string' ? adb.Path : ''

    const music = (result.sections.Music ?? {}) as Record<string, unknown>
    musicForm.value.baseUrl = typeof music.CloudApiBaseUrl === 'string' ? music.CloudApiBaseUrl : ''

    if (database.value?.configured && database.value.provider) {
      const match = DB_PROVIDERS.find((p) => p.value.toLowerCase() === database.value!.provider.toLowerCase())
      if (match) dbForm.value.provider = match.value
    }
  } catch (cause: unknown) {
    ElMessage.error(`读取设置失败：${messageOf(cause)}`)
  } finally {
    loading.value = false
  }
}

onMounted(loadSettings)

/* -------------------------------------------------------------------------- */
/* 保存                                                                         */
/* -------------------------------------------------------------------------- */

async function save(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用，设置需要桌面宿主')
    return
  }

  saving.value = true
  try {
    const existingApp = (settings.value?.sections.App ?? {}) as Record<string, unknown>
    const mergedApp = {
      ...existingApp,
      restoreLastRoute: appSettings.value.restoreLastRoute,
      minimizeToTrayOnClose: appSettings.value.minimizeToTrayOnClose,
      enableDiagnostics: appSettings.value.enableDiagnostics,
    }

    const existingFeatures = (settings.value?.sections.Features ?? {}) as Record<string, unknown>
    const mergedFeatures: Record<string, unknown> = { ...existingFeatures }
    for (const flag of featureFlags.value) {
      const key = flag.key.trim()
      if (key.length > 0) mergedFeatures[key] = flag.value
    }

    const patch: Record<string, unknown> = { App: mergedApp, Features: mergedFeatures }

    patch.Ffmpeg = { ...(settings.value?.sections.Ffmpeg ?? {}), Path: toolPaths.value.ffmpeg.trim() || null }
    patch.Adb = { ...(settings.value?.sections.Adb ?? {}), Path: toolPaths.value.adb.trim() || null }

    // 云音乐：只有一个接口地址，空串写成 null（清空配置）
    patch.Music = {
      ...(settings.value?.sections.Music ?? {}),
      CloudApiBaseUrl: musicForm.value.baseUrl.trim() || null,
    }

    // AI：Key 只提交填了新值的；模型名写回 AiProviders 段（自定义项）
    const aiKeys: Record<string, unknown> = {}
    const aiProviderPatch: Record<string, unknown> = {}
    let hasAiKey = false

    for (const provider of providers.value) {
      const form = providerForms.value[provider.name]
      if (!form) continue

      if (form.key.trim().length > 0) {
        aiKeys[provider.name] = form.key.trim()
        hasAiKey = true
      }

      if (!provider.builtIn) {
        const model = form.model.trim()
        const baseUrl = form.baseUrl.trim()
        if (model !== (provider.model ?? '') || baseUrl !== provider.baseUrl) {
          aiProviderPatch[provider.name] = { BaseUrl: baseUrl, Model: model }
        }
      }
    }

    if (hasAiKey) patch.AiApiKeys = aiKeys
    if (Object.keys(aiProviderPatch).length > 0) patch.AiProviders = aiProviderPatch

    const existingDb = (settings.value?.sections.Database ?? {}) as Record<string, unknown>
    const dbPatch: Record<string, unknown> = { ...existingDb, Provider: dbForm.value.provider }
    if (dbForm.value.connectionString.trim().length > 0) {
      dbPatch.ConnectionString = dbForm.value.connectionString.trim()
    }
    patch.Database = dbPatch

    const result = await hostApi.native.saveAppSettings(patch)
    if (result.applied.length === 0) {
      ElMessage.warning('没有可写入的配置段')
      return
    }

    ElMessage.success(`设置已保存（${result.applied.join('、')}）`)

    for (const provider of providers.value) {
      const form = providerForms.value[provider.name]
      if (form && form.key.trim().length > 0) form.key = ''
    }
    dbForm.value.connectionString = ''

    await loadSettings()
  } catch (cause: unknown) {
    ElMessage.error(`保存设置失败：${messageOf(cause)}`)
  } finally {
    saving.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 工具路径                                                                     */
/* -------------------------------------------------------------------------- */

async function browseTool(kind: 'ffmpeg' | 'adb'): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning('文件对话框需要桌面宿主')
    return
  }

  try {
    const result = await hostApi.file.pickOpen({
      title: kind === 'ffmpeg' ? '选择 ffmpeg.exe' : '选择 adb.exe',
      filter: `${kind.toUpperCase()} 程序|${kind}.exe|所有文件|*.*`,
    })
    if (result.canceled || result.paths.length === 0) return
    toolPaths.value[kind] = result.paths[0]
    await checkTool(kind)
  } catch (cause: unknown) {
    ElMessage.error(`选择失败：${messageOf(cause)}`)
  }
}

async function checkTool(kind: 'ffmpeg' | 'adb'): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    toolChecks.value[kind] = await hostApi.native.checkToolPath(kind, toolPaths.value[kind])
  } catch (cause: unknown) {
    ElMessage.error(`校验失败：${messageOf(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* 云音乐                                                                       */
/* -------------------------------------------------------------------------- */

/**
 * 探测云音乐接口连通性。
 *
 * 宿主会**真实搜一次**（默认关键字）再回连通/失败：只探端口的话，
 * 一个"能连上但接口不对"的地址也会显示成功，反而更难排障。
 */
async function testCloudApi(): Promise<void> {
  const baseUrl = musicForm.value.baseUrl.trim()
  if (baseUrl.length === 0) {
    ElMessage.info('请先填写接口地址')
    return
  }

  musicForm.value.testing = true
  musicForm.value.result = null
  try {
    musicForm.value.result = await hostApi.native.musicCloudTest(baseUrl)
  } catch (cause: unknown) {
    musicForm.value.result = { ok: false, message: messageOf(cause), latencyMs: 0, songCount: 0 }
  } finally {
    musicForm.value.testing = false
  }
}

/* -------------------------------------------------------------------------- */
/* AI 供应商：测试 / 新增 / 删除                                                  */
/* -------------------------------------------------------------------------- */

async function testProvider(name: string): Promise<void> {
  const form = providerForms.value[name]
  if (!form) return

  form.testing = true
  form.result = null
  try {
    form.result = await hostApi.native.testAiConnect(name, form.key.trim())
  } catch (cause: unknown) {
    form.result = { ok: false, latencyMs: 0, message: messageOf(cause) }
  } finally {
    form.testing = false
  }
}

/** 打开新增对话框（可选预填某个模板）。 */
function openProviderDialog(template?: AiProviderTemplate): void {
  providerDraft.value = {
    templateKey: template?.key ?? '',
    name: template?.key ?? '',
    baseUrl: template?.baseUrl ?? '',
    model: template?.model ?? '',
    apiKey: '',
  }
  providerDialogVisible.value = true
}

/** 切换模板时同步预填名称/基地址/模型（用户仍可改）。 */
function applyTemplate(templateKey: string): void {
  const template = templates.value.find((t) => t.key === templateKey || t.name === templateKey)
  if (!template) return
  providerDraft.value.name = template.key || providerDraft.value.name
  providerDraft.value.baseUrl = template.baseUrl
  providerDraft.value.model = template.model
}

/** 保存新供应商（先写供应商定义，再写 Key）。 */
async function saveNewProvider(): Promise<void> {
  const draft = providerDraft.value
  const name = draft.name.trim()

  if (name.length === 0) {
    ElMessage.warning('请填写供应商名称（同时作为配置文件里的键）')
    return
  }
  if (draft.baseUrl.trim().length === 0) {
    ElMessage.warning('请填写基地址（OpenAI 兼容端点，如 https://open.bigmodel.cn/api/paas/v4/）')
    return
  }

  providerSaving.value = true
  try {
    const saved = await hostApi.native.saveAiProvider({
      name,
      baseUrl: draft.baseUrl.trim(),
      model: draft.model.trim(),
    })

    if (draft.apiKey.trim().length > 0) {
      await hostApi.native.saveAppSettings({ AiApiKeys: { [saved.name]: draft.apiKey.trim() } })
    }

    ElMessage.success(`供应商「${saved.name}」已保存`)
    providerDialogVisible.value = false
    await loadSettings()
  } catch (cause: unknown) {
    ElMessage.error(`保存失败：${messageOf(cause)}`)
  } finally {
    providerSaving.value = false
  }
}

/** 删除自定义供应商（连同 Key）。 */
async function removeProvider(provider: AiProviderEntry): Promise<void> {
  try {
    await ElMessageBox.confirm(
      `删除供应商「${provider.label}」会同时清除它的 API Key，确定继续？`,
      '删除供应商',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }

  try {
    await hostApi.native.deleteAiProvider(provider.name)
    ElMessage.success(`已删除「${provider.name}」`)
    await loadSettings()
  } catch (cause: unknown) {
    ElMessage.error(`删除失败：${messageOf(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* 数据库                                                                       */
/* -------------------------------------------------------------------------- */

async function testDatabase(): Promise<void> {
  const cs = dbForm.value.connectionString.trim()
  if (cs.length === 0) {
    ElMessage.info('请先填写连接串（已保存的连接串出于安全不回读，测试需要完整串）')
    return
  }

  dbForm.value.testing = true
  dbForm.value.result = null
  try {
    dbForm.value.result = await hostApi.native.testDatabaseConnection(dbForm.value.provider, cs)
  } catch (cause: unknown) {
    dbForm.value.result = { ok: false, latencyMs: 0, message: messageOf(cause) }
  } finally {
    dbForm.value.testing = false
  }
}

/* -------------------------------------------------------------------------- */
/* 其它                                                                         */
/* -------------------------------------------------------------------------- */

function addFeatureFlag(): void {
  const key = newFeatureKey.value.trim()
  if (key.length === 0) {
    ElMessage.warning('请输入开关名称')
    return
  }
  if (featureFlags.value.some((flag) => flag.key === key)) {
    ElMessage.warning('该开关已存在')
    return
  }
  featureFlags.value.push({ key, value: false })
  newFeatureKey.value = ''
}

function removeFeatureFlag(key: string): void {
  featureFlags.value = featureFlags.value.filter((flag) => flag.key !== key)
}

async function openConfigFile(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    await hostApi.native.openAppSettingsFile()
  } catch (cause: unknown) {
    ElMessage.error(`打开失败：${messageOf(cause)}`)
  }
}

async function copyPath(): Promise<void> {
  if (configPath.value.length === 0) return
  try {
    await hostApi.native.copyText(configPath.value)
    ElMessage.success('路径已复制')
  } catch {
    ElMessage.warning('复制失败')
  }
}

function messageOf(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}
</script>

<template>
  <div class="settings">
    <el-card shadow="never" class="settings__bar">
      <div class="settings__bar-inner">
        <span class="settings__title">应用设置</span>
        <span class="settings__hint">
          配置文件：<code class="mono">{{ configPath || '（尚未生成）' }}</code>
        </span>
        <span class="settings__spacer" />
        <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
        <el-button text @click="toggleAll(true)">全部展开</el-button>
        <el-button text @click="toggleAll(false)">全部收起</el-button>
        <el-button :disabled="!configPath" @click="copyPath">复制路径</el-button>
        <el-button @click="openConfigFile">打开所在目录</el-button>
        <el-button :loading="loading" @click="loadSettings">刷新</el-button>
      </div>
    </el-card>

    <div class="settings__body">
      <!-- ============ 通用 ============ -->
      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('app')">
            <el-icon class="settings__caret" :class="{ 'is-open': !collapsed.app }">
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">通用</span>
            <el-tag size="small" type="info" effect="plain">App</el-tag>
          </div>
        </template>

        <div v-show="!collapsed.app" class="settings__rows">
          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">启动时恢复上次页面</span>
              <span class="settings__row-desc">打开应用时回到上次停留的页面，而不是概览页。</span>
            </div>
            <el-switch v-model="appSettings.restoreLastRoute" />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">关闭按钮最小化到托盘</span>
              <span class="settings__row-desc">点右上角关闭时隐藏到通知区域，而不是退出程序。</span>
            </div>
            <el-switch v-model="appSettings.minimizeToTrayOnClose" />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">记录诊断日志</span>
              <span class="settings__row-desc">
                写入启动状态与桥接消息日志，排障时用；关掉可减少磁盘写入。
              </span>
            </div>
            <el-switch v-model="appSettings.enableDiagnostics" />
          </div>
        </div>
      </el-card>

      <!-- ============ 功能开关 ============ -->
      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('features')">
            <el-icon class="settings__caret" :class="{ 'is-open': !collapsed.features }">
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">功能开关</span>
            <el-tag size="small" type="info" effect="plain">Features</el-tag>
            <span v-if="collapsed.features && featureFlags.length > 0" class="settings__badge">
              {{ featureFlags.length }} 项
            </span>
          </div>
        </template>

        <div v-show="!collapsed.features" class="settings__rows">
          <el-empty v-if="featureFlags.length === 0" description="还没有功能开关" :image-size="56" />

          <div v-for="flag in featureFlags" :key="flag.key" class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label mono">{{ flag.key }}</span>
            </div>
            <el-switch v-model="flag.value" />
            <el-button size="small" text type="danger" @click="removeFeatureFlag(flag.key)">移除</el-button>
          </div>

          <div class="settings__add">
            <el-input
              v-model="newFeatureKey"
              size="small"
              placeholder="新开关名称，如 enableExperimentalTools"
              class="settings__add-input"
              @keyup.enter="addFeatureFlag"
            />
            <el-button size="small" @click="addFeatureFlag">添加</el-button>
          </div>
        </div>
      </el-card>

      <!-- ============ 工具路径 ============ -->
      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('tools')">
            <el-icon class="settings__caret" :class="{ 'is-open': !collapsed.tools }">
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">工具路径</span>
            <el-tag size="small" type="info" effect="plain">Ffmpeg / Adb</el-tag>
          </div>
        </template>

        <div v-show="!collapsed.tools" class="settings__rows">
          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">FFmpeg 路径</span>
              <el-tag
                v-if="toolChecks.ffmpeg"
                size="small"
                :type="toolChecks.ffmpeg.exists && toolChecks.ffmpeg.looksRight !== false ? 'success' : 'danger'"
                effect="plain"
              >
                {{ toolChecks.ffmpeg.message }}
              </el-tag>
              <span v-else class="settings__row-desc">留空 = 自动探测（exe 同级 → 工作目录 → PATH）</span>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="toolPaths.ffmpeg"
                placeholder="例如 D:\\tools\\ffmpeg.exe"
                clearable
                @blur="toolPaths.ffmpeg.trim() && checkTool('ffmpeg')"
              />
              <el-button :disabled="!fileBridgeAvailable" @click="browseTool('ffmpeg')">浏览</el-button>
            </div>
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">ADB 路径</span>
              <el-tag
                v-if="toolChecks.adb"
                size="small"
                :type="toolChecks.adb.exists && toolChecks.adb.looksRight !== false ? 'success' : 'danger'"
                effect="plain"
              >
                {{ toolChecks.adb.message }}
              </el-tag>
              <span v-else class="settings__row-desc">留空 = 按 ANDROID_HOME / 常见安装目录自动探测</span>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="toolPaths.adb"
                placeholder="例如 D:\\Android\\platform-tools\\adb.exe"
                clearable
                @blur="toolPaths.adb.trim() && checkTool('adb')"
              />
              <el-button :disabled="!fileBridgeAvailable" @click="browseTool('adb')">浏览</el-button>
            </div>
          </div>
        </div>
      </el-card>

      <!-- ============ AI 模型配置 ============ -->
      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('ai')">
            <el-icon class="settings__caret" :class="{ 'is-open': !collapsed.ai }">
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">AI 模型配置</span>
            <el-tag size="small" type="warning" effect="plain">写入后不回读明文</el-tag>
            <span v-if="collapsed.ai" class="settings__badge">{{ providers.length }} 个供应商</span>
            <span class="settings__spacer" />
            <el-button size="small" type="primary" text @click.stop="openProviderDialog()">
              + 添加供应商
            </el-button>
          </div>
        </template>

        <div v-show="!collapsed.ai" class="settings__rows">
          <el-alert
            type="info"
            :closable="false"
            show-icon
            class="settings__notice"
            title="API Key 只写不读：界面显示的是掩码，输入新值后保存即可覆盖"
            description="测试连接走模型列表接口（GET {基地址}models）。内置供应商的基地址是代码常量，自定义项可改。"
          />

          <!-- 内置供应商 -->
          <div class="settings__group-title">内置供应商</div>
          <div v-for="provider in builtInProviders" :key="provider.name" class="settings__provider">
            <div class="settings__provider-head">
              <span class="settings__provider-name">{{ provider.label }}</span>
              <el-tag size="small" effect="plain" type="info">{{ provider.name }}</el-tag>
              <el-tag
                size="small"
                :type="provider.configured ? 'success' : 'danger'"
                effect="plain"
              >
                {{ provider.configured ? maskedKeyOf(provider.name) || '已配置' : '未配置' }}
              </el-tag>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="providerForms[provider.name]!.key"
                type="password"
                show-password
                placeholder="输入新 API Key（留空 = 保持不变）"
                clearable
                class="settings__key-input"
              />
              <el-button :loading="providerForms[provider.name]!.testing" @click="testProvider(provider.name)">
                测试连接
              </el-button>
            </div>
            <div class="settings__field-head">
              <span class="settings__row-desc mono">{{ provider.baseUrl || '（基地址由代码常量提供）' }}</span>
            </div>
            <div v-if="providerForms[provider.name]!.result" class="settings__test-result">
              <el-tag
                size="small"
                :type="providerForms[provider.name]!.result!.ok ? 'success' : 'danger'"
                effect="plain"
              >
                {{ providerForms[provider.name]!.result!.ok ? '连通' : '失败' }}
              </el-tag>
              <span class="settings__row-desc">{{ providerForms[provider.name]!.result!.message }}</span>
              <span
                v-if="providerForms[provider.name]!.result!.models?.length"
                class="settings__row-desc mono"
              >
                {{ providerForms[provider.name]!.result!.models!.slice(0, 6).join('、') }}
              </span>
            </div>
          </div>

          <!-- 自定义供应商 -->
          <div class="settings__group-title">
            自定义供应商
            <span class="settings__group-hint">（基地址与模型名可改，可删除）</span>
          </div>

          <el-empty
            v-if="customProviders.length === 0"
            description="还没有自定义供应商，点右上角「+ 添加供应商」"
            :image-size="56"
          />

          <div v-for="item in customProviders" :key="item.name" class="settings__provider">
            <div class="settings__provider-head">
              <span class="settings__provider-name">{{ item.label }}</span>
              <el-tag
                size="small"
                :type="item.configured ? 'success' : 'danger'"
                effect="plain"
              >
                {{ item.configured ? maskedKeyOf(item.name) || '已配置' : '未配置' }}
              </el-tag>
              <span class="settings__spacer" />
              <el-button size="small" text type="danger" @click="removeProvider(item)">删除</el-button>
            </div>

            <div class="settings__inline">
              <el-input
                v-model="providerForms[item.name]!.key"
                type="password"
                show-password
                placeholder="输入新 API Key（留空 = 保持不变）"
                clearable
                class="settings__key-input"
              />
              <el-button :loading="providerForms[item.name]!.testing" @click="testProvider(item.name)">
                测试连接
              </el-button>
            </div>

            <div class="settings__inline settings__inline--sub">
              <span class="settings__sub-label">基地址</span>
              <!--
                🔴 占位符必须写成**绑定表达式**，不能是裸静态属性。
                Volar 扫描静态属性值时会把字符串里的 `//` 当成行注释，
                截断后丢掉 `v-for` 作用域，于是本行之后所有 `item` 全部报 TS2304。
              -->
              <el-input v-model="providerForms[item.name]!.baseUrl" :placeholder="BASE_URL_PLACEHOLDER" />
            </div>
            <div class="settings__inline settings__inline--sub">
              <span class="settings__sub-label">模型名称</span>
              <el-input v-model="providerForms[item.name]!.model" placeholder="例如 glm-4-plus" />
            </div>

            <div v-if="providerForms[item.name]!.result" class="settings__test-result">
              <el-tag
                size="small"
                :type="providerForms[item.name]!.result!.ok ? 'success' : 'danger'"
                effect="plain"
              >
                {{ providerForms[item.name]!.result!.ok ? '连通' : '失败' }}
              </el-tag>
              <span class="settings__row-desc">{{ providerForms[item.name]!.result!.message }}</span>
              <span
                v-if="providerForms[item.name]!.result!.models?.length"
                class="settings__row-desc mono"
              >
                {{ providerForms[item.name]!.result!.models!.slice(0, 6).join('、') }}
              </span>
            </div>
          </div>
        </div>
      </el-card>

      <!-- ============ 云音乐 ============ -->
      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('cloud')">
            <el-icon class="settings__caret" :class="{ 'is-open': !collapsed.cloud }">
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">云音乐</span>
            <el-tag size="small" :type="musicForm.baseUrl.trim() ? 'success' : 'warning'" effect="plain">
              {{ musicForm.baseUrl.trim() ? '已配置' : '未配置' }}
            </el-tag>
          </div>
        </template>

        <div v-show="!collapsed.cloud" class="settings__rows">
          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">API 接口地址</span>
              <el-tag
                v-if="musicForm.result"
                size="small"
                :type="musicForm.result.ok ? 'success' : 'danger'"
                effect="plain"
              >
                {{ musicForm.result.ok ? '连通' : '失败' }}
              </el-tag>
              <span v-else class="settings__row-desc">音乐播放器「云音乐」用它搜索歌曲并换直链</span>
            </div>
            <div class="settings__inline">
              <el-input v-model="musicForm.baseUrl" :placeholder="CLOUD_API_PLACEHOLDER" clearable />
              <el-button
                :loading="musicForm.testing"
                :disabled="musicForm.baseUrl.trim().length === 0"
                @click="testCloudApi"
              >
                测试连接
              </el-button>
            </div>
            <span v-if="musicForm.result" class="settings__row-desc">
              {{
                musicForm.result.ok
                  ? `连通：耗时 ${musicForm.result.latencyMs} ms，返回 ${musicForm.result.songCount} 首结果`
                  : musicForm.result.message
              }}
            </span>
          </div>

          <el-alert type="info" :closable="false" show-icon :title="CLOUD_API_HINT" />
        </div>
      </el-card>

      <!-- ============ 数据库配置 ============ -->
      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('database')">
            <el-icon class="settings__caret" :class="{ 'is-open': !collapsed.database }">
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">数据库配置</span>
            <el-tag size="small" :type="database?.configured ? 'success' : 'danger'" effect="plain">
              {{ database?.configured ? `当前生效：${dbProviderLabel}` : '未配置' }}
            </el-tag>
          </div>
        </template>

        <div v-show="!collapsed.database" class="settings__rows">
          <el-alert
            type="info"
            :closable="false"
            show-icon
            class="settings__notice"
            title="连接串只写不读：已保存的串不会回显，测试与保存都需要填写完整串"
          />

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">数据库类型</span>
            </div>
            <el-select v-model="dbForm.provider" class="settings__db-select">
              <el-option
                v-for="provider in DB_PROVIDERS"
                :key="provider.value"
                :value="provider.value"
                :label="provider.label"
              />
            </el-select>
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">连接串</span>
            </div>
            <el-input
              v-model="dbForm.connectionString"
              type="textarea"
              :rows="3"
              placeholder="SQLite：Data Source=D:\\data\\yuandl.db　|　MySQL：server=…;Port=…;Database=…;Uid=…;Pwd=…"
            />
          </div>

          <div class="settings__actions">
            <el-button
              :loading="dbForm.testing"
              :disabled="dbForm.connectionString.trim().length === 0"
              @click="testDatabase"
            >
              测试连接
            </el-button>
            <template v-if="dbForm.result">
              <el-tag size="small" :type="dbForm.result.ok ? 'success' : 'danger'" effect="plain">
                {{ dbForm.result.ok ? '连通' : '失败' }}
              </el-tag>
              <span class="settings__row-desc">{{ dbForm.result.message }}</span>
            </template>
          </div>

          <el-alert
            v-if="database && !database.configured && database.problem"
            type="warning"
            :closable="false"
            show-icon
            :title="database.problem"
          />
        </div>
      </el-card>

      <!-- ============ 关于 ============ -->
      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('about')">
            <el-icon class="settings__caret" :class="{ 'is-open': !collapsed.about }">
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">关于</span>
            <el-tag size="small" type="success" effect="plain">{{ about?.license || 'MIT' }}</el-tag>
          </div>
        </template>

        <div v-show="!collapsed.about" class="settings__rows">
          <div class="settings__row">
            <span class="settings__row-label">应用版本</span>
            <span class="settings__row-value mono">v{{ about?.version || '—' }}</span>
          </div>
          <div class="settings__row">
            <span class="settings__row-label">运行时</span>
            <span class="settings__row-value mono">.NET {{ about?.dotnet || '—' }}</span>
          </div>
          <div class="settings__row">
            <span class="settings__row-label">WebView2</span>
            <span class="settings__row-value mono">{{ about?.webview2 || '—' }}</span>
          </div>
          <div class="settings__row">
            <span class="settings__row-label">操作系统</span>
            <span class="settings__row-value">{{ about?.os || '—' }}</span>
          </div>
          <div class="settings__row">
            <span class="settings__row-label">官网</span>
            <a class="settings__row-value settings__link" href="https://yuandl.cn" target="_blank" rel="noopener">
              yuandl.cn（源动力）
            </a>
          </div>
          <div class="settings__sponsor">
            <span class="settings__row-desc">如果这个工具箱对你有帮助，欢迎赞助支持开发：</span>
            <div class="settings__sponsor-qr">
              <img src="@/assets/sponsor-wechat.jpg" alt="微信赞助" />
              <img src="@/assets/sponsor-alipay.jpg" alt="支付宝赞助" />
            </div>
          </div>
        </div>
      </el-card>
    </div>

    <div class="settings__footer">
      <span class="settings__footer-hint">
        {{ settings?.exists ? '保存会按键合并写入现有文件' : '文件尚不存在，保存后会新建' }}
      </span>
      <span class="settings__spacer" />
      <el-button :disabled="saving" @click="loadSettings">放弃更改</el-button>
      <el-button type="primary" :loading="saving" @click="save">保存</el-button>
    </div>

    <!-- ============ 添加供应商对话框 ============ -->
    <el-dialog v-model="providerDialogVisible" title="添加供应商" width="560px" align-center>
      <div class="settings__dialog">
        <div class="settings__dialog-field">
          <span class="settings__sub-label">预置模板</span>
          <el-select
            v-model="providerDraft.templateKey"
            placeholder="选一个快速填充（也可直接手填）"
            class="settings__dialog-select"
            @change="applyTemplate"
          >
            <el-option
              v-for="template in usableTemplates"
              :key="template.name"
              :value="template.key || template.name"
              :label="template.exists ? `${template.name}（已存在，将覆盖）` : template.name"
            />
          </el-select>
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">供应商名称</span>
          <el-input v-model="providerDraft.name" placeholder="如 ZhipuGLM（同时作为配置文件里的键）" />
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">基地址</span>
          <el-input v-model="providerDraft.baseUrl" placeholder="OpenAI 兼容端点，如 https://open.bigmodel.cn/api/paas/v4/" />
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">模型名称</span>
          <el-input v-model="providerDraft.model" placeholder="如 glm-4-plus" />
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">API Key</span>
          <el-input
            v-model="providerDraft.apiKey"
            type="password"
            show-password
            placeholder="可留空，之后再填"
          />
        </div>
      </div>

      <template #footer>
        <el-button @click="providerDialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="providerSaving" @click="saveNewProvider">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.settings {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.settings__bar {
  flex-shrink: 0;
}

.settings__bar-inner {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.settings__title {
  font-size: 15px;
  font-weight: 600;
}

.settings__hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  max-width: 40ch;
}

.settings__spacer {
  flex: 1 1 0;
  min-width: 0;
}

.settings__body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.settings__card {
  /* 🔴 禁止卡片在 flex 列里被压缩：内容超出视口时由 .settings__body 统一滚动。
     不加这条，卡片会被 flex 压扁 —— 表现为 card body 出现内部滚动条、
     折叠卡标题被裁掉一截。 */
  flex-shrink: 0;

  :deep(> .el-card__header) {
    padding: 0;
  }

  /* padding 放在 .settings__rows 而不是 el-card__body：
     折叠后 rows 是 display:none，卡片就只剩标题栏，不会留一条空白底边 */
  :deep(> .el-card__body) {
    padding: 0;
  }
}

/* 可点击的卡头（折叠开关） */
.settings__head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 14px;
  cursor: pointer;
  user-select: none;

  &:hover {
    background: var(--el-fill-color-light);
  }
}

.settings__caret {
  transition: transform 0.2s ease;
  color: var(--el-text-color-secondary);

  &.is-open {
    transform: rotate(90deg);
  }
}

.settings__card-title {
  font-size: 14px;
  font-weight: 600;
}

.settings__badge {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.settings__rows {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 12px 14px;
}

.settings__row {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 0;

  & + .settings__row {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.settings__row-main {
  flex: 1 1 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.settings__row-label {
  font-size: 13px;
  color: var(--el-text-color-primary);
}

.settings__row-desc {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  line-height: 1.6;
}

.settings__row-value {
  font-size: 13px;
  color: var(--el-text-color-regular);
  margin-left: auto;
}

.settings__link {
  color: var(--el-color-primary);
  text-decoration: none;

  &:hover {
    text-decoration: underline;
  }
}

.settings__add {
  display: flex;
  align-items: center;
  gap: 8px;
  padding-top: 8px;
  border-top: 1px solid var(--el-border-color-lighter);
}

.settings__add-input {
  max-width: 320px;
}

.settings__notice {
  margin-bottom: 10px;
}

/* ---- 工具路径 / 数据库表单块 ---- */

.settings__field-block {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 8px 0;

  & + .settings__field-block {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.settings__field-head {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.settings__inline {
  display: flex;
  gap: 8px;
  align-items: center;

  .el-input {
    flex: 1 1 0;
    min-width: 0;
  }

  &--sub {
    .el-input {
      flex: 1 1 0;
    }
  }
}

.settings__sub-label {
  font-size: 13px;
  color: var(--el-text-color-regular);
  flex-shrink: 0;
  width: 76px;
}

.settings__db-select {
  max-width: 280px;
}

.settings__actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  padding: 8px 0;
}

/* ---- AI 供应商 ---- */

.settings__group-title {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-primary);
  padding: 10px 0 4px;
  border-top: 1px solid var(--el-border-color-lighter);
}

.settings__group-hint {
  font-size: 12px;
  font-weight: 400;
  color: var(--el-text-color-secondary);
}

.settings__provider {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 10px 0;

  & + .settings__provider {
    border-top: 1px dashed var(--el-border-color-lighter);
  }
}

.settings__provider-head {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.settings__provider-name {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.settings__key-input {
  font-family: var(--yd-font-mono, monospace);
}

.settings__test-result {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  padding-left: 4px;
}

/* ---- 关于 ---- */

.settings__sponsor {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px 0;
}

.settings__sponsor-qr {
  display: flex;
  gap: 16px;

  img {
    width: 128px;
    height: auto;
    border-radius: 6px;
    border: 1px solid var(--el-border-color-lighter);
  }
}

/* ---- 对话框 ---- */

.settings__dialog {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.settings__dialog-field {
  display: flex;
  align-items: center;
  gap: 10px;

  .el-input,
  .el-select {
    flex: 1 1 0;
    min-width: 0;
  }
}

.settings__dialog-select {
  width: 100%;
}

/* ---- 底栏 ---- */

.settings__footer {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 14px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background: var(--el-fill-color-lighter);
}

.settings__footer-hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--yd-font-mono, monospace);
}
</style>
