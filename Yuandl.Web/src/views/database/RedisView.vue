<script setup lang="ts">
/**
 * Redis 调试客户端（#44）。
 *
 * 结构：
 * - 顶部连接条（主机/端口/密码/库号/TLS）→ `native.RedisConnect`；
 * - 左侧键列表：SCAN 游标分页（不用 KEYS，几十万键的实例会卡死）；
 * - 右侧三个页签：详情 / 编辑（仅 string）/ 命令台。
 *
 * 连接是宿主侧会话资源，页面卸载时主动断开，避免多开页面堆连接池。
 */
import { computed, onBeforeUnmount, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type {
  RedisCommandResultDto,
  RedisConnectResultDto,
  RedisKeyDetailDto,
} from '@/types/host'
import { Connection, CopyDocument, Delete, DocumentChecked, Refresh, VideoPlay } from '@element-plus/icons-vue'
import { copyText } from '@/api/web'
import { usePageTask } from '@/composables/usePageTask'

defineOptions({ name: 'database-redis' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))

/* -------------------------------------------------------------------------- */
/* 连接                                                                        */
/* -------------------------------------------------------------------------- */

const host = ref('127.0.0.1')
const port = ref(6379)
const password = ref('')
const user = ref('')
const database = ref(0)
const ssl = ref(false)

const connecting = ref(false)
const connection = ref<RedisConnectResultDto | null>(null)

/** 建立连接并自动扫第一页 */
async function connect(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.redis.errors.notConnected'))
    return
  }

  connecting.value = true
  try {
    connection.value = await hostApi.native.redisConnect({
      host: host.value.trim(),
      port: port.value,
      password: password.value,
      user: user.value,
      database: database.value,
      ssl: ssl.value,
    })
    keys.value = []
    cursor.value = 0
    finished.value = false
    selectedKey.value = ''
    detail.value = null
    await scan(true)
  } catch (error) {
    connection.value = null
    ElMessage.error(formatHostError(error))
  } finally {
    connecting.value = false
  }
}

/** 断开（幂等） */
async function disconnect(): Promise<void> {
  if (!connection.value) {
    return
  }

  const id = connection.value.connectionId
  connection.value = null
  keys.value = []
  detail.value = null
  selectedKey.value = ''
  try {
    await hostApi.native.redisDisconnect(id)
  } catch {
    // 断开失败不影响界面：宿主侧连接会随超时回收
  }
}

onBeforeUnmount(() => {
  void disconnect()
})

/**
 * 连接已建立 → 登记为页面任务。
 *
 * 🔴 连接是宿主侧会话资源，页面被 keep-alive 缓存时切走不会断开（这是期望行为：
 *    回到页面还能接着用）；但关闭标签页必须有确认 + 显式断开，否则连接池里
 *    会一直挂着一条没人用的连接。
 */
usePageTask({
  id: 'redis-conn',
  label: 'pages.redis.taskConnected',
  active: computed(() => connection.value !== null),
  stop: disconnect,
})

/* -------------------------------------------------------------------------- */
/* 键列表                                                                      */
/* -------------------------------------------------------------------------- */

const pattern = ref('*')
const keys = ref<string[]>([])
const cursor = ref(0)
const finished = ref(false)
const scanning = ref(false)

/**
 * 扫描。
 *
 * @param reset 是否从头开始（换 pattern / 重连时）
 */
async function scan(reset = false): Promise<void> {
  if (!connection.value) {
    return
  }

  scanning.value = true
  try {
    if (reset) {
      keys.value = []
      cursor.value = 0
      finished.value = false
    }

    const result = await hostApi.native.redisScan({
      connectionId: connection.value.connectionId,
      pattern: pattern.value.trim() || '*',
      cursor: cursor.value,
      count: 200,
    })
    // 去重：SCAN 在 rehash 期间可能重复返回同一个键
    const merged = new Set(keys.value)
    for (const key of result.keys) {
      merged.add(key)
    }

    keys.value = [...merged]
    cursor.value = result.nextCursor
    finished.value = result.finished
  } catch (error) {
    ElMessage.error(formatHostError(error))
  } finally {
    scanning.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 键详情                                                                      */
/* -------------------------------------------------------------------------- */

const selectedKey = ref('')
const detail = ref<RedisKeyDetailDto | null>(null)
const detailLoading = ref(false)
const pretty = ref(true)
const activeTab = ref<'detail' | 'edit' | 'console'>('detail')

/** 详情文本：JSON 能解析就给缩进版 */
const displayText = computed(() => {
  const text = detail.value?.text ?? ''
  if (!pretty.value) {
    return text
  }

  const trimmed = text.trim()
  if (!trimmed.startsWith('{') && !trimmed.startsWith('[')) {
    return text
  }

  try {
    return JSON.stringify(JSON.parse(trimmed), null, 2)
  } catch {
    return text
  }
})

/** 选中并读取一个键 */
async function selectKey(key: string): Promise<void> {
  if (!connection.value) {
    return
  }

  selectedKey.value = key
  detailLoading.value = true
  try {
    detail.value = await hostApi.native.redisGet(connection.value.connectionId, key)
    keyDraft.value = key
    valueDraft.value = detail.value.type === 'string' ? detail.value.text : ''
    ttlDraft.value = detail.value.ttlSeconds > 0 ? detail.value.ttlSeconds : 0
  } catch (error) {
    detail.value = null
    ElMessage.error(formatHostError(error))
  } finally {
    detailLoading.value = false
  }
}

/** 删除一个键（详情里的按钮） */
async function removeKey(key: string): Promise<void> {
  if (!connection.value) {
    return
  }

  try {
    await ElMessageBox.confirm(t('pages.redis.deleteConfirm', { key }), {
      type: 'warning',
      confirmButtonText: t('pages.redis.delete'),
      cancelButtonText: t('common.cancel'),
    })
  } catch {
    return
  }

  try {
    const result = await hostApi.native.redisDelete(connection.value.connectionId, [key])
    keys.value = keys.value.filter((item) => item !== key)
    if (selectedKey.value === key) {
      selectedKey.value = ''
      detail.value = null
    }

    ElMessage.success(t('pages.redis.deleted', { count: result.deleted }))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/* -------------------------------------------------------------------------- */
/* 编辑（仅 string）                                                            */
/* -------------------------------------------------------------------------- */

const keyDraft = ref('')
const valueDraft = ref('')
const ttlDraft = ref(0)
const saving = ref(false)

/** 保存：键名变了就是"复制到新键"，否则覆盖 */
async function save(): Promise<void> {
  if (!connection.value) {
    return
  }

  if (!keyDraft.value.trim()) {
    ElMessage.warning(t('pages.redis.errors.keyRequired'))
    return
  }

  saving.value = true
  try {
    await hostApi.native.redisSet({
      connectionId: connection.value.connectionId,
      key: keyDraft.value.trim(),
      value: valueDraft.value,
      ttlSeconds: ttlDraft.value,
    })
    ElMessage.success(t('pages.redis.saved'))
    if (keyDraft.value.trim() === selectedKey.value) {
      await selectKey(selectedKey.value)
    } else {
      await scan(true)
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  } finally {
    saving.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 命令台                                                                      */
/* -------------------------------------------------------------------------- */

interface ConsoleEntry {
  command: string
  text: string
  elapsedMs: number
  isError: boolean
}

const consoleCommand = ref('')
const consoleHistory = ref<ConsoleEntry[]>([])
const running = ref(false)

/** 执行命令 */
async function runCommand(): Promise<void> {
  if (!connection.value) {
    return
  }

  const command = consoleCommand.value.trim()
  if (!command) {
    ElMessage.warning(t('pages.redis.errors.commandRequired'))
    return
  }

  running.value = true
  try {
    const result: RedisCommandResultDto = await hostApi.native.redisCommand(
      connection.value.connectionId,
      command,
    )
    consoleHistory.value.unshift(result)
    consoleHistory.value = consoleHistory.value.slice(0, 50)
    consoleCommand.value = ''
    // 写类命令后刷新键列表
    if (/^(set|del|hset|lpush|sadd|zadd|expire|persist|rename)\b/i.test(command)) {
      await scan(true)
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  } finally {
    running.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 辅助                                                                        */
/* -------------------------------------------------------------------------- */

/** 复制文本 */
async function copyWithToast(text: string): Promise<void> {
  if (!text) {
    return
  }

  try {
    await copyText(text)

    ElMessage.success(t('pages.redis.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** TTL 展示 */
function ttlLabel(seconds: number): string {
  return seconds < 0 ? t('pages.redis.ttlNever') : `${seconds}s`
}
</script>

<template>
  <div class="page">
    <!-- 连接条 -->
    <el-card shadow="never" class="conn-card">
      <div class="conn-row">
        <span class="label">{{ t('pages.redis.host') }}</span>
        <el-input v-model="host" class="w-160" :disabled="!!connection" />
        <span class="label">{{ t('pages.redis.port') }}</span>
        <el-input-number
          v-model="port"
          :min="1"
          :max="65535"
          controls-position="right"
          class="w-120"
          :disabled="!!connection"
        />
        <span class="label">{{ t('pages.redis.password') }}</span>
        <el-input
          v-model="password"
          type="password"
          show-password
          class="w-160"
          :disabled="!!connection"
        />
        <span class="label">{{ t('pages.redis.user') }}</span>
        <el-input v-model="user" class="w-120" :disabled="!!connection" />
        <span class="label">{{ t('pages.redis.database') }}</span>
        <el-input-number
          v-model="database"
          :min="0"
          :max="15"
          controls-position="right"
          class="w-100"
          :disabled="!!connection"
        />
        <el-checkbox v-model="ssl" :disabled="!!connection">{{ t('pages.redis.ssl') }}</el-checkbox>

        <el-button v-if="!connection" type="primary" size="small" :loading="connecting" :icon="Connection" @click="connect">
          {{ connecting ? t('pages.redis.connecting') : t('pages.redis.connect') }}
        </el-button>
        <el-button v-else size="small" :icon="Connection" @click="disconnect">{{ t('pages.redis.disconnect') }}</el-button>
      </div>

      <div v-if="connection" class="conn-meta">
        <el-tag type="success" size="small" disable-transitions>{{ t('pages.redis.connected') }}</el-tag>
        <span class="meta mono">{{ connection.host }}:{{ connection.port }} / db{{ connection.database }}</span>
        <span v-if="connection.version" class="meta mono">v{{ connection.version }}</span>
        <span class="meta">{{ t('pages.redis.latency') }}: {{ connection.latencyMs }} ms</span>
        <span class="meta">{{ t('pages.redis.keyCount') }}: {{ connection.keyCount }}</span>
      </div>
      <div v-else class="conn-meta">
        <el-tag type="info" size="small" disable-transitions>{{ t('pages.redis.disconnected') }}</el-tag>
      </div>
    </el-card>

    <div class="layout">
      <!-- 键列表 -->
      <el-card shadow="never" class="panel key-panel">
        <template #header>
          <div class="pane-head">
            <span class="pane-title">{{ t('pages.redis.keyList') }} ({{ keys.length }})</span>
          </div>
        </template>

        <div class="scan-row">
          <el-input
            v-model="pattern"
            :placeholder="t('pages.redis.patternPlaceholder')"
            :disabled="!connection"
            @keyup.enter="scan(true)"
          />
          <el-button size="small" :loading="scanning" :disabled="!connection" :icon="VideoPlay" @click="scan(true)">
            {{ scanning ? t('pages.redis.scanning') : t('pages.redis.scan') }}
          </el-button>
        </div>

        <div v-if="keys.length === 0" class="empty">{{ t('pages.redis.emptyKeys') }}</div>
        <div v-else class="key-list">
          <div
            v-for="key in keys"
            :key="key"
            class="key-row"
            :class="{ active: key === selectedKey }"
            @click="selectKey(key)"
          >
            <span class="key-name mono" :title="key">{{ key }}</span>
            <el-button link size="small" type="danger" :icon="Delete" @click.stop="removeKey(key)">
              {{ t('pages.redis.delete') }}
            </el-button>
          </div>
        </div>

        <div v-if="!finished && keys.length > 0" class="more-row">
          <el-button size="small" text :loading="scanning" @click="scan(false)">
            {{ t('pages.redis.loadMore') }}
          </el-button>
        </div>
      </el-card>

      <!-- 详情 / 编辑 / 命令台 -->
      <el-card v-loading="detailLoading" shadow="never" class="panel detail-panel">
        <template #header>
          <div class="pane-head">
            <span class="pane-title">{{ selectedKey || t('pages.redis.noneSelected') }}</span>
            <span v-if="detail" class="meta mono">{{ detail.type }} · {{ t('pages.redis.ttl') }}: {{ ttlLabel(detail.ttlSeconds) }}</span>
            <div class="pane-actions">
              <el-button v-if="detail" size="small" text :icon="CopyDocument" @click="copyWithToast(detail.text)">
                {{ t('pages.redis.copy') }}
              </el-button>
              <el-button v-if="detail" size="small" text :icon="Refresh" @click="selectKey(selectedKey)">
                {{ t('pages.redis.refresh') }}
              </el-button>
            </div>
          </div>
        </template>

        <el-tabs v-model="activeTab" class="tabs">
          <el-tab-pane :label="t('pages.redis.tabDetail')" name="detail">
            <div v-if="!detail" class="empty">{{ t('pages.redis.noneSelected') }}</div>
            <template v-else>
              <div class="detail-toolbar">
                <el-checkbox v-model="pretty">{{ t('pages.redis.jsonPretty') }}</el-checkbox>
                <span v-if="detail.truncated" class="hint">{{ t('pages.redis.truncated') }}</span>
                <span class="hint">{{ t('pages.redis.shown') }}: {{ detail.shown }}</span>
              </div>
              <div class="code-wrap">
                <CodeEditor :model-value="displayText" :language="null" readonly />
              </div>
            </template>
          </el-tab-pane>

          <el-tab-pane :label="t('pages.redis.tabEdit')" name="edit">
            <div class="edit-form">
              <div class="form-row">
                <span class="label">{{ t('pages.redis.key') }}</span>
                <el-input v-model="keyDraft" size="small" />
              </div>
              <div class="form-row">
                <span class="label">{{ t('pages.redis.ttlSeconds') }}</span>
                <el-input-number v-model="ttlDraft" size="small" :min="0" :max="86400 * 365" controls-position="right" class="w-160" />
              </div>
              <div class="hint">{{ t('pages.redis.editHint') }}</div>
              <div class="code-wrap edit-value">
                <CodeEditor v-model="valueDraft" :language="null" :placeholder="t('pages.redis.newValue')" />
              </div>
              <div class="form-actions">
                <el-button type="primary" size="small" :loading="saving" :disabled="!connection" :icon="DocumentChecked" @click="save">
                  {{ t('pages.redis.save') }}
                </el-button>
              </div>
            </div>
          </el-tab-pane>

          <el-tab-pane :label="t('pages.redis.tabConsole')" name="console">
            <div class="console">
              <div class="console-input">
                <el-input
                  v-model="consoleCommand"
                  :placeholder="t('pages.redis.consoleInput')"
                  :disabled="!connection"
                  @keyup.enter="runCommand"
                />
                <el-button type="primary" size="small" :loading="running" :disabled="!connection" @click="runCommand">
                  {{ running ? t('pages.redis.running') : t('pages.redis.run') }}
                </el-button>
                <el-button size="small" :disabled="consoleHistory.length === 0" :icon="Delete" @click="consoleHistory = []">
                  {{ t('pages.redis.clearHistory') }}
                </el-button>
              </div>

              <div v-if="consoleHistory.length === 0" class="empty">{{ t('pages.redis.consoleEmpty') }}</div>
              <div v-else class="console-log">
                <div v-for="(entry, index) in consoleHistory" :key="index" class="console-entry">
                  <div class="console-head">
                    <span class="mono cmd">&gt; {{ entry.command }}</span>
                    <span class="hint">{{ t('pages.redis.elapsed', { ms: entry.elapsedMs }) }}</span>
                  </div>
                  <pre class="console-text mono" :class="{ error: entry.isError }">{{ entry.text }}</pre>
                </div>
              </div>
            </div>
          </el-tab-pane>
        </el-tabs>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.conn-card {
  flex: none;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
    padding: var(--yd-space-3) var(--el-card-padding, 16px);
  }
}

.conn-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.conn-meta {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.meta {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.w-100 {
  width: 100px;
}

.w-120 {
  width: 120px;
}

.w-160 {
  width: 160px;
}

.layout {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 320px) minmax(0, 1fr);
  gap: var(--yd-space-3);
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    overflow: hidden;
  }
}

.key-panel {
  :deep(.el-card__body) {
    gap: var(--yd-space-2);
  }
}

.pane-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  min-width: 0;
}

.pane-title {
  font-weight: 600;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.pane-actions {
  margin-left: auto;
  display: flex;
  gap: var(--yd-space-1);
}

.scan-row {
  display: flex;
  gap: var(--yd-space-2);
}

.key-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
}

.key-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  padding: 2px var(--yd-space-2);
  border-bottom: 1px solid var(--el-border-color-lighter);
  cursor: pointer;

  &:last-child {
    border-bottom: none;
  }

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.active {
    background: var(--el-color-primary-light-9);
  }
}

.key-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.more-row {
  display: flex;
  justify-content: center;
}

.detail-panel {
  :deep(.el-card__body) {
    overflow: hidden;
  }
}

.tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-tabs__content) {
    flex: 1;
    min-height: 0;
  }

  :deep(.el-tab-pane) {
    height: 100%;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }
}

.detail-toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  margin-bottom: var(--yd-space-2);
}

.code-wrap {
  flex: 1;
  min-height: 0;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.edit-form {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
  height: 100%;
  min-height: 0;
}

.form-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.edit-value {
  flex: 1;
  min-height: 240px;
}

.form-actions {
  display: flex;
  justify-content: flex-end;
}

.console {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
  height: 100%;
  min-height: 0;
}

.console-input {
  display: flex;
  gap: var(--yd-space-2);
}

.console-log {
  flex: 1;
  min-height: 0;
  overflow: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: var(--yd-space-2);
}

.console-entry {
  border-bottom: 1px solid var(--el-border-color-lighter);
  padding-bottom: var(--yd-space-2);
  margin-bottom: var(--yd-space-2);

  &:last-child {
    border-bottom: none;
    margin-bottom: 0;
    padding-bottom: 0;
  }
}

.console-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  margin-bottom: 4px;
}

.cmd {
  color: var(--el-color-primary);
}

.console-text {
  margin: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  white-space: pre-wrap;
  word-break: break-all;

  &.error {
    color: var(--el-color-danger);
  }
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty {
  margin: auto;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-sm);
}

@media (max-width: 1180px) {
  .layout {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
