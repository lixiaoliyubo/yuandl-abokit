<!--
  工具：文件校验批量生成（菜单：编码与加密）
  路由：/management/hash-list
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、@/api/bridge
-->

<script setup lang="ts">
/**
 * 文件校验批量生成 —— 选/拖目录 → 宿主流式哈希（MD5/SHA1/SHA256/SHA512）→ 清单表格 + CSV 导出
 * 发布安装包核对用；单文件超限跳过不中断
 *
 * 🔴 界面文案全部走 vue-i18n（词条在 `src/locales/pages/hashList.ts`）；
 *    哈希值 / 文件路径 / 算法名是数据，不翻译。
 */

import { CopyDocument, Download, FolderOpened, VideoPlay } from "@element-plus/icons-vue";
import { hostApi } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import { hasMessage } from "@/locales";
import type { HashDirectoryError, HashDirectoryRow } from "@/types/host";
defineOptions({ name: "management-hash-list" });

const { t } = useI18n();

const dir = ref("");
const recursive = ref(true);
const pattern = ref("");
const algorithms = ref<string[]>(["SHA256"]);
const maxBytesMb = ref(512);
const loading = ref(false);
const result = ref<HashDirectoryRow[]>([]);
const meta = ref<{
  directory: string;
  fileCount: number;
  totalBytes: number;
  elapsedMs: number;
  errors: HashDirectoryError[];
} | null>(null);
const shownAlg = ref("SHA256");

const ALG_OPTS = ["MD5", "SHA1", "SHA256", "SHA512"];

/** 返回格式化尺寸。 */
function fmtSize(n: number): string {
  if (n < 1024) return `${n} B`;
  if (n < 1024 ** 2) return `${(n / 1024).toFixed(1)} KB`;
  if (n < 1024 ** 3) return `${(n / 1024 ** 2).toFixed(1)} MB`;
  return `${(n / 1024 ** 3).toFixed(2)} GB`;
}

/** 渲染跳过 / 失败原因：按宿主给的词条键渲染，缺词条时回落到键名。 */
function hashErrorText(entry: HashDirectoryError): string {
  const key = entry.messageKey;
  return key && hasMessage(key)
    ? t(key, entry.messageParams ?? {})
    : entry.path;
}

/** 选取目录。 */
async function pickDir() {
  try {
    const r = await hostApi.file.pickFolder({
      title: t("pages.hashList.pickDirTitle"),
    });
    if (!r.canceled && r.path) {
      dir.value = r.path;
      void scan();
    }
  } catch (e) {
    ElMessage.error(
      t("pages.hashList.pickDirFailed", { msg: formatHostError(e) }),
    );
  }
}

/** 丢弃加载。 */
function dropLoad(ev: DragEvent) {
  ev.preventDefault();
  const f = ev.dataTransfer?.files?.[0];
  // 浏览器只能拿到文件名拿不到完整路径；目录拖拽走宿主文件桥不可行，提示用选择按钮
  void f;
  ElMessage.info(t("pages.hashList.dropNotSupported"));
}

/** 扫描。 */
async function scan() {
  if (!dir.value.trim()) {
    ElMessage.warning(t("pages.hashList.needDir"));
    return;
  }
  if (algorithms.value.length === 0) {
    ElMessage.warning(t("pages.hashList.needAlgorithm"));
    return;
  }
  loading.value = true;
  result.value = [];
  meta.value = null;
  try {
    const r = await hostApi.file.hashDirectory({
      path: dir.value.trim(),
      recursive: recursive.value,
      algorithms: algorithms.value,
      pattern: pattern.value.trim() || undefined,
      maxBytes: maxBytesMb.value * 1024 * 1024,
    });
    result.value = r.files;
    shownAlg.value = algorithms.value[0]!;
    meta.value = {
      directory: r.directory,
      fileCount: r.fileCount,
      totalBytes: r.totalBytes,
      elapsedMs: r.elapsedMs,
      errors: r.errors ?? [],
    };
    if (r.files.length === 0) ElMessage.info(t("pages.hashList.noFiles"));
    else
      ElMessage.success(
        t("pages.hashList.computed", {
          count: r.fileCount,
          size: fmtSize(r.totalBytes),
          elapsed: (r.elapsedMs / 1000).toFixed(1),
        }),
      );
  } catch (e) {
    ElMessage.error(
      t("pages.hashList.scanFailed", { msg: formatHostError(e) }),
    );
  } finally {
    loading.value = false;
  }
}

const tableRows = computed(() =>
  result.value.map((r, i) => ({
    idx: i + 1,
    ...r,
    hash: r.hashes[shownAlg.value] ?? "—",
  })),
);

/** 导出 CSV。 */
function exportCsv(alg?: string) {
  if (!result.value.length) return;
  const useAlgs = alg ? [alg] : algorithms.value;
  const header = [
    t("pages.hashList.colName"),
    t("pages.hashList.csvHeaderPath"),
    t("pages.hashList.csvHeaderSize"),
    ...useAlgs,
  ];
  const base = meta.value?.directory ?? "";
  const lines = [header.join(",")];
  for (const r of result.value) {
    const rel = r.path.startsWith(base)
      ? r.path.slice(base.length).replace(/^\\/, "")
      : r.path;
    const cells = [
      r.name,
      rel,
      String(r.size),
      ...useAlgs.map((a) => r.hashes[a] ?? ""),
    ];
    lines.push(cells.map((c) => `"${c.replace(/"/g, '""')}"`).join(","));
  }
  const blob = new Blob(["\uFEFF" + lines.join("\r\n")], {
    type: "text/csv;charset=utf-8",
  });
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = t("pages.hashList.csvFileName", {
    alg: alg ?? "ALL",
    date: new Date().toISOString().slice(0, 10),
  });
  a.click();
  URL.revokeObjectURL(a.href);
}

/** 复制哈希。 */
async function copyHash(row: HashDirectoryRow & { hash: string }) {
  try {
    await navigator.clipboard.writeText(`${row.hash} *${row.name}`);
    ElMessage.success(t("pages.hashList.copyHashDone"));
  } catch {
    ElMessage.error(t("pages.hashList.copyFailed"));
  }
}

/** 复制全部。 */
function copyAll(alg: string) {
  void copyBulk(alg);
}

/** 复制批量。 */
async function copyBulk(alg: string) {
  const lines = result.value.map((r) => `${r.hashes[alg] ?? ""} *${r.name}`);
  try {
    await navigator.clipboard.writeText(lines.join("\n"));
    ElMessage.success(
      t("pages.hashList.copyBulkDone", { count: lines.length, alg }),
    );
  } catch {
    ElMessage.error(t("pages.hashList.copyFailed"));
  }
}
</script>

<template>
  <div class="hashlist-page" @dragover.prevent @drop="dropLoad">
    <el-card shadow="never">
      <div class="opt-bar">
        <el-button type="primary" :icon="FolderOpened" @click="pickDir">
          {{ t("pages.hashList.pickDir") }}
        </el-button>
        <code v-if="dir" class="mono dir-label">{{ dir }}</code>
        <el-checkbox v-model="recursive">{{
          t("pages.hashList.recursive")
        }}</el-checkbox>
        <el-input
          v-model="pattern"
          :placeholder="t('pages.hashList.patternPlaceholder')"
          clearable
          class="pattern-input mono"
        />
        <span class="dim">{{ t("pages.hashList.algorithm") }}</span>
        <el-checkbox-group v-model="algorithms">
          <el-checkbox v-for="a in ALG_OPTS" :key="a" :value="a">{{
            a
          }}</el-checkbox>
        </el-checkbox-group>
        <span class="dim">{{ t("pages.hashList.maxFileSize") }}</span>
        <el-input-number
          v-model="maxBytesMb"
          :min="1"
          :max="4096"
        />
        <span class="dim">MB</span>
        <el-button :loading="loading" :icon="VideoPlay" @click="scan">{{
          t("pages.hashList.start")
        }}</el-button>
      </div>
      <div class="dim tip">{{ t("pages.hashList.tip") }}</div>
    </el-card>

    <el-card v-if="meta" shadow="never" class="result-card">
      <template #header>
        <div class="head">
          <span>
            {{
              t("pages.hashList.summary", {
                count: meta.fileCount,
                size: fmtSize(meta.totalBytes),
                elapsed: (meta.elapsedMs / 1000).toFixed(1),
              })
            }}
            <el-tag
              v-if="meta.errors.length"
              size="small"
              type="warning"
              class="ml"
            >
              {{ t("pages.hashList.skipped", { count: meta.errors.length }) }}
            </el-tag>
          </span>
          <div class="ops">
            <el-radio-group v-model="shownAlg">
              <el-radio-button v-for="a in algorithms" :key="a" :value="a">{{
                a
              }}</el-radio-button>
            </el-radio-group>
            <el-button
              :icon="CopyDocument"
              size="small"
              @click="copyAll(shownAlg)"
            >
              {{ t("pages.hashList.copyAll") }}
            </el-button>
            <el-dropdown @command="exportCsv">
              <el-button type="primary" :icon="Download" size="small">
                {{ t("pages.hashList.exportCsv") }}
              </el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item :command="shownAlg">
                    {{ t("pages.hashList.onlyColumn", { alg: shownAlg }) }}
                  </el-dropdown-item>
                  <el-dropdown-item :command="undefined" divided>
                    {{ t("pages.hashList.allColumns") }}
                  </el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
        </div>
      </template>
      <el-alert
        v-if="meta.errors.length"
        type="warning"
        :closable="false"
        class="err-list"
      >
        <div
          v-for="(e, i) in meta.errors.slice(0, 5)"
          :key="i"
          class="mono err-line"
        >
          {{ hashErrorText(e) }}
        </div>
        <div v-if="meta.errors.length > 5" class="dim">
          {{ t("pages.hashList.moreErrors", { count: meta.errors.length }) }}
        </div>
      </el-alert>
      <div class="table-area">
        <el-table
          :data="tableRows"
          stripe
          size="small"
          height="100%"
          v-loading="loading"
        >
          <el-table-column prop="idx" label="#" width="64" />
          <el-table-column
            prop="name"
            :label="t('pages.hashList.colName')"
            min-width="200"
            show-overflow-tooltip
          />
          <el-table-column :label="t('pages.hashList.colSize')" width="100">
            <template #default="{ row }">{{ fmtSize(row.size) }}</template>
          </el-table-column>
          <el-table-column prop="hash" :label="shownAlg" min-width="320">
            <template #default="{ row }">
              <code class="mono hash">{{ row.hash }}</code>
            </template>
          </el-table-column>
          <el-table-column width="70" align="right">
            <template #default="{ row }">
              <el-button
                :icon="CopyDocument"
                text
                size="small"
                @click="copyHash(row)"
              />
            </template>
          </el-table-column>
        </el-table>
      </div>
    </el-card>
    <el-empty
      v-else-if="!loading"
      :description="t('pages.hashList.emptyHint')"
    />
  </div>
</template>

<style scoped lang="scss">
.hashlist-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
  height: 100%;
  min-height: 0;
}

// 选项卡固定高度，结果卡撑满剩余空间，表格在卡内自适应滚动
.hashlist-page > .el-card:first-child {
  flex-shrink: 0;
}

.result-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
}

.table-area {
  flex: 1;
  min-height: 200px;
  display: flex;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;

  .ops {
    display: flex;
    align-items: center;
    gap: 10px;
    flex-wrap: wrap;
  }
}

.mono {
  font-family: Consolas, "Courier New", monospace;
  font-size: var(--ydl-font-xs);
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}

.ml {
  margin-left: 8px;
}

.opt-bar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;

  .dir-label {
    padding: 4px 10px;
    background: var(--el-fill-color-light);
    border-radius: 4px;
    max-width: 320px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .pattern-input {
    width: 220px;
  }
}

.tip {
  margin-top: 10px;
}

.hash {
  word-break: break-all;
}

.err-list {
  margin-bottom: 10px;

  .err-line {
    font-size: var(--ydl-font-xs);
  }
}
</style>

