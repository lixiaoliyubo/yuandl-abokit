<!--
  工具：重复文件扫描（菜单：文件工具）
  路由：/management/duplicate-files
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、hostApi.file、@/api/messages、@/api/bridge
-->

<script setup lang="ts">

import { hostApi, isDomainAvailable } from "@/api/host";
import { HostMessageNames } from "@/api/messages";
import { onHostEvent, formatHostError } from "@/api/bridge";
import { usePageTask } from "@/composables/usePageTask";
import { Check, CopyDocument, Delete, Expand, FolderOpened, VideoPause } from "@element-plus/icons-vue";
import type {
  DuplicateGroup,
  DuplicateOutcome,
  HostWarning,
} from "@/types/host";
defineOptions({ name: "management-duplicate-files" });

/**
 * 重复文件扫描
 * 宿主侧三层过滤（见 `Services/FileSystem/DuplicateFileService.cs`）：
 *   按大小分组 → 首尾 64KB 哈希 → 全文件 SHA-256。
 * 前端只负责"看清楚 + 选择删哪些"。
 *
 * 删除一律走**回收站**（宿主 `DuplicateRecycle` 用 SHFileOperation + FOF_ALLOWUNDO），
 * 不做硬删除 —— 去重工具的误删代价太高。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable("native"));
const fileBridgeAvailable = computed(() => isDomainAvailable("file"));
const { t, te } = useI18n();

/**
 * 渲染宿主返回的提示项：宿主只给词条键 + 参数，文案由前端词条决定。
 * 词条缺失时直接显示键名，便于发现漏配。
 */
function warningText(warn: HostWarning): string {
  return te(warn.messageKey)
    ? t(warn.messageKey, warn.messageParams ?? {})
    : warn.messageKey;
}

const rootPath = ref("");
const minSize = ref(1024);
const includeEmpty = ref(false);
const skipSystemDirs = ref(true);

const scanning = ref(false);
const outcome = ref<DuplicateOutcome | null>(null);

/**
 * 停止中：已点「停止」、宿主还没真正打断扫描。
 * 与 DiskUsageView 相同的中间态 —— 递归遍历要在下一个检查点才停下来，
 * 把「正在停止」显式画出来，避免用户连点。
 */
const stopping = ref(false);

/**
 * 扫描进度（宿主每 200 个文件 / 150ms 推一次）。
 *
 * 为什么必须要有：三层过滤在十万文件量级要跑十几秒，之前只有一个 loading 转圈，
 * 用户完全不知道"是不是卡住了、现在扫到哪"。宿主把当前目录与阶段推上来后，
 * 这里就能显示"正在扫描 C:\xxx\yyy · 已扫 12,345 个文件 · 发现 8 组重复"。
 */
interface ScanProgress {
  /** 当前阶段：walk=遍历收集 / block=按块哈希 / full=全文比对，其余为宿主新增阶段 */
  phase: "walk" | "block" | "full" | string;
  /** 正在扫描的目录绝对路径 */
  currentDir: string;
  /** 已扫描的文件个数 */
  scannedFiles: number;
  /** 已确认参与重复组的文件个数（不是组数） */
  duplicateFiles: number;
  /** 整体进度百分比 0–100 */
  percent: number;
  /** 本次扫描已耗时，单位毫秒 */
  elapsedMs: number;
}
const progress = ref<ScanProgress | null>(null);

const PHASE_LABEL_KEYS: Record<string, string> = {
  walk: "pages.duplicateFiles.phases.walk",
  block: "pages.duplicateFiles.phases.block",
  full: "pages.duplicateFiles.phases.full",
};

/** 当前进度文案里的阶段名 */
const phaseText = computed(() => {
  const key =
    PHASE_LABEL_KEYS[progress.value?.phase ?? "walk"] ??
    "pages.duplicateFiles.phases.scanning";
  return t(key);
});

/** 进度条百分比：walk 阶段没有总数，用已扫文件数的渐进曲线估算（渐近 90%） */
const progressPercent = computed(() => {
  const p = progress.value;
  if (!p) return 0;
  if (p.phase === "walk") {
    // 以 2 万文件为参考量：扫得越多越接近 90%，永不到 100（避免还没完就显示满格）
    return Math.min(90, Math.round((p.scannedFiles / 20000) * 90));
  }
  return Math.min(100, Math.max(0, p.percent));
});

const stopProgressListener = onHostEvent<ScanProgress>(
  HostMessageNames.DuplicateScanProgress,
  (payload) => {
    progress.value = payload;
  },
);
onBeforeUnmount(() => {
  stopProgressListener();
  // 🔴 关闭页面时取消扫描：不留孤儿线程与文件句柄（幂等，没任务时静默成功）
  if (scanning.value) {
    void hostApi.native.duplicateScanStop().catch(() => undefined);
  }
});

/**
 * 扫描在跑 → 登记为页面任务：关闭标签页前确认，并立即让宿主停止遍历。
 */
usePageTask({
  id: "duplicate-scan",
  label: "pages.duplicateFiles.taskScanning",
  active: computed(() => scanning.value),
  stop: stopScan,
});

/** 选中的待删除文件（key = 绝对路径） */
const selected = ref<Set<string>>(new Set());
const expanded = ref<Set<string>>(new Set());

const keyword = ref("");
const sortBy = ref<"reclaimable" | "size" | "count">("reclaimable");

const groups = computed<DuplicateGroup[]>(() => {
  const list = outcome.value?.groups ?? [];
  const filtered = keyword.value.trim()
    ? list.filter((group) =>
        group.paths.some((path) =>
          path.toLowerCase().includes(keyword.value.trim().toLowerCase()),
        ),
      )
    : list;
  const sorted = [...filtered];
  if (sortBy.value === "size") {
    sorted.sort((a, b) => b.size - a.size);
  } else if (sortBy.value === "count") {
    sorted.sort((a, b) => b.paths.length - a.paths.length);
  } else {
    sorted.sort((a, b) => b.reclaimable - a.reclaimable);
  }
  return sorted;
});

const selectedBytes = computed(() => {
  let total = 0;
  for (const group of outcome.value?.groups ?? []) {
    for (const path of group.paths) {
      if (selected.value.has(path)) {
        total += group.size;
      }
    }
  }
  return total;
});

/** 未选中任何文件时的提示 */
const selectionHint = computed(() =>
  selected.value.size === 0
    ? t("pages.duplicateFiles.nothingSelected")
    : t("pages.duplicateFiles.selectionSummary", {
        count: selected.value.size,
        size: formatBytes(selectedBytes.value),
      }),
);

/** 格式化字节。 */
function formatBytes(bytes: number): string {
  if (!bytes) {
    return "0 B";
  }
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = bytes;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index += 1;
  }
  return `${value.toFixed(value >= 100 || index === 0 ? 0 : 1)} ${units[index]}`;
}

/** 返回文件名称。 */
function fileName(path: string): string {
  const parts = path.split(/[\\/]/);
  return parts[parts.length - 1] ?? path;
}

/** 返回目录名称。 */
function dirName(path: string): string {
  const parts = path.split(/[\\/]/);
  parts.pop();
  return parts.join("\\");
}

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause);
}

/** 选取文件夹。 */
async function pickFolder(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t("pages.duplicateFiles.notInHostFolder"));
    return;
  }
  try {
    const picked = await hostApi.file.pickFolder({
      title: t("pages.duplicateFiles.pickFolderTitle"),
    });
    if (picked.canceled || !picked.path) {
      return;
    }
    rootPath.value = picked.path;
    // 🔴 选完目录**不自动开扫**：十万文件的盘一选就跑十几秒，用户还没确认最小体积/
    //    是否递归等参数就被"偷袭"了。只回填路径，等用户点「开始扫描」。
    //    （之前这里直接 await startScan()，用户的反馈是"我都没点开始就扫了"。）
    outcome.value = null;
    progress.value = null;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.duplicateFiles.pickFolderFailed", { msg: toMessage(cause) }),
    );
  }
}

/** 启动扫描。 */
async function startScan(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning(t("pages.duplicateFiles.notInHostScan"));
    return;
  }
  if (!rootPath.value.trim()) {
    ElMessage.warning(t("pages.duplicateFiles.needFolder"));
    return;
  }
  scanning.value = true;
  stopping.value = false;
  selected.value = new Set();
  progress.value = {
    phase: "walk",
    currentDir: rootPath.value.trim(),
    scannedFiles: 0,
    duplicateFiles: 0,
    percent: 0,
    elapsedMs: 0,
  };
  try {
    outcome.value = await hostApi.native.duplicateScan({
      path: rootPath.value.trim(),
      minSize: minSize.value,
      includeEmpty: includeEmpty.value,
      skipSystemDirs: skipSystemDirs.value,
      maxGroups: 500,
    });
    if (outcome.value.canceled) {
      // 取消不是错误：已扫到的分组保留，明确提示结果不完整
      ElMessage.info(
        t("pages.duplicateFiles.scanCancelledPartial", {
          count: outcome.value.groups.length,
        }),
      );
    } else if (outcome.value.groups.length === 0) {
      ElMessage.success(
        t("pages.duplicateFiles.scanDoneEmpty", {
          count: outcome.value.scannedFiles,
        }),
      );
    } else {
      ElMessage.success(
        t("pages.duplicateFiles.scanDoneFound", {
          count: outcome.value.groups.length,
          size: formatBytes(outcome.value.reclaimableBytes),
        }),
      );
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.duplicateFiles.scanFailed", { msg: toMessage(cause) }),
    );
  } finally {
    scanning.value = false;
    stopping.value = false;
  }
}

/**
 * 停止当前扫描。
 *
 * 取消是幂等的：宿主没有任务在跑时也返回成功。已扫到的分组以
 * `canceled=true` 的部分结果返回，不清空 —— 比起「全没了」，
 * 用户更接受「拿到的都是真实结果」。
 */
async function stopScan(): Promise<void> {
  if (stopping.value) {
    return;
  }
  stopping.value = true;
  try {
    await hostApi.native.duplicateScanStop();
  } catch {
    // 停止失败不阻断流程：扫描最终仍会自然结束
    stopping.value = false;
  }
}
/** 切换分组。 */
function toggleGroup(group: DuplicateGroup): void {
  const next = new Set(selected.value);
  const removable = group.paths.filter((path) => path !== group.keep);
  const allSelected = removable.every((path) => next.has(path));
  for (const path of removable) {
    if (allSelected) {
      next.delete(path);
    } else {
      next.add(path);
    }
  }
  selected.value = next;
}

/** 判断是否分组全部选中的。 */
function isGroupAllSelected(group: DuplicateGroup): boolean {
  const removable = group.paths.filter((path) => path !== group.keep);
  return (
    removable.length > 0 && removable.every((path) => selected.value.has(path))
  );
}

/** 判断是否分组部分的选中的。 */
function isGroupPartialSelected(group: DuplicateGroup): boolean {
  return (
    group.paths.some((path) => selected.value.has(path)) &&
    !isGroupAllSelected(group)
  );
}

/** 切换文件。 */
function toggleFile(path: string): void {
  const next = new Set(selected.value);
  if (next.has(path)) {
    next.delete(path);
  } else {
    next.add(path);
  }
  selected.value = next;
}

/** 切换展开。 */
function toggleExpand(hash: string): void {
  const next = new Set(expanded.value);
  if (next.has(hash)) {
    next.delete(hash);
  } else {
    next.add(hash);
  }
  expanded.value = next;
}

/** 一键：每组保留宿主建议的那一个，其余全选 */
function selectAllButKeep(): void {
  const next = new Set<string>();
  for (const group of outcome.value?.groups ?? []) {
    for (const path of group.paths) {
      if (path !== group.keep) {
        next.add(path);
      }
    }
  }
  selected.value = next;
  ElMessage.success(
    t("pages.duplicateFiles.selectedSuggested", { count: next.size }),
  );
}

/** 清空选中项。 */
function clearSelection(): void {
  selected.value = new Set();
}

/** 移除选中的。 */
async function removeSelected(): Promise<void> {
  if (selected.value.size === 0) {
    ElMessage.warning(t("pages.duplicateFiles.nothingSelectedWarn"));
    return;
  }
  const count = selected.value.size;
  try {
    await ElMessageBox.confirm(
      `${t("pages.duplicateFiles.confirmBody", { count, size: formatBytes(selectedBytes.value) })}\n${t("pages.duplicateFiles.confirmWarn")}`,
      t("pages.duplicateFiles.confirmTitle"),
      {
        type: "warning",
        confirmButtonText: t("pages.duplicateFiles.confirmButton"),
        cancelButtonText: t("pages.duplicateFiles.cancelButton"),
      },
    );
  } catch {
    return;
  }

  try {
    const result = await hostApi.native.duplicateRecycle([...selected.value]);
    if (result.failedCount > 0) {
      ElMessage.warning(
        t("pages.duplicateFiles.recyclePartial", {
          removed: result.removedCount,
          failed: result.failedCount,
        }),
      );
    } else {
      ElMessage.success(
        t("pages.duplicateFiles.recycleDone", { count: result.removedCount }),
      );
    }
    selected.value = new Set();
    await startScan();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.duplicateFiles.recycleFailed", { msg: toMessage(cause) }),
    );
  }
}

/** 复制路径。 */
function copyPaths(): void {
  const text = [...selected.value].join("\n");
  if (!text) {
    ElMessage.warning(t("pages.duplicateFiles.nothingSelectedWarn"));
    return;
  }
  navigator.clipboard
    .writeText(text)
    .then(() => ElMessage.success(t("pages.duplicateFiles.pathsCopied")))
    .catch(() => ElMessage.error(t("pages.duplicateFiles.copyFailed")));
}
</script>

<template>
  <div class="duplicate-files">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <el-input
          v-model="rootPath"
          class="path-input"
          :placeholder="t('pages.duplicateFiles.pathPlaceholder')"
          clearable
        >
          <template #prefix
            ><el-icon><span>📁</span></el-icon></template
          >
        </el-input>
        <el-button :icon="FolderOpened" @click="pickFolder">{{
          t("pages.duplicateFiles.pickFolder")
        }}</el-button>
        <!-- 🔴 开始/停止二选一：同一按钮二态 —— 空闲主色「开始扫描」，运行中红色「停止」 -->
        <el-button
          :type="scanning ? 'danger' : 'primary'"
          :loading="stopping"
          :icon="VideoPause"
          @click="scanning ? stopScan() : startScan()"
          >{{
            scanning
              ? t("pages.duplicateFiles.stopScan")
              : t("pages.duplicateFiles.startScan")
          }}</el-button
        >
      </div>
      <div class="option-row">
        <span class="field-label">{{
          t("pages.duplicateFiles.minSizeLabel")
        }}</span>
        <el-input-number
          v-model="minSize"
          :min="0"
          :max="1024 * 1024 * 100"
          :step="1024"
          controls-position="right"
          class="w-140"
        />
        <span class="field-hint">{{
          t("pages.duplicateFiles.minSizeHint")
        }}</span>
        <el-checkbox v-model="includeEmpty">{{
          t("pages.duplicateFiles.includeEmpty")
        }}</el-checkbox>
        <el-checkbox v-model="skipSystemDirs">{{
          t("pages.duplicateFiles.skipSystemDirs")
        }}</el-checkbox>
      </div>
    </el-card>

    <!-- 扫描进度：阶段 + 当前目录 + 已扫文件数，用户随时知道"扫到哪了" -->
    <el-card v-if="scanning" shadow="never" class="progress-card">
      <div class="progress-head">
        <span class="progress-phase">{{ phaseText }}</span>
        <span class="progress-stat">
          {{ t("pages.duplicateFiles.scannedFilesBefore")
          }}<b>{{ (progress?.scannedFiles ?? 0).toLocaleString() }}</b
          >{{ t("pages.duplicateFiles.scannedFilesAfter") }}
          <template v-if="(progress?.duplicateFiles ?? 0) > 0">
            {{ t("pages.duplicateFiles.foundGroupsBefore")
            }}<b class="c-ok">{{ progress?.duplicateFiles }}</b
            >{{ t("pages.duplicateFiles.foundGroupsAfter") }}
          </template>
          {{
            t("pages.duplicateFiles.elapsed", {
              seconds: ((progress?.elapsedMs ?? 0) / 1000).toFixed(1),
            })
          }}
        </span>
      </div>
      <el-progress
        :percentage="progressPercent"
        :stroke-width="8"
        striped
        striped-flow
        :show-text="false"
      />
      <div class="progress-path" :title="progress?.currentDir">
        <el-icon><FolderOpened /></el-icon>
        {{ progress?.currentDir || rootPath }}
      </div>
    </el-card>

    <el-card v-if="outcome" shadow="never" class="summary-card">
      <div class="summary-row">
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.duplicateFiles.statScanned")
          }}</span>
          <span class="summary-value">{{
            outcome.scannedFiles.toLocaleString()
          }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.duplicateFiles.statCandidates")
          }}</span>
          <span class="summary-value">{{
            outcome.candidates.toLocaleString()
          }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.duplicateFiles.statBlockMatched")
          }}</span>
          <span class="summary-value">{{
            outcome.blockMatched.toLocaleString()
          }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.duplicateFiles.statGroups")
          }}</span>
          <span class="summary-value">{{ outcome.groups.length }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.duplicateFiles.statDuplicateFiles")
          }}</span>
          <span class="summary-value">{{ outcome.duplicateFileCount }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.duplicateFiles.statReclaimable")
          }}</span>
          <span class="summary-value c-save">{{
            formatBytes(outcome.reclaimableBytes)
          }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.duplicateFiles.statElapsed")
          }}</span>
          <span class="summary-value"
            >{{ (outcome.elapsedMs / 1000).toFixed(1) }}s</span
          >
        </div>
      </div>
      <el-alert
        v-if="outcome.truncated"
        type="warning"
        :closable="false"
        class="tip"
      >
        {{ t("pages.duplicateFiles.truncatedTip") }}
      </el-alert>
      <el-alert
        v-if="outcome.warnings.length"
        type="info"
        :closable="false"
        class="tip"
      >
        <div
          v-for="(warning, index) in outcome.warnings.slice(0, 5)"
          :key="index"
          class="warning-line"
        >
          {{ warningText(warning) }}
        </div>
        <div v-if="outcome.warnings.length > 5" class="warning-line">
          {{
            t("pages.duplicateFiles.moreWarnings", {
              count: outcome.warnings.length - 5,
            })
          }}
        </div>
      </el-alert>
    </el-card>

    <el-card
      v-if="outcome && outcome.groups.length"
      shadow="never"
      class="list-card"
    >
      <div class="list-toolbar">
        <el-input
          v-model="keyword"
          :placeholder="t('pages.duplicateFiles.filterPlaceholder')"
          clearable
          class="w-220"
        />
        <el-select v-model="sortBy" class="w-140">
          <el-option
            :label="t('pages.duplicateFiles.sortByReclaimable')"
            value="reclaimable"
          />
          <el-option
            :label="t('pages.duplicateFiles.sortBySize')"
            value="size"
          />
          <el-option
            :label="t('pages.duplicateFiles.sortByCount')"
            value="count"
          />
        </el-select>
        <span class="selection-hint">{{ selectionHint }}</span>
        <div class="toolbar-actions">
          <el-button text size="small" :icon="FolderOpened" @click="selectAllButKeep">{{
            t("pages.duplicateFiles.selectAllButKeep")
          }}</el-button>
          <el-button
            text
            size="small"
            :disabled="selected.size === 0"
            :icon="Delete"
            @click="clearSelection"
            >{{ t("pages.duplicateFiles.clearSelection") }}</el-button
          >
          <el-button
            text
            size="small"
            :disabled="selected.size === 0"
            :icon="CopyDocument"
            @click="copyPaths"
            >{{ t("pages.duplicateFiles.copyPaths") }}</el-button
          >
          <el-button
            type="danger"
            size="small"
            :disabled="selected.size === 0"
            :icon="Check"
            @click="removeSelected"
          >
            {{
              selected.size
                ? t("pages.duplicateFiles.confirmButtonWithCount", {
                    count: selected.size,
                  })
                : t("pages.duplicateFiles.confirmButton")
            }}
          </el-button>
        </div>
      </div>

      <div class="group-list yd-zebra">
        <div
          v-for="group in groups"
          :key="group.hash"
          class="group-item"
          :class="{ partial: isGroupPartialSelected(group) }"
        >
          <div class="group-head">
            <el-checkbox
              :model-value="isGroupAllSelected(group)"
              :indeterminate="isGroupPartialSelected(group)"
              @change="toggleGroup(group)"
            />
            <span class="group-size">{{ formatBytes(group.size) }}</span>
            <span class="group-count">{{
              t("pages.duplicateFiles.groupCopies", {
                count: group.paths.length,
              })
            }}</span>
            <span class="group-reclaim">{{
              t("pages.duplicateFiles.groupReclaimable", {
                size: formatBytes(group.reclaimable),
              })
            }}</span>
            <span class="group-modified">{{ group.modified }}</span>
            <el-button text size="small" :icon="Expand" @click="toggleExpand(group.hash)">
              {{
                expanded.has(group.hash)
                  ? t("pages.duplicateFiles.collapse")
                  : t("pages.duplicateFiles.expand")
              }}
            </el-button>
          </div>

          <div v-if="expanded.has(group.hash)" class="file-rows">
            <div
              v-for="path in group.paths"
              :key="path"
              class="file-row"
              :class="{
                selected: selected.has(path),
                keeper: path === group.keep,
              }"
            >
              <el-checkbox
                :model-value="selected.has(path)"
                @change="toggleFile(path)"
              />
              <span class="file-name">{{ fileName(path) }}</span>
              <span v-if="path === group.keep" class="badge-keep">{{
                t("pages.duplicateFiles.keepBadge")
              }}</span>
              <span class="file-dir">{{ dirName(path) }}</span>
            </div>
          </div>
          <div v-else class="file-preview">
            <span class="preview-path">{{ group.paths[0] }}</span>
            <span v-if="group.paths.length > 1" class="preview-more">
              {{
                t("pages.duplicateFiles.moreLocations", {
                  count: group.paths.length,
                })
              }}
            </span>
          </div>
        </div>
      </div>
    </el-card>

    <el-card v-else-if="outcome" shadow="never" class="empty-card">
      <el-empty
        :description="t('pages.duplicateFiles.emptyNoDuplicates')"
        :image-size="80"
      />
    </el-card>

    <el-card v-else shadow="never" class="empty-card">
      <el-empty
        :description="t('pages.duplicateFiles.emptyPickFolder')"
        :image-size="80"
      >
        <div class="empty-hint">
          {{ t("pages.duplicateFiles.emptyHintLine1") }}<br />
          {{ t("pages.duplicateFiles.emptyHintLine2") }}
        </div>
      </el-empty>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.duplicate-files {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

/* 扫描进度卡 */
.progress-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.progress-head {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.progress-phase {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.progress-stat {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);

  b {
    font-weight: 600;
    color: var(--el-text-color-primary);
    font-variant-numeric: tabular-nums;
  }
}

.progress-path {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  /* 路径可能很长：单行省略，鼠标悬停看完整路径 */
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
  direction: rtl;
  text-align: left;
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.path-input {
  flex: 1;
  min-width: 260px;
  max-width: 560px;
}

.field-label {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}

.w-140 {
  width: 140px;
}

.w-220 {
  width: 220px;
}

.summary-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.summary-row {
  display: flex;
  gap: 28px;
  flex-wrap: wrap;
}

.summary-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.summary-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: var(--ydl-font-md);
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-primary);

  &.c-save {
    color: var(--el-color-success);
  }
}

.tip {
  margin-top: 10px;
}

.warning-line {
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
}

.list-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 0;
  }
}

.list-toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);
  flex-wrap: wrap;
}

.selection-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  font-variant-numeric: tabular-nums;
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-left: auto;
}

.group-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.group-item {
  padding: 8px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);

  &.partial {
    background: var(--el-color-primary-light-9);
  }
}

.group-head {
  display: flex;
  align-items: center;
  gap: 12px;
  font-size: var(--ydl-font-xs);
}

.group-size {
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-primary);
  min-width: 70px;
}

.group-count {
  color: var(--el-text-color-regular);
}

.group-reclaim {
  color: var(--el-color-success);
  font-variant-numeric: tabular-nums;
}

.group-modified {
  margin-left: auto;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
  font-variant-numeric: tabular-nums;
}

.file-rows {
  margin: 6px 0 2px 26px;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.file-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 3px 8px;
  border-radius: 4px;
  font-size: var(--ydl-font-xs);

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.selected {
    background: var(--el-color-danger-light-9);
  }
}

.file-name {
  font-family: var(--ydl-font-mono, Consolas, Monaco, "Courier New", monospace);
  color: var(--el-text-color-primary);
  flex-shrink: 0;
}

.badge-keep {
  padding: 0 6px;
  border-radius: 3px;
  font-size: var(--ydl-font-xs);
  line-height: 18px;
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
  flex-shrink: 0;
}

.file-dir {
  color: var(--el-text-color-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-family: var(--ydl-font-mono, Consolas, Monaco, "Courier New", monospace);
}

.file-preview {
  display: flex;
  align-items: center;
  gap: 10px;
  margin: 4px 0 0 26px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}

.preview-path {
  font-family: var(--ydl-font-mono, Consolas, Monaco, "Courier New", monospace);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.preview-more {
  flex-shrink: 0;
}

.empty-card {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
}

.empty-hint {
  font-size: var(--ydl-font-xs);
  line-height: 1.9;
  color: var(--el-text-color-secondary);
  text-align: center;
}
</style>
