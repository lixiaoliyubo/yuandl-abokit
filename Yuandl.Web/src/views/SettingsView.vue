<script setup lang="ts">
/**
 * 应用设置 —— 新增页（旧工程没有对应页面）。
 * ----------------------------------------------------------------------------
 * ## 为什么要有这一页
 * 后续多个页面都要"写配置"（`.workbuddy` 需求卡里已登记的：默认输出目录、日志级别、
 * 各工具的持久偏好…）。如果没有一个统一落点，每个页面都会自己挑一处存
 * （localStorage / 远程库 / 各自的 json），最后没人说得清"这个开关到底存在哪"。
 *
 * 本页确立**配置的唯一落点与唯一读写通道**：
 *   - 落点：与 exe 同目录的 `appsettings.json`（宿主侧 `Services/Config/AppSettingsStore`）；
 *   - 通道：`native.GetAppSettings` / `native.SaveAppSettings`（前端只走这两个）。
 *
 * ## 能力边界（刻意收窄，见宿主 `NativeBridge.Settings.cs`）
 * | 段 | 读 | 写 |
 * | --- | --- | --- |
 * | `App` / `Features` | ✅ 整树 | ✅ 合并写 |
 * | `Database` / `AiApiKeys` | ⚠️ **仅脱敏快照**（配没配 + `ab****yz`） | ❌ 拒绝（须手工编辑文件） |
 *
 * 🔴 敏感段不在前端可见范围里 —— 那不是"还没做"，而是**设计**：数据库连接串里是明文口令，
 * AI 段里是三把 API Key，把它们送进渲染进程等于把密钥暴露给任何一段注入脚本。
 *
 * ## 当前可编辑项
 * 本页先落地三组**通用**设置（都是"应用级、与具体工具无关"的开关），
 * `Features` 段留作后续按需扩展（新工具加自己的开关时，往这里加一项即可，
 * 不必再动宿主 —— 宿主只做白名单段的整树合并，不认识具体键）。
 */

import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'

import { hostApi, isDomainAvailable } from '@/api/host'
import type { AppSettingsResult, MaskedSettingSection } from '@/types/host'

const nativeBridgeAvailable = isDomainAvailable('native')

/* -------------------------------------------------------------------------- */
/* 状态                                                                         */
/* -------------------------------------------------------------------------- */

const loading = ref(false)
const saving = ref(false)

/** 宿主回报的配置快照（路径、是否存在、脱敏段、数据库状态）。 */
const settings = ref<AppSettingsResult | null>(null)

/**
 * **可编辑**的设置项 —— 前端持有的表单模型。
 *
 * 🔴 每次保存都是「改哪项提交哪项」而不是"整棵 `App` 段回写"：
 * 整段回写会把用户手工加进 `App` 段的其它键**抹掉**（宿主是合并语义，
 * 但前端若提交一个不完整的对象，那些键就没了 —— 因为合并是**按段替换**）。
 */
const appSettings = ref({
  /** 启动时是否恢复上次的页面（宿主侧 MainWindow 消费） */
  restoreLastRoute: true,
  /** 隐藏到托盘而非退出（与现有 HardRule 一致，这里只做可见化，暂不允许关掉） */
  minimizeToTrayOnClose: true,
  /** 是否记录诊断日志（`startup-status.txt` / 桥接消息日志） */
  enableDiagnostics: true,
})

/** `Features` 段的自由键值（后续工具扩展用；本页只做展示与手工增删）。 */
const featureFlags = ref<Array<{ key: string; value: boolean }>>([])
const newFeatureKey = ref('')

/** 敏感段快照。 */
const sensitiveSections = computed<MaskedSettingSection[]>(() => settings.value?.sensitive ?? [])

/** 数据库状态。 */
const database = computed(() => settings.value?.database ?? null)

/** 配置文件路径（长路径，界面上要能复制）。 */
const configPath = computed(() => settings.value?.path ?? '')

/** 用于展示的可读 provider（空值兜底）。 */
const dbProvider = computed(() => {
  const db = database.value
  if (!db) {
    return '—'
  }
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
    const result = await hostApi.native.getAppSettings()
    settings.value = result

    // 把 `App` 段里的已知键回填到表单（未知键**不动**：它们留在宿主侧的树里，
    // 我们只在保存时提交自己负责的那几个键）
    const app = (result.sections.App ?? {}) as Record<string, unknown>
    if (typeof app.restoreLastRoute === 'boolean') {
      appSettings.value.restoreLastRoute = app.restoreLastRoute
    }
    if (typeof app.minimizeToTrayOnClose === 'boolean') {
      appSettings.value.minimizeToTrayOnClose = app.minimizeToTrayOnClose
    }
    if (typeof app.enableDiagnostics === 'boolean') {
      appSettings.value.enableDiagnostics = app.enableDiagnostics
    }

    // `Features` 段：把布尔键读成可编辑列表（非布尔键保留在树里，不在此展示）
    const features = (result.sections.Features ?? {}) as Record<string, unknown>
    featureFlags.value = Object.entries(features)
      .filter(([, value]) => typeof value === 'boolean')
      .map(([key, value]) => ({ key, value: value as boolean }))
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

/**
 * 保存。
 *
 * 🔴 只提交本页负责的键 —— 见 `appSettings` 的注释：宿主是**按段替换**的合并语义，
 * 提交一个不完整的 `App` 对象会把用户手工加的其它键抹掉。
 */
async function save(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用，设置需要桌面宿主')
    return
  }

  saving.value = true
  try {
    // App 段：只带本页认识的那几个键。宿主按段合并 —— 这里刻意**不**提交整个 App 段，
    // 而是读回宿主侧现有的 App 段再叠加我们的键，这样用户手工加的键不会丢。
    const existingApp = (settings.value?.sections.App ?? {}) as Record<string, unknown>
    const mergedApp = {
      ...existingApp,
      restoreLastRoute: appSettings.value.restoreLastRoute,
      minimizeToTrayOnClose: appSettings.value.minimizeToTrayOnClose,
      enableDiagnostics: appSettings.value.enableDiagnostics,
    }

    // Features 段：把现有段 + 列表里的布尔项合并（非布尔键保留）
    const existingFeatures = (settings.value?.sections.Features ?? {}) as Record<string, unknown>
    const mergedFeatures: Record<string, unknown> = { ...existingFeatures }
    for (const flag of featureFlags.value) {
      const key = flag.key.trim()
      if (key.length > 0) {
        mergedFeatures[key] = flag.value
      }
    }

    const result = await hostApi.native.saveAppSettings({
      App: mergedApp,
      Features: mergedFeatures,
    })

    if (result.applied.length === 0) {
      ElMessage.warning('没有可写入的配置段')
      return
    }

    ElMessage.success(`设置已保存（${result.applied.join('、')}）`)
    await loadSettings()
  } catch (cause: unknown) {
    ElMessage.error(`保存设置失败：${messageOf(cause)}`)
  } finally {
    saving.value = false
  }
}

/** 新增一个功能开关（只加进表单，保存时才落盘）。 */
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

/** 从表单移除一个开关（保存时该键**不会**从文件里删掉 —— 合并语义不回删键）。 */
function removeFeatureFlag(key: string): void {
  featureFlags.value = featureFlags.value.filter((flag) => flag.key !== key)
}

/** 在资源管理器中定位配置文件。 */
async function openConfigFile(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }

  try {
    await hostApi.native.openAppSettingsFile()
  } catch (cause: unknown) {
    ElMessage.error(`打开失败：${messageOf(cause)}`)
  }
}

/** 复制配置文件路径。 */
async function copyPath(): Promise<void> {
  if (configPath.value.length === 0) {
    return
  }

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

      <el-card shadow="never" class="settings__card settings__card--readonly">
        <template #header>
          <span class="settings__card-title">敏感配置（只读）</span>
          <el-tag size="small" type="warning" effect="plain">不经过前端</el-tag>
        </template>

        <el-alert
          type="info"
          :closable="false"
          show-icon
          class="settings__notice"
          title="以下内容含明文口令与密钥，宿主只向前端暴露脱敏掩码"
          description="要修改它们，请点上方「打开所在目录」手工编辑 appsettings.json —— 让密钥进入渲染进程会把它暴露给任何一段注入脚本。"
        />

        <div class="settings__rows">
          <div v-for="section in sensitiveSections" :key="section.name" class="settings__sensitive">
            <div class="settings__sensitive-head">
              <span class="mono settings__row-label">{{ section.name }}</span>
              <el-tag
                size="small"
                :type="section.configured ? 'success' : 'danger'"
                effect="plain"
              >
                {{ section.configured ? '已配置' : '未配置' }}
              </el-tag>
            </div>

            <div v-if="section.entries.length === 0" class="settings__row-desc">（无条目）</div>
            <div v-else class="settings__sensitive-entries">
              <div v-for="entry in section.entries" :key="entry.key" class="settings__sensitive-entry">
                <span class="settings__row-desc">{{ entry.key }}</span>
                <code class="mono">{{ entry.masked || '（空）' }}</code>
              </div>
            </div>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card settings__card--readonly">
        <template #header>
          <span class="settings__card-title">数据库连接</span>
          <el-tag
            size="small"
            :type="database?.configured ? 'success' : 'danger'"
            effect="plain"
          >
            {{ database?.configured ? '已连接' : '未配置' }}
          </el-tag>
        </template>

        <div class="settings__rows">
          <div class="settings__row">
            <span class="settings__row-label">类型</span>
            <span class="settings__row-value">{{ dbProvider }}</span>
          </div>
          <div class="settings__row">
            <span class="settings__row-label">目标</span>
            <span class="settings__row-value">{{ database?.description || '—' }}</span>
          </div>
          <div class="settings__row">
            <span class="settings__row-label">来源</span>
            <span class="settings__row-value">{{ database?.source || '—' }}</span>
          </div>
          <el-alert
            v-if="database && !database.configured"
            type="warning"
            :closable="false"
            show-icon
            :title="database.problem || '数据库未配置'"
          />
        </div>
      </el-card>
    </div>

    <div class="settings__footer">
      <span class="settings__footer-hint">
        {{ settings?.exists ? '保存会合并写入现有文件' : '文件尚不存在，保存后会新建' }}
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

.settings__sensitive {
  padding: 8px 0;
  display: flex;
  flex-direction: column;
  gap: 6px;

  & + .settings__sensitive {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.settings__sensitive-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.settings__sensitive-entries {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding-left: 4px;
}

.settings__sensitive-entry {
  display: flex;
  align-items: center;
  gap: 12px;
  font-size: 12px;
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
