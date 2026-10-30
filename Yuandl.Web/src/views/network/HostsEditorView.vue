<script setup lang="ts">

/**
 * Hosts 文件编辑器 —— 解析条目表格编辑（行级生效开关）+ 原文视图 + 保存 + flushdns
 * 保存由宿主完成：管理员直写；否则落临时文件 + UAC copy（用户确认授权）
 */
import { ref, computed, onMounted } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { Check, Delete, DocumentChecked, MagicStick, Plus, RefreshRight, View } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { HostCallError } from '@/api/bridge'
import type { HostsProfileDto, HostsReadResult } from '@/types/host'
defineOptions({ name: "debugging-hosts-editor" });

const { t } = useI18n()

interface HostsEntry {
  key: number
  /** 是否生效（false = 行前有 #，但结构仍有效） */
  enabled: boolean
  ip: string
  domain: string
  /** 行尾注释 */
  comment: string
}

const nativeBridgeAvailable = isDomainAvailable('native')
const raw = ref<HostsReadResult | null>(null)
const loading = ref(false)
const entries = ref<HostsEntry[]>([])
const comments = ref<string[]>([]) // 顶层注释/空行等非条目行按序保留
let keySeq = 1

// ---- 解析 / 序列化 ----
const ENTRY_RE = /^#?\s*([0-9a-fA-F.:]+)\s+([^\s#]+)\s*(?:#\s*(.*))?$/

/** 解析主机。 */
function parseHosts(text: string): void {
  entries.value = []
  comments.value = []
  for (const line of text.split(/\r?\n/)) {
    // 🔴 变量名别叫 `t` —— 会遮蔽 useI18n() 的 `t`，导致翻译失效
    const trimmed = line.trim()
    if (!trimmed) {
      comments.value.push('')
      continue
    }
    // 生效条目：非 # 开头；停用条目：# 开头但去掉后仍是 IP+域名结构
    const tryLine = trimmed.startsWith('#') ? trimmed.slice(1).trim() : trimmed
    const m = ENTRY_RE.exec(tryLine)
    if (m && /^[0-9a-fA-F.:]+$/.test(m[1]!)) {
      entries.value.push({
        key: keySeq++,
        enabled: !trimmed.startsWith('#'),
        ip: m[1]!,
        domain: m[2]!,
        comment: m[3] ?? '',
      })
    } else {
      comments.value.push(line)
    }
  }
}

/** 序列化。 */
function serialize(): string {
  const lines: string[] = [...comments.value]
  for (const e of entries.value) {
    if (!e.ip.trim() || !e.domain.trim()) continue
    const body = `${e.ip.trim()}\t${e.domain.trim()}${e.comment.trim() ? ' # ' + e.comment.trim() : ''}`
    lines.push(e.enabled ? body : `# ${body}`)
  }
  return lines.join('\r\n') + '\r\n'
}

const activeCount = computed(() => entries.value.filter((e) => e.enabled && e.ip && e.domain).length)

/** 加载内容。 */
async function load(): Promise<void> {
  if (!nativeBridgeAvailable) return
  loading.value = true
  try {
    raw.value = await hostApi.native.hostsRead()
    parseHosts(raw.value.content)
  } catch (e) {
    ElMessage.error(t('pages.hostsEditor.errRead', { msg: (e as Error).message }))
  } finally {
    loading.value = false
  }
}

/** 添加条目。 */
function addEntry(): void {
  entries.value.push({ key: keySeq++, enabled: true, ip: '127.0.0.1', domain: '', comment: '' })
}

/** 保存结果。 */
async function save(): Promise<void> {
  if (!raw.value) return
  const content = serialize()
  try {
    await ElMessageBox.confirm(
      t('pages.hostsEditor.confirmBody', { path: raw.value.path, count: activeCount.value }),
      t('pages.hostsEditor.confirmTitle'),
      {
        confirmButtonText: t('pages.hostsEditor.confirmOk'),
        cancelButtonText: t('pages.hostsEditor.confirmCancel'),
        type: 'warning',
      },
    )
  } catch {
    return
  }
  try {
    const r = await hostApi.native.hostsWrite(content, true)
    if (r.flushError) ElMessage.warning(t('pages.hostsEditor.warnFlush', { msg: r.flushError }))
    else ElMessage.success(r.flushed ? t('pages.hostsEditor.successFlushed') : t('pages.hostsEditor.successSaved'))
    await load()
  } catch (e) {
    ElMessage.error(t('pages.hostsEditor.errSave', { msg: (e as Error).message }))
  }
}

/** 删除条目。 */
function deleteEntry(key: number): void {
  entries.value = entries.value.filter((e) => e.key !== key)
}

/* -------------------------------------------------------------------------- */
/* 方案（清单 ⑧.69）                                                           */
/* -------------------------------------------------------------------------- */

const profiles = ref<HostsProfileDto[]>([])
/** 当前选中的方案主键（null = 未选） */
const profileId = ref<number | null>(null)
const profileBusy = ref(false)
/** 方案表还没建（远程库未执行 DDL）—— 列表区给一条可操作的提示，而不是反复弹错 */
const profileTableMissing = ref(false)

/** 当前选中的方案 */
const selectedProfile = computed<HostsProfileDto | null>(
  () => profiles.value.find((item) => item.id === profileId.value) ?? null,
)

/**
 * 方案保存时间的显示格式（`YYYY-MM-DD HH:mm`）。
 *
 * 🔴 手写补零而不用 `toLocaleString()`：后者受运行环境区域设置影响，
 * 同一份时间在中文 / 英文系统上格式不同，截图巡检会「看起来像两个功能」。
 */
function formatSavedAt(ms: number): string {
  if (!ms) return ''
  const d = new Date(ms)
  const p = (n: number): string => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`
}

/** 默认方案名（`hosts-20261029-1405`，同一天多次保存不互相覆盖）。 */
function defaultProfileName(): string {
  const d = new Date()
  const p = (n: number): string => String(n).padStart(2, '0')
  return `hosts-${d.getFullYear()}${p(d.getMonth() + 1)}${p(d.getDate())}-${p(d.getHours())}${p(d.getMinutes())}`
}

/** 读取方案列表。 */
async function loadProfiles(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const result = await hostApi.native.hostsListProfiles()
    profiles.value = result.items
    profileTableMissing.value = false
    // 选中的方案被别处删掉了 → 清空选中，避免按钮点在已不存在的行上
    if (profileId.value !== null && !profiles.value.some((item) => item.id === profileId.value)) {
      profileId.value = null
    }
  } catch (e) {
    // 🔴 表未建是「环境未就绪」，不是操作失败：不弹 toast，改成卡片内提示 + 建表脚本路径
    if (e instanceof HostCallError && (e.code === 'UnknownTable' || e.code === 'DbNotConfigured')) {
      profileTableMissing.value = true
      profiles.value = []
      return
    }
    ElMessage.error(
      t('pages.hostsEditor.errProfileList', { msg: (e as Error).message }),
    )
  }
}

/** 把当前 hosts 存为方案。 */
async function saveProfile(): Promise<void> {
  if (!nativeBridgeAvailable) return
  let name = ''
  try {
    const result = await ElMessageBox.prompt(
      t('pages.hostsEditor.profileSaveBody'),
      t('pages.hostsEditor.profileSaveTitle'),
      {
        confirmButtonText: t('pages.hostsEditor.confirmOk'),
        cancelButtonText: t('pages.hostsEditor.confirmCancel'),
        // 🔴 始终预填新的时间戳名，**不预填选中方案名**：
        //    预填选中名 → 用户点「存为方案」顺手回车就把原快照冲掉了，且不可撤销。
        //    要覆盖就在名称里手动敲成一样（弹窗正文已说明「同名会覆盖」）。
        inputValue: defaultProfileName(),
        inputPattern: /^[\w.\-\u4e00-\u9fa5 ]{1,64}$/,
        inputErrorMessage: t('pages.hostsEditor.errors.profileNameInvalid'),
      },
    )
    name = result.value.trim()
  } catch {
    return
  }

  profileBusy.value = true
  try {
    const result = await hostApi.native.hostsSaveProfile(name)
    ElMessage.success(
      t(result.updated ? 'pages.hostsEditor.profileOverwritten' : 'pages.hostsEditor.profileSaved', {
        name: result.name,
        count: result.activeCount,
      }),
    )
    profileId.value = result.id
    await loadProfiles()
  } catch (e) {
    ElMessage.error(
      t('pages.hostsEditor.errProfileSave', { msg: (e as Error).message }),
    )
  } finally {
    profileBusy.value = false
  }
}

/** 应用选中方案（覆盖 hosts + 刷新 DNS）。 */
async function applyProfile(): Promise<void> {
  const item = selectedProfile.value
  if (!item) return
  try {
    await ElMessageBox.confirm(
      t('pages.hostsEditor.profileApplyBody', { name: item.name }),
      t('pages.hostsEditor.profileApplyTitle'),
      {
        confirmButtonText: t('pages.hostsEditor.profileApply'),
        cancelButtonText: t('pages.hostsEditor.confirmCancel'),
        type: 'warning',
      },
    )
  } catch {
    return
  }

  profileBusy.value = true
  try {
    const result = await hostApi.native.hostsApplyProfile(item.id, true)
    if (result.flushError) {
      ElMessage.warning(
        t('pages.hostsEditor.warnFlush', { msg: result.flushError }),
      )
    } else {
      ElMessage.success(
        t('pages.hostsEditor.profileApplied', {
          name: result.name,
          count: result.activeCount,
        }),
      )
    }
    await load()
    await loadProfiles()
  } catch (e) {
    ElMessage.error(
      t('pages.hostsEditor.errProfileApply', { msg: (e as Error).message }),
    )
  } finally {
    profileBusy.value = false
  }
}

/** 删除选中方案。 */
async function removeProfile(): Promise<void> {
  const item = selectedProfile.value
  if (!item) return
  try {
    await ElMessageBox.confirm(
      t('pages.hostsEditor.profileDeleteBody', { name: item.name }),
      t('pages.hostsEditor.profileDeleteTitle'),
      {
        confirmButtonText: t('pages.hostsEditor.profileDelete'),
        cancelButtonText: t('pages.hostsEditor.confirmCancel'),
        type: 'warning',
      },
    )
  } catch {
    return
  }

  profileBusy.value = true
  try {
    await hostApi.native.hostsDeleteProfile(item.id)
    ElMessage.success(t('pages.hostsEditor.profileDeleted', { name: item.name }))
    profileId.value = null
    await loadProfiles()
  } catch (e) {
    ElMessage.error(
      t('pages.hostsEditor.errProfileDelete', { msg: (e as Error).message }),
    )
  } finally {
    profileBusy.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 方案预览（清单 ⑧.69 的「取」：列表不背全文，点预览才取一次）                  */
/* -------------------------------------------------------------------------- */

const previewVisible = ref(false)
const previewBusy = ref(false)
/** 预览弹窗里展示的方案名与全文 */
const previewName = ref('')
const previewContent = ref('')

/** 预览选中方案的原文。 */
async function previewProfile(): Promise<void> {
  const item = selectedProfile.value
  if (!item) return
  previewBusy.value = true
  try {
    const result = await hostApi.native.hostsReadProfile(item.id)
    previewName.value = result.name
    previewContent.value = result.content
    previewVisible.value = true
  } catch (e) {
    ElMessage.error(
      t('pages.hostsEditor.errProfileRead', { msg: (e as Error).message }),
    )
  } finally {
    previewBusy.value = false
  }
}

onMounted(() => {
  void load()
  void loadProfiles()
})
</script>

<template>
  <div class="hosts-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button :icon="RefreshRight" :loading="loading" @click="load">{{ t('pages.hostsEditor.reload') }}</el-button>
        <el-button type="primary" :icon="Plus" @click="addEntry">{{ t('pages.hostsEditor.addMapping') }}</el-button>
        <el-tag :type="raw?.writable ? 'success' : 'warning'" size="small">
          {{ raw?.writable ? t('pages.hostsEditor.tagWritable') : t('pages.hostsEditor.tagUac') }}
        </el-tag>
        <span class="dim">{{ raw?.path }}</span>
        <span class="count">{{ t('pages.hostsEditor.activeCount', { active: activeCount, total: entries.length }) }}</span>
        <el-button type="warning" class="save-btn" :icon="DocumentChecked" @click="save">{{ t('pages.hostsEditor.saveAndFlush') }}</el-button>
      </div>
    </el-card>

    <!-- ── 方案：把整份 hosts 存成命名快照，一键切回（清单 ⑧.69）── -->
    <el-card shadow="never" class="profiles-card">
      <div class="profiles">
        <span class="profiles-title">{{ t('pages.hostsEditor.profileTitle') }}</span>
        <el-select
          v-model="profileId"
          class="profile-select"
          clearable
          :placeholder="
            profiles.length
              ? t('pages.hostsEditor.profilePlaceholder')
              : t('pages.hostsEditor.profileEmpty')
          "
        >
          <el-option
            v-for="item in profiles"
            :key="item.id"
            :label="item.name"
            :value="item.id"
          >
            <div class="profile-opt">
              <span class="profile-opt-name">{{ item.name }}</span>
              <span class="profile-opt-meta">
                {{
                  t('pages.hostsEditor.profileMeta', {
                    active: item.activeCount,
                    lines: item.lines,
                  })
                }}
              </span>
              <span class="profile-opt-time">
                {{
                  t('pages.hostsEditor.profileSavedAt', {
                    time: formatSavedAt(item.savedAtMs),
                  })
                }}
              </span>
            </div>
          </el-option>
        </el-select>
        <el-button size="default" :loading="profileBusy" :icon="DocumentChecked" @click="saveProfile">
          {{ t('pages.hostsEditor.profileSave') }}
        </el-button>
        <el-button
          type="primary"
          plain
          :disabled="!profileId"
          :loading="profileBusy"
          :icon="Check"
          @click="applyProfile"
        >
          {{ t('pages.hostsEditor.profileApply') }}
        </el-button>
        <el-button
          :disabled="!profileId"
          :loading="previewBusy"
          :icon="View"
          @click="previewProfile"
        >
          {{ t('pages.hostsEditor.profilePreview') }}
        </el-button>
        <el-button
          type="danger"
          plain
          :icon="Delete"
          :disabled="!profileId"
          :loading="profileBusy"
          @click="removeProfile"
        />
        <span
          class="dim profiles-hint"
          :title="t('pages.hostsEditor.profileHint')"
        >
          {{ t('pages.hostsEditor.profileHint') }}
        </span>
      </div>

      <el-alert
        v-if="profileTableMissing"
        class="profiles-missing"
        type="warning"
        :closable="false"
        show-icon
        :title="t('pages.hostsEditor.profileTableMissing')"
      >
        <p class="profiles-missing-hint">
          {{ t('pages.hostsEditor.profileTableMissingHint') }}
        </p>
      </el-alert>
    </el-card>

    <!-- 方案预览：只读，确认内容后再决定是否应用（覆盖是不可撤销的） -->
    <el-dialog
      v-model="previewVisible"
      width="680px"
      append-to-body
      :title="t('pages.hostsEditor.profilePreviewTitle', { name: previewName })"
    >
      <!-- 🔴 样式挂在自渲染的 .preview-body 上：对话框 teleport 到 body，
           直接给 el-dialog 加类再 :deep() 拿不到本组件的 scope 属性 -->
      <div class="preview-body">
        <el-input
          type="textarea"
          :rows="16"
          readonly
          resize="none"
          :placeholder="t('pages.hostsEditor.profilePreviewEmpty')"
          :model-value="previewContent"
        />
      </div>
    </el-dialog>

    <el-card v-if="entries.length" shadow="never" class="entries-card">      <el-table :data="entries" size="default" height="100%" class="entries-table">
        <el-table-column :label="t('pages.hostsEditor.colEnabled')" width="100">
          <template #default="{ row }">
            <el-switch v-model="row.enabled" size="small" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.hostsEditor.colIp')" min-width="160">
          <template #default="{ row }">
            <el-input v-model="row.ip" class="mono" placeholder="127.0.0.1" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.hostsEditor.colDomain')" min-width="220">
          <template #default="{ row }">
            <el-input v-model="row.domain" class="mono" placeholder="dev.example.com" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.hostsEditor.colComment')" min-width="160">
          <template #default="{ row }">
            <el-input v-model="row.comment" :placeholder="t('pages.hostsEditor.commentPlaceholder')" />
          </template>
        </el-table-column>
        <el-table-column width="60" align="right">
          <template #default="{ row }">
            <el-button :icon="Delete" text size="small" type="danger" @click="deleteEntry(row.key)" />
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card shadow="never" class="raw-card">
      <template #header>
        <div class="head">
          <span>{{ t('pages.hostsEditor.rawHeader') }}</span>
          <el-button size="small" :icon="MagicStick" @click="load(); parseHosts(raw?.content ?? '')">{{ t('pages.hostsEditor.rebuildFromRaw') }}</el-button>
        </div>
      </template>
      <el-input v-if="raw" v-model="raw.content" type="textarea" :rows="14" class="mono" spellcheck="false" />
      <el-skeleton v-else :rows="6" animated />
      <div v-if="raw" class="save-raw">
        <el-button type="warning" size="small" :icon="DocumentChecked" @click="save">{{ t('pages.hostsEditor.saveRaw') }}</el-button>
        <span class="dim">{{ t('pages.hostsEditor.rawHint') }}</span>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.hosts-page {
  /*
   * 🔴 自适应铺满：原来只有 flex-direction:column，三个卡片按内容自然高度排，
   *    下面留一大截空白。改成纵向 flex 链：
   *    工具条卡固定高，条目表格卡 flex:1 撑满剩余，原文卡固定高。
   */
  display: flex;
  flex-direction: column;
  gap: 14px;
  height: 100%;
  min-height: 0;
  box-sizing: border-box;
}

/* 条目表撑满剩余高度（:deep 让 el-card body 变成可分配高度的 flex 容器） */
.entries-card {
  flex: 1;
  min-height: 240px;
  overflow: hidden;

  :deep(.el-card__body) {
    height: 100%;
    display: flex;
    flex-direction: column;
    min-height: 0;
    box-sizing: border-box;
  }
}

.entries-table {
  flex: 1;
  min-height: 0;
}

/* 原文卡固定收缩：textarea 6 行左右即可滚动，把空间让给条目表 */
.raw-card {
  flex-shrink: 0;
}

/* 方案卡固定不参与剩余高度分配（条目表才是弹性项） */
.profiles-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.profiles {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.profiles-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
  /* 英文 "Profiles" 比中文窄，给个最小宽度让后面的控件不被推来推去 */
  min-width: 48px;
}

.profile-select {
  width: 240px;
}

.profile-opt {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.profile-opt-name {
  flex: none;
  font-family: Consolas, 'Courier New', monospace;
}

.profile-opt-meta,
.profile-opt-time {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.profile-opt-time {
  margin-left: auto;
  color: var(--el-text-color-placeholder);
}

/* 表未建时的建表提示：占满整行，跟在方案行下面 */
.profiles-missing {
  margin-top: 10px;
}.profiles-missing-hint {
  margin: 4px 0 0;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
}

/* 提示语占剩余宽度，长英文靠省略号收（title 里有全文） */
.profiles-hint {
  flex: 1 1 160px;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* 方案预览：只读等宽，缩进与注释位置看得清 */
.preview-body {
  :deep(.el-textarea__inner) {
    font-family: Consolas, 'Courier New', monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.7;
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;

  .count {
    color: var(--el-text-color-secondary);
    font-size: var(--yd-font-xs);
  }

  .save-btn {
    margin-left: auto;
  }
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: var(--yd-font-xs);
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.save-raw {
  margin-top: 10px;
  display: flex;
  align-items: center;
  gap: 10px;
  /* 英文态提示语比中文长得多，不换行会把按钮挤出可视区 */
  flex-wrap: wrap;
}
</style>
