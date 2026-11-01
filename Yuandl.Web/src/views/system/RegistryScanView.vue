<!--
  工具：注册表扫描（菜单：系统管理）
  路由：/management/registry-scan
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、@/api/bridge、@/api/messages、@/api/web
-->

<script setup lang="ts">

import type { TableInstance } from 'element-plus'
import { CopyDocument, Delete, FolderOpened, Position, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent, formatHostError } from '@/api/bridge'
import { HostMessageNames, type RegistryScanDonePayload, type RegistryScanResultPayload } from '@/api/messages'
import { copyText } from '@/api/web'
import { usePageTask } from '@/composables/usePageTask'
defineOptions({ name: "management-registry-scan" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/registryScan.ts` 的 `registryScan` 命名空间下。
 */
const { t } = useI18n()

/**
 * 注册表扫描
 * 核心是递归扫描注册表 + 关键字匹配（值名/值数据）→ 走桥接
 * （`native.ScanRegistryStart` 异步扫描，结果经消息通道实时回推）。
 *
 * 本轮（#155）补齐旧页缺失的 3 项：
 *   · 「删除选中」：结果表加勾选列 + 表头全选，一次删掉所有勾选值
 *     （对应旧 `OnDeleteSelectedEntries` + `OnToggleSelectAll`）；
 *   · 「定位位置」：regedit 跳到该项（旧地址列右键 `OnOpen`）；
 *   · 「复制地址」：复制完整注册表路径（旧地址列右键 `OnCopyButton`）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const keyword = ref('dotnet-runtime')
const isHkcu = ref(true)
const isHklm = ref(false)
const isHkcr = ref(false)
const isHku = ref(false)
const isRunning = ref(false)

interface ScanEntry {
  /** 注册表键路径（如 `HKEY_LOCAL_MACHINE\SOFTWARE\...`） */
  address: string
  /** 值名称（默认值显示为空串） */
  valueName: string
  /** 值数据（字符串化后的展示文本） */
  valueData: string
}

const results = ref<ScanEntry[]>([])
const tableRef = ref<TableInstance>()
/** 当前勾选的行（批量删除用）。 */
const selected = ref<ScanEntry[]>([])
const deleting = ref(false)

const selectedCount = computed(() => selected.value.length)

let currentTaskId: string | null = null
let unsubscribeResult: (() => void) | null = null
let unsubscribeDone: (() => void) | null = null

onMounted(() => {
  unsubscribeResult = onHostEvent<RegistryScanResultPayload>(HostMessageNames.RegistryScanResult, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) {
      results.value.push({ address: payload.address, valueName: payload.valueName, valueData: payload.valueData })
    }
  })
  unsubscribeDone = onHostEvent<RegistryScanDonePayload>(HostMessageNames.RegistryScanDone, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) {
      currentTaskId = null
      isRunning.value = false
      // 被「停止」中断时不报「扫描完成」：用户自己点的停止，已扫到的部分结果照样保留
      if (payload.cancelled) {
        ElMessage.info(t('pages.registryScan.scanStopped', { count: payload.count }))
      } else {
        ElMessage.success(t('pages.registryScan.scanDone', { count: payload.count }))
      }
    }
  })
})

onBeforeUnmount(() => {
  // 关页面 = 停扫描：宿主侧线程不中断会一直吃 CPU 遍历全表
  void hostApi.native.scanRegistryCancel().catch(() => undefined)
  unsubscribeResult?.()
  unsubscribeDone?.()
})

/**
 * 停止扫描（宿主侧真正中断，不是只断开前端接收）。
 *
 * 幂等、静默：关闭标签页时也会走这里，不该再弹「已停止」。
 * 需要提示的交互（点按钮）走 {@link onStopClick}。
 */
async function stopScan(): Promise<void> {
  isRunning.value = false
  currentTaskId = null
  try {
    await hostApi.native.scanRegistryCancel()
  } catch {
    /* 已结束 */
  }
}

/**
 * 工具栏「停止扫描」按钮：停完给一句反馈。
 *
 * 🔴 不能指望 done 事件来提示 —— stopScan 已把 taskId 清空，宿主回推的 done
 *    匹配不上（那是刻意的：关闭页面时不该弹提示）。所以按钮自己报一声。
 */
async function onStopClick(): Promise<void> {
  await stopScan()
  ElMessage.info(t('pages.registryScan.scanStopped', { count: results.value.length }))
}

/**
 * 扫描在跑 → 登记为页面任务：关闭标签页前必须确认。
 *
 * 🔴 确认后走 {@link stopScan}，宿主 CTS 会让递归遍历立刻退出 ——
 *    否则用户切到别的 tab 再关掉这一页时，后台还会继续扫完整棵注册表树。
 */
usePageTask({
  id: 'registry-scan',
  label: 'pages.registryScan.taskScanning',
  active: computed(() => isRunning.value),
  stop: stopScan,
})

/** 返回选中的 Roots。 */
function selectedRoots(): string[] {
  const roots: string[] = []
  if (isHkcu.value) roots.push('HKCU')
  if (isHklm.value) roots.push('HKLM')
  if (isHkcr.value) roots.push('HKCR')
  if (isHku.value) roots.push('HKU')
  return roots
}

/** 异常转可读文本（宿主错误常带英文原文，原样透出给用户排查） */
function errorText(cause: unknown): string {
  return formatHostError(cause)
}

/** 响应扫描事件。 */
async function onScan(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.registryScan.bridgeUnavailable'))
    return
  }
  if (!keyword.value.trim()) {
    ElMessage.warning(t('pages.registryScan.keywordRequired'))
    return
  }
  if (selectedRoots().length === 0) {
    ElMessage.warning(t('pages.registryScan.rootRequired'))
    return
  }
  results.value = []
  selected.value = []
  isRunning.value = true
  try {
    const r = await hostApi.native.scanRegistryStart(keyword.value.trim(), selectedRoots())
    currentTaskId = r.taskId
  } catch (cause: unknown) {
    isRunning.value = false
    ElMessage.error(t('pages.registryScan.scanFailed', { msg: errorText(cause) }))
  }
}

/** 响应选中项改变事件。 */
function onSelectionChange(rows: ScanEntry[]): void {
  selected.value = rows
}

/** 切换选择全部。 */
function toggleSelectAll(): void {
  tableRef.value?.toggleAllSelection()
}

/** 响应删除事件。 */
async function onDelete(entry: ScanEntry): Promise<void> {
  try {
    await hostApi.native.deleteRegistryValue(entry.address, entry.valueName)
    results.value = results.value.filter((r) => r !== entry)
    ElMessage.success(t('pages.registryScan.deleteOk'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.registryScan.deleteFailed', { msg: errorText(cause) }))
  }
}

/**
 * 批量删除勾选项（旧 `OnDeleteSelectedEntries`）。
 * 说明：逐条调用同一个已验证的 `deleteRegistryValue`，不另开批量桥接方法 ——
 * 一是能精确汇报每条的成败，二是省掉一份需要长期同步的桥接契约；
 * 命中量级（数十~数百）下这点往返开销可忽略。
 */
async function onDeleteSelected(): Promise<void> {
  if (selected.value.length === 0) {
    ElMessage.warning(t('pages.registryScan.selectBeforeDelete'))
    return
  }
  try {
    await ElMessageBox.confirm(
      t('pages.registryScan.confirmDeleteMessage', { count: selected.value.length }),
      t('pages.registryScan.confirmDeleteTitle'),
      { type: 'warning' },
    )
  } catch {
    return
  }

  deleting.value = true
  const targets = [...selected.value]
  const failed: string[] = []
  for (const entry of targets) {
    try {
      await hostApi.native.deleteRegistryValue(entry.address, entry.valueName)
      results.value = results.value.filter((r) => r !== entry)
    } catch (cause: unknown) {
      failed.push(t('pages.registryScan.failedItem', { name: entry.valueName, msg: errorText(cause) }))
    }
  }
  deleting.value = false
  selected.value = []
  tableRef.value?.clearSelection()

  if (failed.length === 0) {
    ElMessage.success(t('pages.registryScan.deletedCount', { count: targets.length }))
  } else {
    ElMessage.warning(
      t('pages.registryScan.deletePartial', {
        ok: targets.length - failed.length,
        failed: failed.length,
        detail: failed[0],
      }),
    )
  }
}

/** 响应定位事件。 */
async function onLocate(entry: ScanEntry): Promise<void> {
  try {
    await hostApi.native.openRegistryLocation(entry.address)
    ElMessage.success(t('pages.registryScan.locateOk'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.registryScan.locateFailed', { msg: errorText(cause) }))
  }
}

/** 响应复制 Address 事件。 */
async function onCopyAddress(entry: ScanEntry): Promise<void> {
  try {
    await copyText(entry.address)
    ElMessage.success(t('pages.registryScan.copyOk'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.registryScan.copyFailed', { msg: errorText(cause) }))
  }
}

/** 响应 More 事件。 */
async function onMore(command: string, row: ScanEntry): Promise<void> {
  switch (command) {
    case 'locate':
      await onLocate(row)
      break
    case 'copy':
      await onCopyAddress(row)
      break
    case 'delete':
      await onDelete(row)
      break
    default:
      break
  }
}
</script>

<template>
  <div class="registry-scan">
    <el-card shadow="never">
      <div class="toolbar">
        <el-input v-model="keyword" :placeholder="$t('pages.registryScan.searchPlaceholder')" class="keyword" />
        <el-checkbox v-model="isHkcu">HKCU</el-checkbox>
        <el-checkbox v-model="isHklm">HKLM</el-checkbox>
        <el-checkbox v-model="isHkcr">HKCR</el-checkbox>
        <el-checkbox v-model="isHku">HKU</el-checkbox>
        <el-button type="primary" :loading="isRunning" :icon="VideoPlay" @click="onScan">
          {{ isRunning ? $t('pages.registryScan.scanning') : $t('pages.registryScan.startScan') }}
        </el-button>
        <el-button v-if="isRunning" plain type="danger" :icon="VideoPause" @click="onStopClick">
          {{ $t('pages.registryScan.stopScan') }}
        </el-button>
      </div>
    </el-card>

    <el-card shadow="never">
      <div class="toolbar">
        <el-button :disabled="selectedCount === 0" :loading="deleting" type="danger" :icon="Delete" @click="onDeleteSelected">
          {{
            selectedCount > 0
              ? $t('pages.registryScan.deleteSelectedCount', { count: selectedCount })
              : $t('pages.registryScan.deleteSelected')
          }}
        </el-button>
        <el-button :disabled="results.length === 0" :icon="FolderOpened" @click="toggleSelectAll">
          {{ $t('pages.registryScan.toggleSelectAll') }}
        </el-button>
        <span class="hint">{{ $t('pages.registryScan.totalCount', { count: results.length }) }}</span>
      </div>
    </el-card>

    <el-table
      ref="tableRef"
      :data="results"
      size="small"
      border
      height="100%"
      row-key="address"
      @selection-change="onSelectionChange"
    >
      <el-table-column type="selection" width="46" />
      <el-table-column :label="$t('pages.registryScan.colValueName')" prop="valueName" width="200" show-overflow-tooltip />
      <el-table-column :label="$t('pages.registryScan.colValueData')" prop="valueData" show-overflow-tooltip />
      <el-table-column :label="$t('pages.registryScan.colAddress')" prop="address" width="320" show-overflow-tooltip />
      <el-table-column :label="$t('pages.registryScan.colActions')" width="110" fixed="right">
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              { command: 'locate', label: $t('pages.registryScan.actionLocate'), icon: Position },
              { command: 'copy', label: $t('pages.registryScan.actionCopyAddress'), icon: CopyDocument },
              { command: 'delete', label: $t('pages.registryScan.actionDelete'), icon: Delete, danger: true, divided: true },
            ]"
            @command="(c: string) => onMore(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>
  </div>
</template>

<style scoped lang="scss">
.registry-scan {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.keyword {
  flex: 1;
  min-width: 200px;
}

.hint {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.registry-scan > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
