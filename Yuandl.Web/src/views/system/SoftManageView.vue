<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Delete, FolderOpened, Refresh } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'
import FileIcon from '@/components/FileIcon.vue'
import PageSkeleton from '@/components/PageSkeleton.vue'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { useFirstLoad } from '@/composables/useFirstLoad'
import { preloadFileIcons, retryFileIcons } from '@/composables/useFileIcons'
import { hostApi, isDomainAvailable } from '@/api/host'
import { compareZhName } from '@/utils/sort'
import type { InstalledApp } from '@/types/host'
defineOptions({ name: "management-soft-manage" });

/**
 * 软件管理
 * ----------------------------------------------------------------------------
 * 核心是「列出已安装软件 + 卸载」→ 走桥接（`native.ListInstalledApps` / `native.UninstallApp`）。
 *
 * 表格首列是软件图标列，图标来源由宿主随列表返回（`InstalledApp.iconPath`），
 * 像素经 `native.GetFileIcons` 批量提取。
 * 仍简化：目录体积递归扫描（改用注册表 EstimatedSize）、残留扫描（IResidualScanner）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')
const { t } = useI18n()

const apps = ref<InstalledApp[]>([])
const loading = ref(false)

/** 首屏加载态：初次进入显示骨架屏，内部刷新保留表格遮罩。 */
const { firstLoad, markLoaded } = useFirstLoad()
const searchText = ref('')
const showSystem = ref(false)
const sortBy = ref<'name' | 'date' | 'size'>('name')

/**
 * 排序方向。默认降序（按名称降序 `b.displayName.localeCompare(a.displayName)`），
 * 不做无谓的行为变更。
 */
const sortOrder = ref<'ascending' | 'descending'>('descending')

/** 列 `prop` ↔ 下拉选项值 的映射（两处入口共用同一份，避免各写一套对不上）。 */
const SORT_PROP_TO_BY: Record<string, 'name' | 'date' | 'size'> = {
  displayName: 'name',
  installDate: 'date',
  sizeBytes: 'size',
}

/**
 * 可排序列的循环状态：只留升 / 降两态。
 * el-table 默认是 `['ascending','descending',null]`，第三态会让"点了没反应"（见模板内注释）。
 */
const SORT_ORDERS = ['ascending', 'descending'] as const

/**
 * 图标来源：优先注册表 `DisplayIcon` / MSI `ProductIcon`；
 * 都没有时退回安装目录 —— 宿主对目录会走 shell 关联拿文件夹图标，
 * 比一律显示通用 exe 兜底图更有辨识度。
 */
function iconSourceOf(app: InstalledApp): string {
  return app.iconPath || app.installLocation
}

/** 刷新数据。 */
async function refresh(): Promise<void> {
  // 🔴 宿主不可用时直接返回 —— 但必须结束首屏骨架，否则页面永远停在骨架屏
  if (!nativeBridgeAvailable) {
    markLoaded()
    return
  }
  loading.value = true
  try {
    const list = await hostApi.native.listInstalledApps()
    apps.value = list
    // 图标是列表的装饰信息：放行上轮失败的路径，并主动批量预取
    retryFileIcons()
    preloadFileIcons(list.map(iconSourceOf))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.softManage.refreshFailed', { msg: formatHostError(cause) }))
  } finally {
    loading.value = false
    markLoaded()
  }
}

onMounted(refresh)

const filtered = computed(() => {
  const q = searchText.value.trim().toLowerCase()
  let list = apps.value
  if (!showSystem.value) {
    list = list.filter((a) => !a.isSystem)
  }
  if (q) {
    list = list.filter(
      (a) =>
        a.displayName.toLowerCase().includes(q) ||
        a.publisher.toLowerCase().includes(q) ||
        a.displayVersion.toLowerCase().includes(q),
    )
  }
  const sorted = [...list]
  // 方向因子：'descending' → -1（原来的硬编码降序就是这一支）
  const dir = sortOrder.value === 'ascending' ? 1 : -1
  if (sortBy.value === 'name') {
    sorted.sort((a, b) => dir * compareZhName(a.displayName, b.displayName))
  } else if (sortBy.value === 'date') {
    // 安装日期是 'yyyy-MM-dd' 字符串（宿主已归一化），字典序即时间序；空值排到最后
    sorted.sort((a, b) => dir * (a.installDate || '9999').localeCompare(b.installDate || '9999'))
  } else {
    sorted.sort((a, b) => dir * (a.sizeBytes - b.sizeBytes))
  }
  return sorted
})

/**
 * 表头排序（`sortable="custom"`：只收事件，不交给 el-table 自己排 ——
 * 数据是被 `filtered` 计算属性重排过的，让 el-table 再排一次会与它打架）。
 * 列上限制了 `sort-orders` 为升/降两态，`order` 不会为 `null`；
 * `!mapped` 说明该列没接排序，忽略即可。
 */
function onSortChange(payload: { prop: string; order: string | null }): void {
  const mapped = SORT_PROP_TO_BY[payload.prop]
  if (!mapped || !payload.order) {
    return
  }
  sortBy.value = mapped
  // `order` 只有 'ascending' / 'descending' 两种非空取值的
  sortOrder.value = payload.order === 'ascending' ? 'ascending' : 'descending'
}

/** 响应卸载事件。 */
function onUninstall(app: InstalledApp): void {
  ElMessageBox.confirm(t('pages.softManage.uninstallConfirm', { name: app.displayName }), t('pages.softManage.confirmTitle'), {
    confirmButtonText: t('pages.softManage.confirm'),
    cancelButtonText: t('pages.softManage.cancel'),
    type: 'warning',
  })
    .then(async () => {
      try {
        await hostApi.native.uninstallApp(app.uninstallString)
        ElMessage.success(t('pages.softManage.uninstallStarted', { name: app.displayName }))
      } catch (cause: unknown) {
        ElMessage.error(t('pages.softManage.uninstallFailed', { msg: formatHostError(cause) }))
      }
    })
    .catch(() => {
      /* 用户取消 */
    })
}

/** 操作列下拉分发（打开位置 / 卸载）。 */
function onRowAction(command: string, app: InstalledApp): void {
  if (command === 'openLocation') void openLocation(app)
  else if (command === 'uninstall') onUninstall(app)
}

/** 打开位置。 */
/**
 * 在资源管理器中定位安装位置（文件则选中，目录则打开）。
 *
 * 🔴 之前调的是 `native.openPath`（语义是「用系统默认程序打开」）：
 *    路径是 exe 时会**直接启动那个程序** —— 这就是「打开位置却打开了程序」的成因。
 *    改用 `revealInExplorer` 后：目录 → 进入该目录；exe → 打开所在目录并选中它。
 */
async function openLocation(app: InstalledApp): Promise<void> {
  if (!app.installLocation) {
    ElMessage.error(t('pages.softManage.folderMissing'))
    return
  }
  try {
    await hostApi.native.revealInExplorer(app.installLocation)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.softManage.openFailed', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div class="soft-manage">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button type="primary" :loading="loading" :icon="Refresh" @click="refresh">{{ t('pages.softManage.refresh') }}</el-button>
        <el-input v-model="searchText" :placeholder="t('pages.softManage.searchPlaceholder')" clearable class="search" />
        <el-select v-model="sortBy" class="sort" style="width: 120px">
          <el-option :label="t('pages.softManage.sortByName')" value="name" />
          <el-option :label="t('pages.softManage.sortByDate')" value="date" />
          <el-option :label="t('pages.softManage.sortBySize')" value="size" />
        </el-select>
        <el-checkbox v-model="showSystem">{{ t('pages.softManage.showSystem') }}</el-checkbox>
        <span class="count">{{ t('pages.softManage.totalCount', { count: filtered.length }) }}</span>
      </div>
    </el-card>

    <!-- 🔴 首屏用骨架屏占位；内部刷新保留表格遮罩，不清空结构 -->
    <PageSkeleton v-if="firstLoad" variant="list" :rows="10" />

    <el-table
      v-else-if="nativeBridgeAvailable"
      :data="filtered"
      :default-sort="{ prop: 'displayName', order: 'descending' }"
      size="small"
      border
      height="100%"
      @sort-change="onSortChange"
    >
      <!-- 图标列 50px：与 AdbView 的应用列表同宽（项目内既有先例） -->
      <el-table-column :label="t('pages.softManage.colIcon')" width="56" align="center">
        <template #default="{ row }">
          <FileIcon :source="iconSourceOf(row)" />
        </template>
      </el-table-column>
      <!-- 数据列用 min-width 而不是固定 width：窄窗口下按比例收缩，
           不会把某一列挤成一条细缝（固定 width 会硬占位，超宽就出横向滚动 + 挤压）。
           可排序列用 sortable="custom"：排序由 filtered 计算属性统一负责。
           🔴 `sort-orders` 砍掉第三态「取消排序」：默认 升→降→取消，而本表默认按名称降序
           （见 default-sort），三态会让**第一次点击**变成"箭头消失、顺序不变"。 -->
      <el-table-column
        :label="t('pages.softManage.colName')"
        prop="displayName"
        min-width="200"
        sortable="custom"
        :sort-orders="SORT_ORDERS"
        show-overflow-tooltip
      />
      <el-table-column :label="t('pages.softManage.colVersion')" prop="displayVersion" min-width="100" show-overflow-tooltip />
      <el-table-column :label="t('pages.softManage.colPublisher')" prop="publisher" min-width="140" show-overflow-tooltip />
      <el-table-column :label="t('pages.softManage.colInstallLocation')" prop="installLocation" min-width="200" show-overflow-tooltip />
      <el-table-column
        :label="t('pages.softManage.colInstallDate')"
        prop="installDate"
        width="110"
        sortable="custom"
        :sort-orders="SORT_ORDERS"
      />
      <el-table-column
        :label="t('pages.softManage.colSize')"
        prop="sizeBytes"
        width="90"
        sortable="custom"
        :sort-orders="SORT_ORDERS"
      >
        <template #default="{ row }">{{ row.size }}</template>
      </el-table-column>
      <el-table-column :label="t('pages.softManage.colActions')" width="110" align="center" fixed="right">
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              { command: 'openLocation', label: t('pages.softManage.openLocation'), icon: FolderOpened },
              { command: 'uninstall', label: t('pages.softManage.uninstall'), icon: Delete, danger: true, divided: true },
            ]"
            @command="(c: string) => onRowAction(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>

    <el-empty v-else :description="t('pages.softManage.bridgeUnavailable')" />
  </div>
</template>

<style scoped lang="scss">
.soft-manage {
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

.search {
  max-width: 300px;
}

.count {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.soft-manage > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
