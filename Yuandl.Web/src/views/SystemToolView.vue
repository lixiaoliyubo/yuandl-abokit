<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { SYSTEM_TOOLS, type SystemTool } from '@/utils/systemTools'

/**
 * 系统工具
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Management/SystemToolPage`（XAML 280 + VM 98 行）。
 * 40+ 个系统工具快捷启动（cmd/regedit/服务/网络…），核心 `ProcessHelper.ShellRun` 走桥接
 * （`native.ShellRun`，UseShellExecute=true 异步拉起系统程序）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

async function launch(tool: SystemTool): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  try {
    await hostApi.native.shellRun(tool.exe, tool.args, tool.workingDirectory ?? '')
  } catch (cause: unknown) {
    ElMessage.error(`启动失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}
</script>

<template>
  <div class="system-tool">
    <el-card v-for="group in SYSTEM_TOOLS" :key="group.title" shadow="never">
      <template #header><span>{{ group.title }}</span></template>
      <div class="tool-grid">
        <el-button v-for="tool in group.items" :key="tool.label" @click="launch(tool)">
          {{ tool.label }}
        </el-button>
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.system-tool {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.tool-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}
</style>
