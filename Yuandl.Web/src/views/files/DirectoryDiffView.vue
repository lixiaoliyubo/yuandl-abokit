<script setup lang="ts">
import { formatHostError } from "@/api/bridge";
import { computed, onBeforeUnmount, ref } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";
import { CopyDocument, Document, FolderOpened, RefreshLeft, VideoPause } from "@element-plus/icons-vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import type { DirDiffItem, DirDiffOutcome, HostWarning } from "@/types/host";
import { copyText } from '@/api/web'
defineOptions({ name: "management-directory-diff" });

/**
 * 文件 / 目录对比（Diff）
 * ----------------------------------------------------------------------------
 * 与「文本对比」页的分工：那个比**两段文本**，本页比**两棵目录树**。
 *
 * 为什么必须在宿主（`native.DirCompare`）：
 *   1. WebView2 的 `webkitdirectory` 要用户每次都重新手选一遍，且拿不到绝对路径
 *      —— 而本页的核心用法是「把上次发布的目录和这次对一遍」；
 *   2. 要比内容就得读文件算 SHA-256，浏览器里只能靠 FileReader 逐个读，
 *      上千文件时既慢又得持有全部 Blob。
 *
 * 默认「只比大小」：绝大多数文件没变，逐个读全量字节在 GB 级目录上是分钟级 IO。
 * 需要严格结果时打开「比对文件内容」即可（走 SHA-256，大小相同才算候选）。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable("native"));
const fileBridgeAvailable = computed(() => isDomainAvailable("file"));

const { t, te } = useI18n();

const leftPath = ref("");
const rightPath = ref("");

const compareContent = ref(false);
const ignoreCase = ref(true);
const includeSame = ref(false);
const excludeGlobs = ref("node_modules, .git, dist, bin, obj, .vs");
const maxEntries = ref(60000);

const loading = ref(false);
/** 停止中：已点停止、宿主还没在下一个检查点真正打断 */
const stopping = ref(false);
const outcome = ref<DirDiffOutcome | null>(null);
const errorText = ref("");
const elapsedMs = ref(0);

/** 结果筛选：默认只看差异，避免"相同"项把有用的顶下去 */
const filterKind = ref<
  "changed" | "all" | "added" | "removed" | "modified" | "same"
>("changed");

/** 路径搜索 */
const keyword = ref("");

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause);
}

/**
 * 渲染宿主返回的提示项：宿主只给词条键 + 参数，文案由前端词条决定。
 * 词条缺失时直接显示键名，便于发现漏配。
 */
function warningText(warn: HostWarning): string {
  return te(warn.messageKey)
    ? t(warn.messageKey, warn.messageParams ?? {})
    : warn.messageKey;
}

const items = computed<DirDiffItem[]>(() => outcome.value?.items ?? []);
const summary = computed(() => outcome.value?.summary ?? null);

const filtered = computed(() => {
  let rows = items.value;
  if (filterKind.value === "changed") {
    rows = rows.filter((item) => item.kind !== "same");
  } else if (filterKind.value !== "all") {
    rows = rows.filter((item) => item.kind === filterKind.value);
  }
  const kw = keyword.value.trim().toLowerCase();
  if (kw) {
    rows = rows.filter((item) => item.path.toLowerCase().includes(kw));
  }
  return rows;
});

const canCompare = computed(
  () =>
    leftPath.value.trim().length > 0 &&
    rightPath.value.trim().length > 0 &&
    !loading.value,
);

/* -------------------------------------------------------------------------- */
/* 路径选择                                                                     */
/* -------------------------------------------------------------------------- */

async function pickFolder(side: "left" | "right"): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t("pages.directoryDiff.folderDialogUnsupported"));
    return;
  }
  try {
    const picked = await hostApi.file.pickFolder({
      title:
        side === "left"
          ? t("pages.directoryDiff.pickFolderTitleLeft")
          : t("pages.directoryDiff.pickFolderTitleRight"),
    });
    if (picked.canceled || !picked.path) {
      return;
    }
    if (side === "left") {
      leftPath.value = picked.path;
    } else {
      rightPath.value = picked.path;
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.directoryDiff.pickFolderFailed", { msg: toMessage(cause) }),
    );
  }
}

/** 选取文件。 */
async function pickFile(side: "left" | "right"): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title:
        side === "left"
          ? t("pages.directoryDiff.pickFileTitleLeft")
          : t("pages.directoryDiff.pickFileTitleRight"),
    });
    if (picked.canceled || picked.paths.length === 0) {
      return;
    }
    if (side === "left") {
      leftPath.value = picked.paths[0];
    } else {
      rightPath.value = picked.paths[0];
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.directoryDiff.pickFileFailed", { msg: toMessage(cause) }),
    );
  }
}

/** 处理交换 Sides。 */
function swapSides(): void {
  const temp = leftPath.value;
  leftPath.value = rightPath.value;
  rightPath.value = temp;
  if (outcome.value) {
    // 交换后旧结果的 added/removed 语义反了，直接清掉更诚实
    outcome.value = null;
  }
}

/* -------------------------------------------------------------------------- */
/* 对比                                                                         */
/* -------------------------------------------------------------------------- */

async function runCompare(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning(t("pages.directoryDiff.hostRequired"));
    return;
  }
  if (!canCompare.value) {
    return;
  }
  loading.value = true;
  stopping.value = false;
  errorText.value = "";
  const startedAt = performance.now();
  try {
    outcome.value = await hostApi.native.dirCompare({
      leftPath: leftPath.value.trim(),
      rightPath: rightPath.value.trim(),
      compareContent: compareContent.value,
      ignoreCase: ignoreCase.value,
      includeSame: includeSame.value,
      excludeGlobs: excludeGlobs.value,
      maxEntries: maxEntries.value,
    });
    elapsedMs.value = Math.round(performance.now() - startedAt);
    filterKind.value = "changed";
    keyword.value = "";
    if (outcome.value.canceled) {
      // 取消不是错误：已比对出的差异保留，明确提示结果不完整
      ElMessage.info(
        t("pages.directoryDiff.compareCancelledPartial", {
          count:
            (outcome.value.summary?.added ?? 0) +
            (outcome.value.summary?.removed ?? 0) +
            (outcome.value.summary?.modified ?? 0),
        }),
      );
      return;
    }
    const total = summary.value
      ? summary.value.added + summary.value.removed + summary.value.modified
      : 0;
    if (total === 0) {
      ElMessage.success(t("pages.directoryDiff.identical"));
    } else {
      ElMessage.success(t("pages.directoryDiff.diffFound", { count: total }));
    }
  } catch (cause: unknown) {
    errorText.value = toMessage(cause);
    outcome.value = null;
    ElMessage.error(
      t("pages.directoryDiff.compareFailed", { msg: errorText.value }),
    );
  } finally {
    loading.value = false;
    stopping.value = false;
  }
}

/**
 * 停止当前对比（幂等）。
 *
 * 取消后宿主以 `canceled=true` 返回部分结果，已比对出的差异保留。
 */
async function stopCompare(): Promise<void> {
  if (stopping.value) {
    return;
  }
  stopping.value = true;
  try {
    await hostApi.native.dirCompareStop();
  } catch {
    // 停止失败不阻断流程：对比最终仍会自然结束
    stopping.value = false;
  }
}

onBeforeUnmount(() => {
  // 🔴 关闭页面时取消对比：不留孤儿线程与文件句柄
  if (loading.value) {
    void hostApi.native.dirCompareStop().catch(() => undefined);
  }
});

/** 重置状态。 */
function reset(): void {
  outcome.value = null;
  errorText.value = "";
  keyword.value = "";
}

/* -------------------------------------------------------------------------- */
/* 展示辅助                                                                     */
/* -------------------------------------------------------------------------- */

const KIND_META: Record<
  DirDiffItem["kind"],
  { labelKey: string; tag: "success" | "danger" | "warning" | "info" }
> = {
  added: { labelKey: "pages.directoryDiff.kinds.added", tag: "success" },
  removed: { labelKey: "pages.directoryDiff.kinds.removed", tag: "danger" },
  modified: { labelKey: "pages.directoryDiff.kinds.modified", tag: "warning" },
  same: { labelKey: "pages.directoryDiff.kinds.same", tag: "info" },
};

/** 宿主的 reason key → 词条 key（未收录的 reason 原样展示） */
const REASON_LABEL_KEY: Record<string, string> = {
  size: "pages.directoryDiff.reasons.size",
  content: "pages.directoryDiff.reasons.content",
  "time-only": "pages.directoryDiff.reasons.timeOnly",
};

/** 返回种类标签。 */
function kindLabel(kind: DirDiffItem["kind"]): string {
  return t(KIND_META[kind].labelKey);
}

/** 返回种类标签。 */
function kindTag(
  kind: DirDiffItem["kind"],
): "success" | "danger" | "warning" | "info" {
  return KIND_META[kind].tag;
}

/** 差异原因文案（宿主给的 reason 是数据，未知值原样展示） */
function reasonLabel(reason: string): string {
  const key = REASON_LABEL_KEY[reason];
  return key ? t(key) : reason;
}

/** 字节 → 人类可读（1024 进制，保留 1 位小数） */
function formatBytes(bytes: number): string {
  if (!bytes || bytes < 0) {
    return "0 B";
  }
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = bytes;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index++;
  }
  return `${index === 0 ? value : value.toFixed(1)} ${units[index]}`;
}

/** 大小变化：正数 = 变大（红），负数 = 变小（绿）—— 沿用国内涨红跌绿的直觉 */
function sizeDelta(row: DirDiffItem): string {
  const delta = row.rightSize - row.leftSize;
  if (delta === 0) {
    return "—";
  }
  const sign = delta > 0 ? "+" : "-";
  return `${sign}${formatBytes(Math.abs(delta))}`;
}

/** 返回增量类。 */
function deltaClass(row: DirDiffItem): string {
  const delta = row.rightSize - row.leftSize;
  if (delta === 0) {
    return "delta-flat";
  }
  return delta > 0 ? "delta-up" : "delta-down";
}

/** 双击行 → 在资源管理器里定位（存在的那一侧） */
async function revealRow(row: DirDiffItem): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    return;
  }
  const base = row.kind === "added" ? rightPath.value : leftPath.value;
  if (!base) {
    return;
  }
  const sep = base.includes("\\") ? "\\" : "/";
  const target =
    base.endsWith(sep) || base.endsWith("/")
      ? `${base}${row.path}`
      : `${base}${sep}${row.path}`;
  try {
    await hostApi.native.revealInExplorer(target.replace(/\//g, sep));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.directoryDiff.revealFailed", { msg: toMessage(cause) }),
    );
  }
}

/** 复制路径。 */
async function copyPaths(): Promise<void> {
  if (filtered.value.length === 0) {
    return;
  }
  const text = filtered.value.map((row) => row.path).join("\n");
  try {
    if (nativeBridgeAvailable.value) {
      await copyText(text);
    } else {
      await navigator.clipboard.writeText(text);
    }
    ElMessage.success(
      t("pages.directoryDiff.copiedPaths", { count: filtered.value.length }),
    );
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.directoryDiff.copyFailed", { msg: toMessage(cause) }),
    );
  }
}

/** 复制上报。 */
async function copyReport(): Promise<void> {
  if (!summary.value) {
    return;
  }
  const s = summary.value;
  const lines = [
    t("pages.directoryDiff.report.title"),
    t("pages.directoryDiff.report.left", { path: leftPath.value }),
    t("pages.directoryDiff.report.right", { path: rightPath.value }),
    t("pages.directoryDiff.report.mode", {
      mode: compareContent.value
        ? t("pages.directoryDiff.report.modeContent")
        : t("pages.directoryDiff.report.modeSize"),
    }),
    t("pages.directoryDiff.report.exclude", {
      globs: excludeGlobs.value || t("pages.directoryDiff.report.excludeNone"),
    }),
    ``,
    t("pages.directoryDiff.report.counts", {
      added: s.added,
      removed: s.removed,
      modified: s.modified,
      same: s.same,
    }),
    t("pages.directoryDiff.report.totals", {
      left: formatBytes(s.totalLeftBytes),
      right: formatBytes(s.totalRightBytes),
    }),
    ``,
    ...items.value
      .filter((row) => row.kind !== "same")
      .map(
        (row) =>
          `${kindLabel(row.kind).padEnd(6, " ")}\t${row.path}\t${formatBytes(row.leftSize)} → ${formatBytes(row.rightSize)}`,
      ),
  ];
  try {
    if (nativeBridgeAvailable.value) {
      await copyText(lines.join("\n"));
    } else {
      await navigator.clipboard.writeText(lines.join("\n"));
    }
    ElMessage.success(t("pages.directoryDiff.reportCopied"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.directoryDiff.copyFailed", { msg: toMessage(cause) }),
    );
  }
}
</script>

<template>
  <div class="dir-diff">
    <el-card shadow="never" class="options">
      <div class="path-row">
        <span class="option-label">{{ t("pages.directoryDiff.colLeft") }}</span>
        <el-input
          v-model="leftPath"
          class="path-input"
          :placeholder="t('pages.directoryDiff.placeholderLeft')"
          clearable
        />
        <el-button-group class="path-actions">
          <el-button
            :icon="FolderOpened"
            :disabled="!fileBridgeAvailable"
            @click="pickFolder('left')"
          >
            {{ t("pages.directoryDiff.btnFolder") }}
          </el-button>
          <el-button
            :icon="Document"
            :disabled="!fileBridgeAvailable"
            @click="pickFile('left')"
          >
            {{ t("pages.directoryDiff.btnFile") }}
          </el-button>
        </el-button-group>
      </div>

      <div class="path-row">
        <span class="option-label">{{
          t("pages.directoryDiff.colRight")
        }}</span>
        <el-input
          v-model="rightPath"
          class="path-input"
          :placeholder="t('pages.directoryDiff.placeholderRight')"
          clearable
        />
        <el-button-group class="path-actions">
          <el-button
            :icon="FolderOpened"
            :disabled="!fileBridgeAvailable"
            @click="pickFolder('right')"
          >
            {{ t("pages.directoryDiff.btnFolder") }}
          </el-button>
          <el-button
            :icon="Document"
            :disabled="!fileBridgeAvailable"
            @click="pickFile('right')"
          >
            {{ t("pages.directoryDiff.btnFile") }}
          </el-button>
        </el-button-group>
      </div>

      <div class="option-row">
        <el-checkbox v-model="compareContent">{{
          t("pages.directoryDiff.optCompareContent")
        }}</el-checkbox>
        <el-checkbox v-model="ignoreCase">{{
          t("pages.directoryDiff.optIgnoreCase")
        }}</el-checkbox>
        <el-checkbox v-model="includeSame">{{
          t("pages.directoryDiff.optIncludeSame")
        }}</el-checkbox>

        <span class="option-label">{{
          t("pages.directoryDiff.labelExclude")
        }}</span>
        <el-input
          v-model="excludeGlobs"
          class="w-320"
          size="default"
          :placeholder="t('pages.directoryDiff.placeholderExclude')"
        />

        <span class="option-label">{{
          t("pages.directoryDiff.labelMaxEntries")
        }}</span>
        <el-input-number
          v-model="maxEntries"
          :min="100"
          :max="500000"
          :step="10000"
          controls-position="right"
          class="w-140"
        />

        <div class="option-actions">
          <el-button :disabled="!leftPath || !rightPath" @click="swapSides">{{
            t("pages.directoryDiff.btnSwap")
          }}</el-button>
          <el-button
            v-if="loading"
            type="danger"
            plain
            :loading="stopping"
            :icon="VideoPause"
            @click="stopCompare"
            >{{ t("pages.directoryDiff.btnStop") }}</el-button
          >
          <el-button :disabled="!outcome" :icon="RefreshLeft" @click="reset">{{
            t("pages.directoryDiff.btnReset")
          }}</el-button>
          <el-button
            type="primary"
            :loading="loading"
            :disabled="!canCompare"
            @click="runCompare"
            >{{ t("pages.directoryDiff.btnCompare") }}</el-button
          >
        </div>
      </div>

      <div class="hint">
        {{ t("pages.directoryDiff.hint") }}
      </div>
    </el-card>

    <template v-if="summary">
      <el-card shadow="never" class="summary">
        <div class="summary-row">
          <div class="summary-cell">
            <span class="summary-label">{{
              t("pages.directoryDiff.summaryAdded")
            }}</span>
            <span class="summary-value c-added">{{ summary.added }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{
              t("pages.directoryDiff.summaryRemoved")
            }}</span>
            <span class="summary-value c-removed">{{ summary.removed }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{
              t("pages.directoryDiff.summaryModified")
            }}</span>
            <span class="summary-value c-modified">{{ summary.modified }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{
              t("pages.directoryDiff.summarySame")
            }}</span>
            <span class="summary-value">{{ summary.same }}</span>
          </div>
          <el-divider direction="vertical" />
          <div class="summary-cell">
            <span class="summary-label">{{
              t("pages.directoryDiff.summaryLeftTotal")
            }}</span>
            <span class="summary-value">{{
              formatBytes(summary.totalLeftBytes)
            }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{
              t("pages.directoryDiff.summaryRightTotal")
            }}</span>
            <span class="summary-value">{{
              formatBytes(summary.totalRightBytes)
            }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{
              t("pages.directoryDiff.summaryElapsed")
            }}</span>
            <span class="summary-value">{{ elapsedMs }} ms</span>
          </div>

          <span class="summary-actions">
            <el-button
              size="small"
              text
              :disabled="filtered.length === 0"
              :icon="CopyDocument"
              @click="copyPaths"
              >{{ t("pages.directoryDiff.btnCopyPaths") }}</el-button
            >
            <el-button size="small" text :icon="CopyDocument" @click="copyReport">{{
              t("pages.directoryDiff.btnCopyReport")
            }}</el-button>
          </span>
        </div>

        <el-alert
          v-if="summary.truncated"
          type="warning"
          :closable="false"
          show-icon
          class="truncate-alert"
          :title="t('pages.directoryDiff.truncatedTitle')"
          :description="t('pages.directoryDiff.truncatedDesc')"
        />
        <el-alert
          v-if="summary.warnings.length > 0"
          type="info"
          :closable="false"
          show-icon
          class="truncate-alert"
          :title="
            t('pages.directoryDiff.unreadableTitle', {
              count: summary.warnings.length,
            })
          "
        >
          <div class="warning-list">
            <div
              v-for="(warn, index) in summary.warnings.slice(0, 20)"
              :key="index"
              class="warning-line"
            >
              {{ warningText(warn) }}
            </div>
            <div v-if="summary.warnings.length > 20" class="warning-line">
              {{
                t("pages.directoryDiff.unreadableMore", {
                  count: summary.warnings.length - 20,
                })
              }}
            </div>
          </div>
        </el-alert>
      </el-card>

      <el-card shadow="never" class="result-card">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{
              t("pages.directoryDiff.paneTitle")
            }}</span>
            <span class="pane-actions">
              <el-radio-group v-model="filterKind" size="small">
                <el-radio-button value="changed">{{
                  t("pages.directoryDiff.filterChanged")
                }}</el-radio-button>
                <el-radio-button value="added">{{
                  t("pages.directoryDiff.kinds.added")
                }}</el-radio-button>
                <el-radio-button value="removed">{{
                  t("pages.directoryDiff.kinds.removed")
                }}</el-radio-button>
                <el-radio-button value="modified">{{
                  t("pages.directoryDiff.kinds.modified")
                }}</el-radio-button>
                <el-radio-button value="same">{{
                  t("pages.directoryDiff.kinds.same")
                }}</el-radio-button>
                <el-radio-button value="all">{{
                  t("pages.directoryDiff.filterAll")
                }}</el-radio-button>
              </el-radio-group>
              <el-input
                v-model="keyword"
                size="small"
                class="w-220"
                :placeholder="t('pages.directoryDiff.placeholderKeyword')"
                clearable
              />
              <el-tag size="small" effect="plain"
                >{{ filtered.length }} / {{ items.length }}</el-tag
              >
            </span>
          </div>
        </template>

        <el-table
          :data="filtered"
          class="yd-zebra"
          size="small"
          height="100%"
          stripe
          @row-dblclick="revealRow"
        >
          <el-table-column
            :label="t('pages.directoryDiff.colKind')"
            width="76"
            align="center"
          >
            <template #default="{ row }">
              <el-tag :type="kindTag(row.kind)" size="small" effect="plain">{{
                kindLabel(row.kind)
              }}</el-tag>
            </template>
          </el-table-column>
          <el-table-column
            prop="path"
            :label="t('pages.directoryDiff.colPath')"
            min-width="320"
            show-overflow-tooltip
          />
          <el-table-column
            :label="t('pages.directoryDiff.colLeft')"
            width="110"
            align="right"
          >
            <template #default="{ row }">{{
              row.kind === "added" ? "—" : formatBytes(row.leftSize)
            }}</template>
          </el-table-column>
          <el-table-column
            :label="t('pages.directoryDiff.colRight')"
            width="110"
            align="right"
          >
            <template #default="{ row }">{{
              row.kind === "removed" ? "—" : formatBytes(row.rightSize)
            }}</template>
          </el-table-column>
          <el-table-column
            :label="t('pages.directoryDiff.colDelta')"
            width="110"
            align="right"
          >
            <template #default="{ row }">
              <span :class="deltaClass(row)">{{ sizeDelta(row) }}</span>
            </template>
          </el-table-column>
          <el-table-column
            :label="t('pages.directoryDiff.colReason')"
            width="110"
            align="center"
          >
            <template #default="{ row }">
              <span class="reason-text">{{
                row.reason ? reasonLabel(row.reason) : "—"
              }}</span>
            </template>
          </el-table-column>
          <el-table-column
            :label="t('pages.directoryDiff.colLeftTime')"
            width="150"
          >
            <template #default="{ row }">{{
              row.leftModified || "—"
            }}</template>
          </el-table-column>
          <el-table-column
            :label="t('pages.directoryDiff.colRightTime')"
            width="150"
          >
            <template #default="{ row }">{{
              row.rightModified || "—"
            }}</template>
          </el-table-column>
        </el-table>
      </el-card>
    </template>

    <el-card v-else shadow="never" class="empty-card">
      <el-empty
        :description="errorText || t('pages.directoryDiff.emptyDescription')"
      />
      <div class="empty-hint">
        {{ t("pages.directoryDiff.emptyHint") }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.dir-diff {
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

.path-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

/* 输入框吃掉剩余宽度；英文界面下也不被按钮组挤没 */
.path-input {
  flex: 1;
  min-width: 240px;
}

/* 按钮组不参与压缩，避免窄屏下按钮文字换行 */
.path-actions {
  flex-shrink: 0;
}

.option-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.option-label {
  flex-shrink: 0;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.w-140 {
  width: 140px;
}

.w-220 {
  width: 220px;
}

.w-320 {
  width: 320px;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-placeholder);
}

.summary {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 10px 16px;
  }
}

.summary-row {
  display: flex;
  align-items: center;
  gap: 20px;
  flex-wrap: wrap;
}

.summary-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.summary-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: var(--yd-font-base);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.c-added {
  color: var(--el-color-success);
}

.c-removed {
  color: var(--el-color-danger);
}

.c-modified {
  color: var(--el-color-warning);
}

.summary-actions {
  display: flex;
  gap: 4px;
  margin-left: auto;
}

.truncate-alert {
  margin-top: 2px;
}

.warning-list {
  max-height: 120px;
  overflow: auto;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
}

.warning-line {
  white-space: pre-wrap;
  word-break: break-all;
}

.result-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 8px 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.delta-up {
  color: var(--el-color-danger);
}

.delta-down {
  color: var(--el-color-success);
}

.delta-flat {
  color: var(--el-text-color-placeholder);
}

.reason-text {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 8px;
    flex: 1;
    min-height: 0;
  }
}

.empty-hint {
  max-width: 620px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-placeholder);
  text-align: center;
}
</style>
