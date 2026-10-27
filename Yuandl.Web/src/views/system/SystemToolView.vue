<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { SYSTEM_TOOLS, type SystemTool } from '@/utils/systemTools'
defineOptions({ name: "management-system-tool" });

/**
 * 系统工具
 * ----------------------------------------------------------------------------
 * 40+ 个系统工具快捷启动（cmd/regedit/服务/网络…），核心 `ProcessHelper.ShellRun` 走桥接
 * （`native.ShellRun`，UseShellExecute=true 异步拉起系统程序）。
 */

const { t } = useI18n()

const nativeBridgeAvailable = isDomainAvailable('native')

/** 启动。 */
async function launch(tool: SystemTool): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.systemTool.messages.bridgeUnavailable'))
    return
  }
  try {
    await hostApi.native.shellRun(tool.exe, tool.args, tool.workingDirectory ?? '')
  } catch (cause: unknown) {
    ElMessage.error(t('pages.systemTool.messages.launchFailed', {
      msg: formatHostError(cause),
    }))
  }
}
</script>

<template>
  <div class="system-tool">
    <el-card v-for="group in SYSTEM_TOOLS" :key="group.titleKey" shadow="never">
      <template #header><span>{{ $t(group.titleKey) }}</span></template>
      <div class="tool-grid">
        <el-button v-for="tool in group.items" :key="tool.labelKey" @click="launch(tool)">
          {{ $t(tool.labelKey) }}
        </el-button>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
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
