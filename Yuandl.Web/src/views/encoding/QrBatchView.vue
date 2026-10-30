<script setup lang="ts">
/**
 * 二维码批量生成 —— 多条内容循环走宿主 ZXing（native.BarcodeGenerate）出图，
 * 预览网格 + 一键导出到所选目录（file.WriteBase64 逐张落 PNG）
 */
import { ref, computed } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import { Delete, FolderOpened, Picture, Plus, Upload } from "@element-plus/icons-vue";
import { useI18n } from "vue-i18n";
import { hostApi } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import type { BarcodeGenerateInput } from "@/types/host";
defineOptions({ name: "encoding-qr-batch" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/qrBatch.ts` 的 `qrBatch` 命名空间下。
 */
const { t } = useI18n();

interface Row {
  key: number;
  content: string;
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
  // 从剪贴板读多行文本，每行一条批量建行
  navigator.clipboard
    .readText()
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
      const r = await hostApi.barcode.generate(buildInput(row));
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

/** 导出全部。 */
async function exportAll(): Promise<void> {
  if (results.value.size === 0) {
    ElMessage.warning(t("pages.qrBatch.generateFirst"));
    return;
  }
  const pick = await hostApi.file.pickFolder({
    title: t("pages.qrBatch.pickExportDir"),
  });
  if (!pick.path) return;
  exporting.value = true;
  let ok = 0;
  try {
    for (const row of validRows.value) {
      const r = results.value.get(row.key);
      if (!r) continue;
      const name = (row.fileName.trim() || `qr-${row.key}`).replace(
        /[\\/:*?"<>|]/g,
        "_",
      );
      await hostApi.file.writeBase64(`${pick.path}\\${name}.png`, r.base64);
      ok++;
    }
    ElMessageBox.alert(
      t("pages.qrBatch.exported", { count: ok, path: pick.path }),
      t("pages.qrBatch.exportDoneTitle"),
      {
        type: "success",
      },
    );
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
          size="small"
        />
        <span>{{ $t("pages.qrBatch.marginLabel") }}</span>
        <el-input-number v-model="margin" :min="0" :max="10" size="small" />
        <span>{{ $t("pages.qrBatch.errorLevelLabel") }}</span>
        <el-select v-model="errorLevel" size="small" style="width: 70px">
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
    font-size: var(--yd-font-xs);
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
}

.no-img {
  color: var(--el-text-color-placeholder);
}
</style>

