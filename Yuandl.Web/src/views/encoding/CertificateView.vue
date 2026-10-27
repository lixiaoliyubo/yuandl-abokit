<script setup lang="ts">
import { formatHostError } from "@/api/bridge";
import { computed, ref, watch } from "vue";
import { ElMessage } from "element-plus";
import { useI18n } from "vue-i18n";
import { hostApi, isDomainAvailable } from "@/api/host";
import {
  extractDropFiles,
  hasDropFiles,
  resolveDroppedFilePaths,
} from "@/api/drop";
import { hasMessage } from "@/locales";
defineOptions({ name: "encoding-certificate" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/certificate.ts` 的 `certificate` 命名空间下。
 */
const { t } = useI18n();

/**
 * 证书解析
 * ----------------------------------------------------------------------------
 * 证书解码（X509Certificate2 + ASN.1 扩展解析）在 C# 侧（`file.DecodeCertificate` / `file.ParseCertificateFile`），
 * 前端只做参数收集与结果展示（「加密证书」边界 → 走桥接）。
 *
 * 两个入口（「打开证书文件」按钮 / 拖拽投放）走同一条 C# 路径。
 */

const fileBridgeAvailable = isDomainAvailable("file");

/** 旧 `CertificatePageViewModel.AllowedFileExtensions`：`.cer;.crt;.pfx;.pem` */
const ALLOWED_EXTENSIONS = [".cer", ".crt", ".pfx", ".pem"];

const inputValue = ref("");
const passwordValue = ref("");
const outputValue = ref("");
const certificateFile = ref("");

/** 拖拽进入的嵌套层数（dragenter/dragleave 在子元素间穿梭会成对增减，须计数而非布尔） */
const dragDepth = ref(0);
const dragActive = computed(() => dragDepth.value > 0);

let timer: ReturnType<typeof setTimeout> | null = null;

/** 返回错误文本。 */
function errorText(cause: unknown): string {
  return formatHostError(cause);
}

/** 返回扩展名。 */
function extensionOf(fileName: string): string {
  const dot = fileName.lastIndexOf(".");
  return dot < 0 ? "" : fileName.slice(dot).toLowerCase();
}

/** 调度解码。 */
function scheduleDecode(): void {
  if (timer) clearTimeout(timer);
  timer = setTimeout(() => {
    void decode();
  }, 200);
}

/** 渲染宿主提示：优先词条键，否则用解码文本。 */
function decodedText(result: {
  decoded: string;
  messageKey?: string | null;
}): string {
  if (result.messageKey) {
    return hasMessage(result.messageKey)
      ? t(result.messageKey)
      : result.messageKey;
  }
  return result.decoded;
}

/** 解码。 */
async function decode(): Promise<void> {
  if (!inputValue.value) {
    outputValue.value = "";
    return;
  }
  try {
    const result = await hostApi.file.decodeCertificate(
      inputValue.value,
      passwordValue.value,
    );
    outputValue.value = decodedText(result);
  } catch (cause: unknown) {
    outputValue.value = t("pages.certificate.decodeFailed", {
      msg: errorText(cause),
    });
  }
}

watch([inputValue, passwordValue], scheduleDecode);

/** 读取并解码指定路径的证书（两个入口共用） */
async function loadCertificateFile(path: string): Promise<void> {
  certificateFile.value = path;
  const result = await hostApi.file.parseCertificateFile(path);
  inputValue.value = result.raw ?? "";
  outputValue.value = decodedText(result);
}

/** 响应打开文件事件。 */
async function onOpenFile(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning(t("pages.certificate.bridgeUnavailable"));
    return;
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.certificate.pickTitle"),
      filter: t("pages.certificate.pickFilter"),
    });
    if (picked.canceled || !picked.paths.length) return;
    await loadCertificateFile(picked.paths[0]);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.openFailed", { msg: errorText(cause) }),
    );
  }
}

// ---------------------------------------------------------------------------
// 拖拽投放
// ---------------------------------------------------------------------------

function onDragEnter(event: DragEvent): void {
  if (!hasDropFiles(event)) return;
  dragDepth.value += 1;
}

/** 响应拖拽超出事件。 */
function onDragOver(event: DragEvent): void {
  if (!hasDropFiles(event)) return;
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = "copy";
  }
  dragDepth.value = Math.max(dragDepth.value, 1);
}

/** 响应拖拽离开事件。 */
function onDragLeave(): void {
  // 不判 hasDropFiles：离开时 types 未必还在，判了会让计数卡住、高亮不灭
  dragDepth.value = Math.max(0, dragDepth.value - 1);
}

/** 响应丢弃事件。 */
async function onDrop(event: DragEvent): Promise<void> {
  dragDepth.value = 0;

  const files = extractDropFiles(event);
  if (!files.length) return;

  const file = files[0];
  const extension = extensionOf(file.name);
  if (!ALLOWED_EXTENSIONS.includes(extension)) {
    ElMessage.error(
      t("pages.certificate.unsupportedType", {
        ext: extension || file.name,
        supported: ALLOWED_EXTENSIONS.join(" / "),
      }),
    );
    return;
  }

  if (!fileBridgeAvailable) {
    ElMessage.warning(t("pages.certificate.bridgeUnavailable"));
    return;
  }

  const paths = await resolveDroppedFilePaths([file]);
  if (!paths.length) {
    ElMessage.error(t("pages.certificate.dropPathFailed"));
    return;
  }

  try {
    await loadCertificateFile(paths[0]);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.loadFailed", { msg: errorText(cause) }),
    );
  }
}

/** 复制内容。 */
async function copy(text: string): Promise<void> {
  if (!text) return;
  try {
    await hostApi.native.copyText(text);
    ElMessage.success(t("pages.certificate.copyOk"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.copyFailed", { msg: errorText(cause) }),
    );
  }
}

/** 粘贴内容。 */
async function paste(): Promise<void> {
  try {
    inputValue.value = (await hostApi.native.readClipboardText()).text;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.pasteFailed", { msg: errorText(cause) }),
    );
  }
}
</script>

<template>
  <div class="certificate">
    <el-card shadow="never">
      <!-- 拖拽投放区：虚线矩形 + 整块铺满的按钮 -->
      <div
        class="drop-zone"
        :class="{ 'is-active': dragActive }"
        @dragenter.prevent="onDragEnter"
        @dragover.prevent="onDragOver"
        @dragleave="onDragLeave"
        @drop.prevent="onDrop"
      >
        <el-button class="drop-button" @click="onOpenFile">{{
          $t("pages.certificate.pickFile")
        }}</el-button>
        <span class="drop-hint">
          {{
            $t("pages.certificate.dropHint", {
              exts: ALLOWED_EXTENSIONS.join(" / "),
            })
          }}
        </span>
      </div>

      <div v-if="certificateFile" class="file-path" :title="certificateFile">
        {{ certificateFile }}
      </div>

      <div class="io">
        <el-input
          v-model="inputValue"
          type="textarea"
          :autosize="{ minRows: 3, maxRows: 6 }"
          :placeholder="$t('pages.certificate.inputPlaceholder')"
        />
        <el-input
          v-model="passwordValue"
          type="password"
          :placeholder="$t('pages.certificate.passwordPlaceholder')"
        />
      </div>
      <div class="actions">
        <el-button size="small" @click="paste">{{
          $t("pages.certificate.paste")
        }}</el-button>
        <el-button size="small" @click="copy(inputValue)">{{
          $t("pages.certificate.copyInput")
        }}</el-button>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="output-header">
          <span>{{ $t("pages.certificate.detailTitle") }}</span>
          <el-button size="small" @click="copy(outputValue)">{{
            $t("pages.certificate.copy")
          }}</el-button>
        </div>
      </template>
      <el-input
        v-model="outputValue"
        type="textarea"
        readonly
        class="output"
        :placeholder="$t('pages.certificate.outputPlaceholder')"
      />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → 输出卡 → 输出 textarea。
   输入区按内容自然高度，输出区吃掉剩余高度；页面本身不滚。 */
.certificate {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: hidden;

  /* 输入卡：按内容自然高度，不参与剩余高度分配 */
  > :deep(.el-card:first-child) {
    flex-shrink: 0;
  }

  /* 输出卡：吃掉剩余高度 */
  > :deep(.el-card:last-child) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }

  > :deep(.el-card:last-child .el-card__body) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }
}

.drop-zone {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  /* 🔴 不能太高：输入区是「按内容自然高度」的固定块，占多了会把输出区压扁。
     140px 会让输出区在 800px 高的窗口里只剩 ~160px。 */
  min-height: 96px;
  margin-bottom: 10px;
  border: 2px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  transition:
    border-color 0.2s,
    background-color 0.2s;
}

.drop-zone.is-active {
  border-color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}

.drop-button {
  min-width: 260px;
  height: 40px;
}

.drop-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.file-path {
  margin-bottom: 10px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.io {
  display: flex;
  gap: 10px;
}

.io > * {
  flex: 1;
  min-width: 0;
}

.actions {
  margin-top: 8px;
  display: flex;
  gap: 8px;
}

.output-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

/* 输出 textarea：撑满输出卡剩余高度（模板里已去掉 :rows） */
.output {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.output :deep(textarea) {
  flex: 1;
  min-height: 0;
  height: 100%;
  resize: none;
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}
</style>
