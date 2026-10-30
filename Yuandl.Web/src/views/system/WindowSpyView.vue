<script setup lang="ts">
/**
 * 窗口探测器（#49，Spy++ 简版）。
 *
 * 三块信息：顶层窗口列表 → 选中窗口详情 → 控件树。
 * 句柄按字符串发回宿主（`String(handle)`），因为 x64 句柄是 64 位值，
 * 直接当数字往返会在 JS 侧被截断。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type { WindowDetailDto, WindowNodeDto } from '@/types/host'
import { CopyDocument, FolderOpened, Refresh } from '@element-plus/icons-vue'

defineOptions({ name: 'system-window-spy' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const loadingList = ref(false)
const loadingDetail = ref(false)
const windows = ref<WindowNodeDto[]>([])
const selected = ref<WindowNodeDto | null>(null)
const detail = ref<WindowDetailDto | null>(null)
const children = ref<WindowNodeDto[]>([])
const includeInvisible = ref(false)
const includeNoise = ref(false)
const maxDepth = ref(3)
const keyword = ref('')
const picking = ref(false)
const countdown = ref(0)

let countdownTimer: ReturnType<typeof setInterval> | null = null

/** 过滤后的顶层窗口 */
const filteredWindows = computed(() => {
  const text = keyword.value.trim().toLowerCase()
  if (!text) {
    return windows.value
  }

  return windows.value.filter((item) => {
    return (
      item.title.toLowerCase().includes(text) ||
      item.className.toLowerCase().includes(text) ||
      item.processName.toLowerCase().includes(text) ||
      String(item.processId) === text ||
      `0x${item.handle.toString(16)}`.includes(text)
    )
  })
})

/** 句柄显示（十六进制，Spy++ 习惯） */
function hex(handle: number): string {
  return `0x${handle.toString(16).toUpperCase().padStart(8, '0')}`
}

/** 刷新顶层窗口 */
async function refresh(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.windowSpy.hostUnavailable'))
    return
  }

  loadingList.value = true
  try {
    windows.value = await hostApi.native.windowSpyList({
      includeInvisible: includeInvisible.value,
      includeNoise: includeNoise.value,
    })
    if (selected.value) {
      // 刷新后句柄可能已失效，重新定位
      const again = windows.value.find((item) => item.handle === selected.value?.handle)
      if (again) {
        selected.value = again
      }
    }
  } catch (error) {
    ElMessage.error(t('pages.windowSpy.loadFailed', { msg: formatHostError(error) }))
  } finally {
    loadingList.value = false
  }
}

/** 选中一个窗口（拉详情 + 控件树） */
async function select(node: WindowNodeDto): Promise<void> {
  selected.value = node
  loadingDetail.value = true
  detail.value = null
  children.value = []
  try {
    const [info, tree] = await Promise.all([
      hostApi.native.windowSpyInspect(node.handle),
      hostApi.native.windowSpyChildren(node.handle, maxDepth.value),
    ])
    detail.value = info
    children.value = tree
  } catch (error) {
    ElMessage.error(t('pages.windowSpy.inspectFailed', { msg: formatHostError(error) }))
  } finally {
    loadingDetail.value = false
  }
}

/** 只刷新控件树 */
async function reloadChildren(): Promise<void> {
  if (!selected.value) {
    return
  }

  loadingDetail.value = true
  try {
    children.value = await hostApi.native.windowSpyChildren(selected.value.handle, maxDepth.value)
  } catch (error) {
    ElMessage.error(formatHostError(error))
  } finally {
    loadingDetail.value = false
  }
}

/** 倒计时拾取：把鼠标移到目标窗口，3 秒后自动捕获 */
async function pickWindow(): Promise<void> {
  if (!hostAvailable.value || picking.value) {
    return
  }

  picking.value = true
  countdown.value = 3
  countdownTimer = setInterval(() => {
    countdown.value -= 1
    if (countdown.value <= 0 && countdownTimer) {
      clearInterval(countdownTimer)
      countdownTimer = null
    }
  }, 1000)

  await new Promise((resolve) => setTimeout(resolve, 3000))

  try {
    const node = await hostApi.native.windowSpyFromCursor()
    if (!node) {
      ElMessage.warning(t('pages.windowSpy.pickEmpty'))
      return
    }

    await select(node)
    ElMessage.success(t('pages.windowSpy.picked', { className: node.className }))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  } finally {
    picking.value = false
    countdown.value = 0
    if (countdownTimer) {
      clearInterval(countdownTimer)
      countdownTimer = null
    }
  }
}

/** 复制文本 */
async function copy(text: string): Promise<void> {
  if (!text) {
    return
  }

  try {
    await hostApi.native.copyText(text)
    ElMessage.success(t('pages.windowSpy.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 从控件树里选中子窗口（进入下一层） */
async function openChild(node: WindowNodeDto): Promise<void> {
  await select(node)
}

onMounted(() => {
  void refresh()
})
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.windowSpy.title') }}</span>
        <span class="subtitle">{{ t('pages.windowSpy.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-input v-model="keyword" size="small" class="search" :placeholder="t('pages.windowSpy.search')" clearable />
          <el-checkbox v-model="includeInvisible" size="small" @change="refresh">
            {{ t('pages.windowSpy.includeInvisible') }}
          </el-checkbox>
          <el-checkbox v-model="includeNoise" size="small" @change="refresh">
            {{ t('pages.windowSpy.includeNoise') }}
          </el-checkbox>
          <el-button size="small" :loading="picking" :icon="FolderOpened" @click="pickWindow">
            {{ picking ? t('pages.windowSpy.picking', { seconds: countdown }) : t('pages.windowSpy.pick') }}
          </el-button>
          <el-button size="small" type="primary" :loading="loadingList" :icon="Refresh" @click="refresh">
            {{ t('pages.windowSpy.refresh') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="body">
      <!-- 顶层窗口 -->
      <el-card shadow="never" class="list-card" v-loading="loadingList">
        <template #header>
          <div class="card-head">
            <span class="card-title">{{ t('pages.windowSpy.listCard') }}</span>
            <el-tag size="small" type="info" disable-transitions>{{ filteredWindows.length }}</el-tag>
          </div>
        </template>
        <el-table
          :data="filteredWindows"
          size="small"
          stripe
          height="100%"
          highlight-current-row
          @row-click="select"
        >
          <template #empty>
            <div class="empty">{{ t('pages.windowSpy.listEmpty') }}</div>
          </template>
          <el-table-column :label="t('pages.windowSpy.colTitle')" min-width="180" show-overflow-tooltip>
            <template #default="{ row }">
              <span :class="{ muted: !row.title }">{{ row.title || t('pages.windowSpy.noTitle') }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.windowSpy.colClass')" min-width="150" show-overflow-tooltip>
            <template #default="{ row }">
              <span class="mono">{{ row.className }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.windowSpy.colProcess')" width="150" show-overflow-tooltip>
            <template #default="{ row }">
              <span class="proc">{{ row.processName || '—' }}</span>
              <span class="muted pid">({{ row.processId }})</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.windowSpy.colVisible')" width="70">
            <template #default="{ row }">
              <el-tag size="small" :type="row.visible ? 'success' : 'info'" disable-transitions>
                {{ row.visible ? t('pages.windowSpy.yes') : t('pages.windowSpy.no') }}
              </el-tag>
            </template>
          </el-table-column>
        </el-table>
      </el-card>

      <!-- 详情 + 控件树 -->
      <div class="detail-col" v-loading="loadingDetail">
        <el-card shadow="never" class="detail-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.windowSpy.detailCard') }}</span>
              <el-button v-if="detail" size="small" text class="head-right" :icon="CopyDocument" @click="copy(hex(detail.handle))">
                {{ t('pages.windowSpy.copyHandle') }}
              </el-button>
            </div>
          </template>

          <div v-if="!detail" class="empty">{{ t('pages.windowSpy.detailEmpty') }}</div>
          <template v-else>
            <div class="kv-grid">
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldHandle') }}</span>
                <span class="v mono">{{ hex(detail.handle) }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldClass') }}</span>
                <span class="v mono">{{ detail.className }}</span>
              </div>
              <div class="kv wide">
                <span class="k">{{ t('pages.windowSpy.fieldTitle') }}</span>
                <span class="v">{{ detail.title || '—' }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldProcess') }}</span>
                <span class="v">{{ detail.processName || '—' }} ({{ detail.processId }})</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldThread') }}</span>
                <span class="v mono">{{ detail.threadId }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldRect') }}</span>
                <span class="v mono">{{ detail.x }}, {{ detail.y }} · {{ detail.width }}×{{ detail.height }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldControlId') }}</span>
                <span class="v mono">{{ detail.controlId }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldOwner') }}</span>
                <span class="v mono">{{ detail.owner ? hex(detail.owner) : '—' }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldParent') }}</span>
                <span class="v mono">{{ detail.parent ? hex(detail.parent) : '—' }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldRoot') }}</span>
                <span class="v mono">{{ detail.root ? hex(detail.root) : '—' }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldChildCount') }}</span>
                <span class="v">{{ detail.childCount }}</span>
              </div>
              <div class="kv">
                <span class="k">{{ t('pages.windowSpy.fieldEnabled') }}</span>
                <span class="v">{{ detail.enabled ? t('pages.windowSpy.yes') : t('pages.windowSpy.no') }}</span>
              </div>
              <div class="kv wide">
                <span class="k">{{ t('pages.windowSpy.fieldPath') }}</span>
                <span class="v mono ellipsis">{{ detail.processPath || '—' }}</span>
              </div>
            </div>

            <div class="flags">
              <div class="flags-title">{{ t('pages.windowSpy.fieldStyle') }} <span class="mono">{{ detail.styleHex }}</span></div>
              <div class="flag-list">
                <el-tag v-for="flag in detail.styleFlags" :key="flag" size="small" class="flag" disable-transitions>
                  {{ flag }}
                </el-tag>
              </div>
            </div>
          </template>
        </el-card>

        <el-card shadow="never" class="tree-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.windowSpy.treeCard') }}</span>
              <div class="head-right">
                <el-select v-model="maxDepth" size="small" class="depth-select" @change="reloadChildren">
                  <el-option :label="t('pages.windowSpy.depth1')" :value="1" />
                  <el-option :label="t('pages.windowSpy.depth3')" :value="3" />
                  <el-option :label="t('pages.windowSpy.depth6')" :value="6" />
                </el-select>
                <el-tag size="small" type="info" disable-transitions>{{ children.length }}</el-tag>
              </div>
            </div>
          </template>

          <el-table :data="children" size="small" height="100%" @row-dblclick="openChild">
            <template #empty>
              <div class="empty">{{ t('pages.windowSpy.treeEmpty') }}</div>
            </template>
            <el-table-column :label="t('pages.windowSpy.colClass')" min-width="200" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="tree-indent" :style="{ paddingLeft: `${(row.depth - 1) * 12}px` }">
                  <span class="mono">{{ row.className }}</span>
                </span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.windowSpy.colTitle')" min-width="160" show-overflow-tooltip>
              <template #default="{ row }">
                <span :class="{ muted: !row.title }">{{ row.title || '—' }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.windowSpy.fieldHandle')" width="120">
              <template #default="{ row }">
                <span class="mono">{{ hex(row.handle) }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.windowSpy.fieldRect')" width="140">
              <template #default="{ row }">
                <span class="mono">{{ row.x }},{{ row.y }} {{ row.width }}×{{ row.height }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.windowSpy.colChild')" width="70">
              <template #default="{ row }">{{ row.childCount }}</template>
            </el-table-column>
          </el-table>
        </el-card>
      </div>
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

.header-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-3) var(--el-card-padding, 16px);
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.search {
  width: 180px;
}

.body {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 420px) minmax(0, 1fr);
  gap: var(--yd-space-3);
}

.list-card {
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
    min-height: 0;
    padding: var(--yd-space-2) var(--el-card-padding, 16px);
  }
}

.detail-col {
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.detail-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-2) var(--el-card-padding, 16px);
  }
}

.tree-card {
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
    min-height: 0;
    padding: var(--yd-space-2) var(--el-card-padding, 16px);
  }
}

.card-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.card-title {
  font-weight: 600;
}

.head-right {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.depth-select {
  width: 110px;
}

.kv-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--yd-space-2) var(--yd-space-3);
}

.kv {
  display: flex;
  gap: var(--yd-space-2);
  font-size: var(--yd-font-xs);
  min-width: 0;
  align-items: baseline;

  &.wide {
    grid-column: span 3;
  }
}

.k {
  color: var(--el-text-color-secondary);
  white-space: nowrap;
  flex: none;
}

.v {
  color: var(--el-text-color-regular);
  min-width: 0;
}

.ellipsis {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.flags {
  margin-top: var(--yd-space-2);
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.flags-title {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.flag-list {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.flag {
  font-size: 11px;
}

.empty {
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
  padding: var(--yd-space-4) 0;
  text-align: center;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.muted {
  color: var(--el-text-color-placeholder);
}

.pid {
  margin-left: 4px;
}

.proc {
  font-size: var(--yd-font-xs);
}

.tree-indent {
  display: inline-block;
}

@media (max-width: 1280px) {
  .body {
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: minmax(0, 260px) minmax(0, 1fr);
  }

  .kv-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .kv.wide {
    grid-column: span 2;
  }
}
</style>
