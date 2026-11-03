<!--
  工具：二维码批量生成（菜单：编码与加密）
  路由：/encoding/qr-batch
  前后端链路：@/api/web、@/api/bridge
-->

<script setup lang="ts">
/**
 * 二维码批量生成 —— 多条内容循环出图（`bwip-js`，纯前端），
 * 预览网格 + 一键导出：有目录选择器就逐张落盘，没有就打包成一个 zip 下载。
 */

import { Delete, FolderOpened, Picture, Plus, Upload } from "@element-plus/icons-vue";
import JSZip from "jszip";
import {
  barcodeGenerate,
  downloadBlob,
  pickFolder,
  readClipboardText,
  writeIntoFolder,
} from "@/api/web";
import { formatHostError } from "@/api/bridge";
import type { BarcodeGenerateInput } from "@/types/host";
defineOptions({ name: "encoding-qr-batch" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/qrBatch.ts` 的 `qrBatch` 命名空间下。
 */
const { t } = useI18n();

interface Row {
  /** 行唯一 key（自增序号），用于列表渲染与结果 Map 关联 */
  key: number;
  /** 二维码内容文本（为空的行不参与生成） */
  content: string;
  /** 导出时的文件名（不含扩展名，批量下载按它命名） */
  fileName: string;
}

let keySeed = 1;
const rows = ref<Row[]>([{ key: keySeed++, content: "", fileName: "qr-1" }]);

const size = ref(300);
const margin = ref(2);
const errorLevel = ref("M");
const generating = ref(false);
const exporting = ref(false);

/** key → base64（生成结果预览） */
const results = ref<
  Map<number, { base64: string; width: number; height: number }>
>(new Map());

const doneCount = computed(() => results.value.size);
const validRows = computed(() =>
  rows.value.filter((r) => r.content.trim().length > 0),
);

/** 添加行。 */
function addRow(): void {
  rows.value.push({
    key: keySeed++,
    content: "",
    fileName: `qr-${rows.value.length + 1}`,
  });
}

/** 移除行。 */
function removeRow(key: number): void {
  rows.value = rows.value.filter((r) => r.key !== key);
  results.value.delete(key);
  results.value = new Map(results.value);
}

/** 粘贴行。 */
function pasteLines(): void {
  // 从剪贴板读多行文本，每行一条批量建行（能力层：宿主可用走宿主，不触发浏览器授权弹框）
  readClipboardText()
    .then((text) => {
      const lines = text
        .split(/\r?\n/)
        .map((l) => l.trim())
        .filter(Boolean);
      if (lines.length === 0) return;
      rows.value = lines.map((line, i) => ({
        key: keySeed++,
        content: line,
        fileName: `qr-${i + 1}`,
      }));
      results.value = new Map();
      ElMessage.success(t("pages.qrBatch.imported", { count: lines.length }));
    })
    .catch(() => ElMessage.warning(t("pages.qrBatch.clipboardUnreadable")));
}

/** 构建输入。 */
function buildInput(row: Row): BarcodeGenerateInput {
  return {
    content: row.content.trim(),
    format: "QR_CODE",
    foreground: "#FF000000",
    background: "#FFFFFFFF",
    width: size.value,
    height: size.value,
    margin: margin.value,
    errorLevel: errorLevel.value,
    logoPath: null,
  };
}

/** 生成全部。 */
async function generateAll(): Promise<void> {
  if (validRows.value.length === 0) {
    ElMessage.warning(t("pages.qrBatch.needContent"));
    return;
  }
  generating.value = true;
  const map = new Map<
    number,
    { base64: string; width: number; height: number }
  >();
  try {
    for (const row of validRows.value) {
      const r = await barcodeGenerate(buildInput(row));
      if (r.base64) map.set(row.key, r);
    }
    results.value = map;
    ElMessage.success(t("pages.qrBatch.generated", { count: map.size }));
  } catch (e) {
    ElMessage.error(
      t("pages.qrBatch.generateFailed", { msg: formatHostError(e) }),
    );
  } finally {
    generating.value = false;
  }
}

/** 把行内容收敛成安全的文件名（与导出逻辑共用，宿主与浏览器两侧同一套）。 */
function safeFileName(row: Row): string {
  return (row.fileName.trim() || `qr-${row.key}`).replace(/[\\/:*?"<>|]/g, "_");
}

/**
 * 导出全部。
 *
 * 两条路：
 * - 有目录选择器（桌面端必定有）→ 逐张写进所选目录，与改造前一致；
 * - 没有（非 Chromium / 被禁用）→ 打包成一个 zip 走下载，
 *   比"连续触发 N 次单文件下载"少打扰用户，也不会出现 N 个「另存为」对话框。
 */
async function exportAll(): Promise<void> {
  if (results.value.size === 0) {
    ElMessage.warning(t("pages.qrBatch.generateFirst"));
    return;
  }
  const picked = await pickFolder({
    title: t("pages.qrBatch.pickExportDir"),
  });
  if (picked.canceled) return;
  exporting.value = true;
  let ok = 0;
  try {
    if (picked.dir) {
      for (const row of validRows.value) {
        const r = results.value.get(row.key);
        if (!r) continue;
        await writeIntoFolder(picked.dir, `${safeFileName(row)}.png`, r.base64);
        ok++;
      }
      ElMessageBox.alert(
        t("pages.qrBatch.exported", { count: ok, path: picked.dir.path }),
        t("pages.qrBatch.exportDoneTitle"),
        {
          type: "success",
        },
      );
    } else {
      const zip = new JSZip();
      for (const row of validRows.value) {
        const r = results.value.get(row.key);
        if (!r) continue;
        zip.file(`${safeFileName(row)}.png`, r.base64, { base64: true });
        ok++;
      }
      const blob = await zip.generateAsync({ type: "blob" });
      downloadBlob(blob, `qrcodes-${Date.now()}.zip`);
      ElMessageBox.alert(
        t("pages.qrBatch.exportedZip", { count: ok }),
        t("pages.qrBatch.exportDoneTitle"),
        { type: "success" },
      );
    }
  } catch (e) {
    ElMessage.error(
      t("pages.qrBatch.exportFailed", { msg: formatHostError(e) }),
    );
  } finally {
    exporting.value = false;
  }
}
</script>

<template>
  <div class="qr-batch-page">
    <el-card shadow="never" class="cfg-card">
      <div class="cfg-row">
        <span>{{ $t("pages.qrBatch.sizeLabel") }}</span>
        <el-input-number
          v-model="size"
          :min="100"
          :max="1000"
          :step="50"
        />
        <span>{{ $t("pages.qrBatch.marginLabel") }}</span>
        <el-input-number v-model="margin" :min="0" :max="10" />
        <span>{{ $t("pages.qrBatch.errorLevelLabel") }}</span>
        <el-select v-model="errorLevel" style="width: 70px">
          <el-option
            v-for="lv in ['L', 'M', 'Q', 'H']"
            :key="lv"
            :label="lv"
            :value="lv"
          />
        </el-select>
        <el-button
          type="primary"
          :icon="Picture"
          :loading="generating"
          @click="generateAll"
        >
          {{ $t("pages.qrBatch.generateAll") }}
        </el-button>
        <el-button
          :icon="FolderOpened"
          :loading="exporting"
          :disabled="doneCount === 0"
          @click="exportAll"
        >
          {{ $t("pages.qrBatch.exportToDir", { count: doneCount }) }}
        </el-button>
        <el-button :icon="Plus" @click="addRow">{{
          $t("pages.qrBatch.addRow")
        }}</el-button>
        <el-button :icon="Upload" @click="pasteLines">{{
          $t("pages.qrBatch.importFromClipboard")
        }}</el-button>
      </div>
    </el-card>

    <el-card shadow="never" class="list-card">
      <el-table :data="rows" size="small" height="100%">
        <el-table-column label="#" width="50">
          <template #default="{ $index }">{{ $index + 1 }}</template>
        </el-table-column>
        <el-table-column :label="$t('pages.qrBatch.colContent')">
          <template #default="{ row }">
            <el-input
              v-model="row.content"
              type="textarea"
              :rows="1"
              autosize
              :placeholder="$t('pages.qrBatch.contentPlaceholder')"
            />
          </template>
        </el-table-column>
        <el-table-column :label="$t('pages.qrBatch.colFileName')" width="200">
          <template #default="{ row }">
            <el-input
              v-model="row.fileName"
              :placeholder="$t('pages.qrBatch.fileNamePlaceholder')"
            />
          </template>
        </el-table-column>
        <el-table-column
          :label="$t('pages.qrBatch.colPreview')"
          width="72"
          align="center"
        >
          <template #default="{ row }">
            <el-popover
              v-if="results.get(row.key)"
              placement="left"
              :width="340"
              trigger="hover"
            >
              <template #reference>
                <img
                  class="thumb"
                  :src="`data:image/png;base64,${results.get(row.key)!.base64}`"
                  :alt="$t('pages.qrBatch.previewAlt')"
                />
              </template>
              <img
                style="width: 100%"
                :src="`data:image/png;base64,${results.get(row.key)!.base64}`"
                :alt="$t('pages.qrBatch.previewAltLarge')"
              />
            </el-popover>
            <span v-else class="no-img">—</span>
          </template>
        </el-table-column>
        <el-table-column label="" width="60" align="center">
          <template #default="{ row }">
            <el-button
              :icon="Delete"
              link
              type="danger"
              @click="removeRow(row.key)"
            />
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.qr-batch-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.cfg-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  > span {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.list-card {
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
  }
}

.thumb {
  width: 48px;
  height: 48px;
  object-fit: contain;
  cursor: zoom-in;
  // 表格里的码图缩略：直角白块在斑马纹上很扎眼（2026-11-02 圆角排查）
  border-radius: var(--ydl-radius-md);
}

.no-img {
  color: var(--el-text-color-placeholder);
}
</style>

