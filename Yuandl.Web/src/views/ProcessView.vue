<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { ProcessInfo } from '@/types/host'

/**
 * 进程管理
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Management/ProcessPage`（VM 63 行 + ProcessManager 902 行）。
 * 核心是进程列表 + 结束进程 → 走桥接（`native.ListProcesses` / `native.KillProcess`）。
 * 简化：用 `Process.GetProcesses()`（BCL），跳过旧版 WMI 枚举/图标提取/发布者等高级功能。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const processes = ref<ProcessInfo[]>([])
const loading = ref(false)

function formatMemory(bytes: number): string {
  if (bytes >= 1024 * 1024 * 1024) return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`
  if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  if (bytes >= 1024) return `${(bytes / 1024).toFixed(0)} KB`
  return `${bytes} B`
}

async function refresh(): Promise<void> {
  if (!nativeBridgeAvailable) return
  loading.value = true
  try {
    processes.value = await hostApi.native.listProcesses()
  } catch (cause: unknown) {
    ElMessage.error(`刷新失败：${cause instanceof Error ? cause.message : String(cause)}`)
  } finally {
    loading.value = false
  }
}

onMounted(refresh)

async function onKill(process: ProcessInfo): Promise<void> {
  try {
    await hostApi.native.killProcess(process.id)
    ElMessage.success(`进程 ${process.name} (ID: ${process.id}) 已结束`)
    await refresh()
  } catch (cause: unknown) {
    ElMessage.error(`结束进程失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}
</script>

<template>
  <div class="process-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button type="primary" :loading="loading" @click="refresh">刷新</el-button>
        <span class="count">共 {{ processes.length }} 个进程</span>
      </div>
    </el-card>

    <el-table :data="processes" size="small" border height="100%">
      <el-table-column label="ID" prop="id" width="80" />
      <el-table-column label="名称" prop="name" width="200" show-overflow-tooltip />
      <el-table-column label="内存" width="120">
        <template #default="{ row }">{{ formatMemory(row.memory) }}</template>
      </el-table-column>
      <el-table-column label="路径" prop="path" show-overflow-tooltip />
      <el-table-column label="操作" width="90">
        <template #default="{ row }">
          <el-button size="small" type="danger" @click="onKill(row)">结束进程</el-button>
        </template>
      </el-table-column>
    </el-table>
  </div>
</template>

<style scoped>
.process-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
}

.count {
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.process-page > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
