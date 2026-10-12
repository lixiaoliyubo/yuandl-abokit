<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import FileIcon from '@/components/FileIcon.vue'
import { preloadFileIcons, retryFileIcons } from '@/composables/useFileIcons'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { ProcessInfo } from '@/types/host'

/**
 * 进程管理
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Management/ProcessPage`（VM 63 行 + ProcessManager 902 行）。
 * 核心是进程列表 + 结束进程 → 走桥接（`native.ListProcesses` / `native.KillProcess`）。
 *
 * 旧版是「卡片流 + 每张卡左侧一个 24px 进程图标」（`Image Source="{Binding Icon}"`，
 * 图标来自 `AppInfoHelper.GetIcon(可执行文件路径)`）；这里落成表格的**首列图标列**，
 * 图标像素改由 `native.GetFileIcons` 批量取（见 `useFileIcons`）。
 * 仍简化：旧版 WMI 枚举（这里用 `Process.GetProcesses()`）、发布者、启动时间等字段。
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
    const list = await hostApi.native.listProcesses()
    processes.value = list
    // 图标是列表的装饰信息：放行上轮失败的路径，并主动批量预取（不等模板逐行入队）。
    // 同一张 exe 会被多个进程引用，宿主与页面两侧都会去重。
    retryFileIcons()
    preloadFileIcons(list.map((item) => item.path))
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
      <!-- 图标列 56px：与 AdbView 的应用列表同宽（项目内既有先例） -->
      <el-table-column label="图标" width="56" align="center">
        <template #default="{ row }">
          <FileIcon :source="row.path" />
        </template>
      </el-table-column>
      <el-table-column label="ID" prop="id" width="80" />
      <!-- 数据列用 min-width：窄窗口按比例收缩，不会互相挤压 -->
      <el-table-column label="名称" prop="name" min-width="180" show-overflow-tooltip />
      <el-table-column label="内存" width="110">
        <template #default="{ row }">{{ formatMemory(row.memory) }}</template>
      </el-table-column>
      <el-table-column label="路径" prop="path" min-width="220" show-overflow-tooltip />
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
