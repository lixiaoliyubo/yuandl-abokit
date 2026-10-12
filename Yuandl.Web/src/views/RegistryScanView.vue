<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import type { TableInstance } from 'element-plus'
import { CopyDocument, Delete, Position } from '@element-plus/icons-vue'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import { HostMessageNames, type RegistryScanDonePayload, type RegistryScanResultPayload } from '@/api/messages'

/**
 * 注册表扫描
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Management/RegistryScanPage`（VM 361 行）。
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
  address: string
  valueName: string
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
      ElMessage.success(`扫描完成：共找到 ${payload.count} 项`)
    }
  })
})

onBeforeUnmount(() => {
  unsubscribeResult?.()
  unsubscribeDone?.()
})

function selectedRoots(): string[] {
  const roots: string[] = []
  if (isHkcu.value) roots.push('HKCU')
  if (isHklm.value) roots.push('HKLM')
  if (isHkcr.value) roots.push('HKCR')
  if (isHku.value) roots.push('HKU')
  return roots
}

async function onScan(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (!keyword.value.trim()) {
    ElMessage.warning('请输入要搜索的关键字')
    return
  }
  if (selectedRoots().length === 0) {
    ElMessage.warning('至少选中一个根键')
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
    ElMessage.error(`扫描失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function onSelectionChange(rows: ScanEntry[]): void {
  selected.value = rows
}

/** 表头全选 / 取消全选（旧 `OnToggleSelectAll` 的等价物）。 */
function toggleSelectAll(): void {
  tableRef.value?.toggleAllSelection()
}

async function onDelete(entry: ScanEntry): Promise<void> {
  try {
    await hostApi.native.deleteRegistryValue(entry.address, entry.valueName)
    results.value = results.value.filter((r) => r !== entry)
    ElMessage.success('删除成功')
  } catch (cause: unknown) {
    ElMessage.error(`删除失败：${cause instanceof Error ? cause.message : String(cause)}`)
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
    ElMessage.warning('请先勾选要删除的项')
    return
  }
  try {
    await ElMessageBox.confirm(`确定删除选中的 ${selected.value.length} 项？此操作不可撤销。`, '删除确认', {
      type: 'warning',
    })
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
      failed.push(`${entry.valueName}：${cause instanceof Error ? cause.message : String(cause)}`)
    }
  }
  deleting.value = false
  selected.value = []
  tableRef.value?.clearSelection()

  if (failed.length === 0) {
    ElMessage.success(`已删除 ${targets.length} 项`)
  } else {
    ElMessage.warning(`删除完成：成功 ${targets.length - failed.length} 项，失败 ${failed.length} 项（${failed[0]}）`)
  }
}

/** 「定位位置」——regedit 跳到该项（旧地址列右键菜单）。 */
async function onLocate(entry: ScanEntry): Promise<void> {
  try {
    await hostApi.native.openRegistryLocation(entry.address)
    ElMessage.success('已打开注册表并定位到该项')
  } catch (cause: unknown) {
    ElMessage.error(`定位失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 「复制地址」——复制完整注册表路径（旧 `OnCopyButton`）。 */
async function onCopyAddress(entry: ScanEntry): Promise<void> {
  try {
    await hostApi.native.copyText(entry.address)
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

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
        <el-input v-model="keyword" placeholder="搜索关键字" class="keyword" />
        <el-checkbox v-model="isHkcu">HKCU</el-checkbox>
        <el-checkbox v-model="isHklm">HKLM</el-checkbox>
        <el-checkbox v-model="isHkcr">HKCR</el-checkbox>
        <el-checkbox v-model="isHku">HKU</el-checkbox>
        <el-button type="primary" :loading="isRunning" @click="onScan">{{ isRunning ? '扫描中…' : '开始扫描' }}</el-button>
      </div>
    </el-card>

    <el-card shadow="never">
      <div class="toolbar">
        <el-button :disabled="selectedCount === 0" :loading="deleting" type="danger" @click="onDeleteSelected">
          删除选中{{ selectedCount > 0 ? `（${selectedCount}）` : '' }}
        </el-button>
        <el-button :disabled="results.length === 0" @click="toggleSelectAll">全选 / 取消全选</el-button>
        <span class="hint">共 {{ results.length }} 项</span>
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
      <el-table-column label="值名" prop="valueName" width="200" show-overflow-tooltip />
      <el-table-column label="值数据" prop="valueData" show-overflow-tooltip />
      <el-table-column label="地址" prop="address" width="320" show-overflow-tooltip />
      <el-table-column label="操作" width="110" fixed="right">
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              { command: 'locate', label: '定位位置', icon: Position },
              { command: 'copy', label: '复制地址', icon: CopyDocument },
              { command: 'delete', label: '删除', icon: Delete, danger: true, divided: true },
            ]"
            @command="(c: string) => onMore(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>
  </div>
</template>

<style scoped>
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
  font-size: 13px;
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.registry-scan > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
