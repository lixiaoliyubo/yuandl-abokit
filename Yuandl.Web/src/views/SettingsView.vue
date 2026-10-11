<script setup lang="ts">
/**
 * 应用设置 —— 新增页（旧工程没有对应页面）。
 * ----------------------------------------------------------------------------
 * ## 配置的唯一落点与唯一读写通道
 *   - 落点：与 exe 同目录的 `appsettings.json`（宿主侧 `Services/Config/AppSettingsStore`）；
 *   - 通道：`native.GetAppSettings` / `native.SaveAppSettings`（前端只走这两个）。
 *
 * ## 能力边界（v2，见宿主 `NativeBridge.Settings.cs` / `AppSettingsStore`）
 * | 段 | 读 | 写 |
 * | --- | --- | --- |
 * | `App` / `Features` / `Ffmpeg` / `Adb` | ✅ 整树 | ✅ 按键合并 |
 * | `Database` / `AiApiKeys` | ⚠️ **仅脱敏快照**（`ab****yz`） | ✅ 按键合并（写一把 Key 不抹其它） |
 *
 * 🔴 敏感段"可写不可读原值"：改库连接 / AI Key 是正当需求，但明文**只出现在那一次写请求里**，
 * 回读永远是掩码 —— 密钥不进渲染进程这条设计红线没有松动。
 *
 * ## 卡片
 * 通用（App 开关）→ 功能开关（Features）→ 工具路径（Ffmpeg/Adb）→
 * AI 模型配置（四平台 Key + 测试连接）→ 数据库连接（读写 + 测试连接）→ 关于。
 */

import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'

import { hostApi, isDomainAvailable } from '@/api/host'
import type {
  AboutInfo,
  AppSettingsResult,
  DatabaseTestResult,
  MaskedSettingSection,
  ToolPathCheckResult,
} from '@/types/host'

const nativeBridgeAvailable = isDomainAvailable('native')

/* -------------------------------------------------------------------------- */
/* 状态                                                                         */
/* -------------------------------------------------------------------------- */

const loading = ref(false)
const saving = ref(false)

/** 宿主回报的配置快照（路径、是否存在、脱敏段、数据库状态）。 */
const settings = ref<AppSettingsResult | null>(null)

/** 可编辑的 App 开关（只提交本页认识的键，用户手工加的键不抹）。 */
const appSettings = ref({
  restoreLastRoute: true,
  minimizeToTrayOnClose: true,
  enableDiagnostics: true,
})

/** `Features` 段的自由键值。 */
const featureFlags = ref<Array<{ key: string; value: boolean }>>([])
const newFeatureKey = ref('')

/* ---- 工具路径（Ffmpeg / Adb 段） ---- */

const toolPaths = ref({ ffmpeg: '', adb: '' })
const toolChecks = ref<Record<string, ToolPathCheckResult | null>>({ ffmpeg: null, adb: null })
const checkingTool = ref<Record<string, boolean>>({ ffmpeg: false, adb: false })

/** file 域是否可用（浏览按钮的禁用条件）。 */
const fileBridgeAvailable = isDomainAvailable('file')

/* ---- AI 模型配置（AiApiKeys 段，回读只有掩码） ---- */

const AI_PLATFORMS = [
  { name: 'GiteeAI', label: 'Gitee AI' },
  { name: 'DeepSeek', label: 'DeepSeek 深度求索' },
  { name: 'AliyunAI', label: '阿里云百炼（通义）' },
  { name: 'Siliconflow', label: '硅基流动 Siliconflow' },
] as const

/** 每个平台的表单态：要写入的新 Key（空 = 不改）+ 测试状态。 */
const aiForms = ref<Record<string, { key: string; testing: boolean; result: { ok: boolean; message: string; models?: string[] } | null }>>(
  Object.fromEntries(AI_PLATFORMS.map((p) => [p.name, { key: '', testing: false, result: null }])),
)

/* ---- 数据库配置（Database 段，回读只有掩码） ---- */

const DB_PROVIDERS = [
  { value: 'Sqlite', label: 'SQLite（本地文件）' },
  { value: 'MySql', label: 'MySQL / TiDB' },
  { value: 'SqlServer', label: 'SQL Server' },
  { value: 'PostgreSQL', label: 'PostgreSQL' },
] as const

const dbForm = ref({
  provider: 'Sqlite',
  /** 只写不读：空串 = 不改，回读只见掩码 */
  connectionString: '',
  testing: false,
  result: null as DatabaseTestResult | null,
})

/* ---- 关于 ---- */

const about = ref<AboutInfo | null>(null)

/* ---- 通用派生 ---- */

const sensitiveSections = computed<MaskedSettingSection[]>(() => settings.value?.sensitive ?? [])

/** 从脱敏快照取某个敏感键的掩码。 */
function maskedOf(sectionName: string, key: string): string {
  const section = sensitiveSections.value.find((s) => s.name === sectionName)
  return section?.entries.find((e) => e.key === key)?.masked ?? ''
}

function configuredOf(sectionName: string, key: string): boolean {
  const section = sensitiveSections.value.find((s) => s.name === sectionName)
  return section?.entries.find((e) => e.key === key)?.configured ?? false
}

const database = computed(() => settings.value?.database ?? null)
const configPath = computed(() => settings.value?.path ?? '')

const dbProviderLabel = computed(() => {
  const db = database.value
  if (!db) return '—'
  return db.configured ? db.provider : '未配置'
})

/* -------------------------------------------------------------------------- */
/* 载入                                                                         */
/* -------------------------------------------------------------------------- */

async function loadSettings(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }

  loading.value = true
  try {
    const [result, aboutResult] = await Promise.all([
      hostApi.native.getAppSettings(),
      hostApi.native.getAboutInfo().catch(() => null),
    ])
    settings.value = result
    about.value = aboutResult

    const app = (result.sections.App ?? {}) as Record<string, unknown>
    if (typeof app.restoreLastRoute === 'boolean') appSettings.value.restoreLastRoute = app.restoreLastRoute
    if (typeof app.minimizeToTrayOnClose === 'boolean') appSettings.value.minimizeToTrayOnClose = app.minimizeToTrayOnClose
    if (typeof app.enableDiagnostics === 'boolean') appSettings.value.enableDiagnostics = app.enableDiagnostics

    const features = (result.sections.Features ?? {}) as Record<string, unknown>
    featureFlags.value = Object.entries(features)
      .filter(([, value]) => typeof value === 'boolean')
      .map(([key, value]) => ({ key, value: value as boolean }))

    // 工具路径段（明文段，直接回填）
    const ffmpeg = (result.sections.Ffmpeg ?? {}) as Record<string, unknown>
    const adb = (result.sections.Adb ?? {}) as Record<string, unknown>
    toolPaths.value.ffmpeg = typeof ffmpeg.Path === 'string' ? ffmpeg.Path : ''
    toolPaths.value.adb = typeof adb.Path === 'string' ? adb.Path : ''

    // 数据库 provider 回填（连接串不回填 —— 只有掩码）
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

    // 工具路径：按键合并，空串 = 清除该键（用户删掉路径 = 恢复自动探测）
    patch.Ffmpeg = { ...(settings.value?.sections.Ffmpeg ?? {}), Path: toolPaths.value.ffmpeg.trim() || null }
    patch.Adb = { ...(settings.value?.sections.Adb ?? {}), Path: toolPaths.value.adb.trim() || null }

    // AI Keys：只提交填了新值的平台（按键合并 —— 其它平台原值不动）
    const aiPatch: Record<string, unknown> = {}
    let hasAi = false
    for (const platform of AI_PLATFORMS) {
      const form = aiForms.value[platform.name]
      if (form && form.key.trim().length > 0) {
        aiPatch[platform.name] = form.key.trim()
        hasAi = true
      }
    }
    if (hasAi) patch.AiApiKeys = aiPatch

    // 数据库：连接串填了才提交（provider 总是提交 —— 明段合并安全）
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

    // 清掉已写入的密钥输入框（明文不该在内存多留）
    for (const platform of AI_PLATFORMS) {
      const form = aiForms.value[platform.name]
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

/** 浏览选择 exe。 */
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

/** 校验路径（只提示，不落盘 —— 落盘在保存时发生）。 */
async function checkTool(kind: 'ffmpeg' | 'adb'): Promise<void> {
  if (!nativeBridgeAvailable) return

  checkingTool.value[kind] = true
  try {
    toolChecks.value[kind] = await hostApi.native.checkToolPath(kind, toolPaths.value[kind])
  } catch (cause: unknown) {
    ElMessage.error(`校验失败：${messageOf(cause)}`)
  } finally {
    checkingTool.value[kind] = false
  }
}

/* -------------------------------------------------------------------------- */
/* AI 测试连接                                                                  */
/* -------------------------------------------------------------------------- */

/**
 * 测试某平台连通性。填了新 Key 用新 Key 测；否则用已保存的 Key（宿主侧解析）。
 */
async function testAi(platformName: string): Promise<void> {
  const form = aiForms.value[platformName]
  if (!form) return

  form.testing = true
  form.result = null
  try {
    const result = await hostApi.native.testAiConnect(platformName, form.key.trim())
    form.result = { ok: result.ok, message: result.message, models: result.models }
  } catch (cause: unknown) {
    form.result = { ok: false, message: messageOf(cause) }
  } finally {
    form.testing = false
  }
}

/* -------------------------------------------------------------------------- */
/* 数据库测试连接                                                                */
/* -------------------------------------------------------------------------- */

/**
 * 测试数据库连接。填了新连接串用新串测；否则用**当前生效**的配置测
 * （直接读 `database.snapshot` 拿不到原值 —— 此时只能提示先填写）。
 */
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
        <el-button size="small" :disabled="!configPath" @click="copyPath">复制路径</el-button>
        <el-button size="small" @click="openConfigFile">打开所在目录</el-button>
        <el-button size="small" :loading="loading" @click="loadSettings">刷新</el-button>
      </div>
    </el-card>

    <div class="settings__body">
      <el-card shadow="never" class="settings__card">
        <template #header>
          <span class="settings__card-title">通用</span>
          <el-tag size="small" type="info" effect="plain">App</el-tag>
        </template>

        <div class="settings__rows">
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

      <el-card shadow="never" class="settings__card">
        <template #header>
          <span class="settings__card-title">功能开关</span>
          <el-tag size="small" type="info" effect="plain">Features</el-tag>
        </template>

        <div class="settings__rows">
          <el-empty v-if="featureFlags.length === 0" description="还没有功能开关" :image-size="56" />

          <div v-for="flag in featureFlags" :key="flag.key" class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label mono">{{ flag.key }}</span>
            </div>
            <el-switch v-model="flag.value" />
            <el-button size="small" text type="danger" @click="removeFeatureFlag(flag.key)">
              移除
            </el-button>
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

      <el-card shadow="never" class="settings__card">
        <template #header>
          <span class="settings__card-title">工具路径</span>
          <el-tag size="small" type="info" effect="plain">Ffmpeg / Adb</el-tag>
        </template>

        <div class="settings__rows">
          <div class="settings__tool">
            <div class="settings__tool-head">
              <span class="settings__row-label">FFmpeg 路径</span>
              <el-tag
                v-if="toolChecks.ffmpeg"
                size="small"
                :type="toolChecks.ffmpeg.exists && toolChecks.ffmpeg.looksRight !== false ? 'success' : 'danger'"
                effect="plain"
              >
                {{ toolChecks.ffmpeg.message }}
              </el-tag>
              <span v-else class="settings__row-desc">媒体格式转换页用；留空 = 自动探测（exe 同级 → PATH）</span>
            </div>
            <div class="settings__tool-input">
              <el-input
                v-model="toolPaths.ffmpeg"
                placeholder="例如 D:\\tools\\ffmpeg.exe"
                clearable
                @blur="toolPaths.ffmpeg.trim() && checkTool('ffmpeg')"
              />
              <el-button :disabled="!fileBridgeAvailable" @click="browseTool('ffmpeg')">浏览</el-button>
            </div>
          </div>

          <div class="settings__tool">
            <div class="settings__tool-head">
              <span class="settings__row-label">ADB 路径</span>
              <el-tag
                v-if="toolChecks.adb"
                size="small"
                :type="toolChecks.adb.exists && toolChecks.adb.looksRight !== false ? 'success' : 'danger'"
                effect="plain"
              >
                {{ toolChecks.adb.message }}
              </el-tag>
              <span v-else class="settings__row-desc">安卓工具用；留空 = 按 ANDROID_HOME / 常见目录自动探测</span>
            </div>
            <div class="settings__tool-input">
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

      <el-card shadow="never" class="settings__card">
        <template #header>
          <span class="settings__card-title">AI 模型配置</span>
          <el-tag size="small" type="warning" effect="plain">写入后不回读明文</el-tag>
        </template>

        <el-alert
          type="info"
          :closable="false"
          show-icon
          class="settings__notice"
          title="API Key 只写不读：界面显示的是掩码，输入新值后保存即可覆盖"
          description="测试连接走的是模型列表接口，与 AI 助手页同一条链路 —— 测通了就等于那页能用。"
        />

        <div class="settings__rows">
          <div v-for="platform in AI_PLATFORMS" :key="platform.name" class="settings__ai">
            <div class="settings__ai-head">
              <span class="settings__row-label">{{ platform.label }}</span>
              <el-tag
                size="small"
                :type="configuredOf('AiApiKeys', platform.name) ? 'success' : 'danger'"
                effect="plain"
              >
                {{ configuredOf('AiApiKeys', platform.name) ? `已配置 ${maskedOf('AiApiKeys', platform.name)}` : '未配置' }}
              </el-tag>
            </div>

            <div class="settings__ai-input">
              <el-input
                v-model="aiForms[platform.name]!.key"
                type="password"
                show-password
                placeholder="输入新 API Key（留空 = 保持不变）"
                clearable
              />
              <el-button :loading="aiForms[platform.name]!.testing" @click="testAi(platform.name)">
                测试连接
              </el-button>
            </div>

            <div v-if="aiForms[platform.name]!.result" class="settings__ai-result">
              <el-tag size="small" :type="aiForms[platform.name]!.result!.ok ? 'success' : 'danger'" effect="plain">
                {{ aiForms[platform.name]!.result!.ok ? '连通' : '失败' }}
              </el-tag>
              <span class="settings__row-desc">{{ aiForms[platform.name]!.result!.message }}</span>
              <span v-if="aiForms[platform.name]!.result!.models?.length" class="settings__row-desc mono">
                {{ aiForms[platform.name]!.result!.models!.slice(0, 6).join('、') }}
              </span>
            </div>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card">
        <template #header>
          <span class="settings__card-title">数据库配置</span>
          <el-tag
            size="small"
            :type="database?.configured ? 'success' : 'danger'"
            effect="plain"
          >
            {{ database?.configured ? `当前生效：${dbProviderLabel}` : '未配置' }}
          </el-tag>
        </template>

        <el-alert
          type="info"
          :closable="false"
          show-icon
          class="settings__notice"
          title="连接串只写不读：出于安全，已保存的串不会回显，测试与保存都需要填写完整串"
        />

        <div class="settings__rows">
          <div class="settings__tool">
            <div class="settings__tool-head">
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

          <div class="settings__tool">
            <div class="settings__tool-head">
              <span class="settings__row-label">连接串</span>
            </div>
            <el-input
              v-model="dbForm.connectionString"
              type="textarea"
              :rows="3"
              placeholder="例如 SQLite：Data Source=D:\\data\\yuandl.db；MySQL：server=…;Port=…;Database=…;Uid=…;Pwd=…"
            />
          </div>

          <div class="settings__db-actions">
            <el-button :loading="dbForm.testing" :disabled="dbForm.connectionString.trim().length === 0" @click="testDatabase">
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

      <el-card shadow="never" class="settings__card">
        <template #header>
          <span class="settings__card-title">关于</span>
          <el-tag size="small" type="success" effect="plain">{{ about?.license || 'MIT' }}</el-tag>
        </template>

        <div class="settings__rows">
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
          <div class="settings__about-sponsor">
            <span class="settings__row-desc">如果这个工具箱对你有帮助，欢迎赞助支持开发：</span>
            <div class="settings__about-qr">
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
  gap: 12px;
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
  max-width: 46ch;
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
  :deep(> .el-card__header) {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 10px 14px;
  }
}

.settings__card-title {
  font-size: 14px;
  font-weight: 600;
}

.settings__rows {
  display: flex;
  flex-direction: column;
  gap: 4px;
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

/* ---- 工具路径 / 数据库表单行 ---- */

.settings__tool {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 8px 0;

  & + .settings__tool {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.settings__tool-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.settings__tool-input {
  display: flex;
  gap: 8px;

  .el-input {
    flex: 1 1 0;
    min-width: 0;
  }
}

.settings__db-select {
  max-width: 280px;
}

.settings__db-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 0;
}

/* ---- AI 平台行 ---- */

.settings__ai {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 8px 0;

  & + .settings__ai {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.settings__ai-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.settings__ai-input {
  display: flex;
  gap: 8px;

  .el-input {
    flex: 1 1 0;
    min-width: 0;
  }
}

.settings__ai-result {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  padding-left: 4px;
}

/* ---- 关于 ---- */

.settings__about-sponsor {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px 0;
}

.settings__about-qr {
  display: flex;
  gap: 16px;

  img {
    width: 128px;
    height: auto;
    border-radius: 6px;
    border: 1px solid var(--el-border-color-lighter);
  }
}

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
