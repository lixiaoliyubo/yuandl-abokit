<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";
import { hostApi, isDomainAvailable } from "@/api/host";
import {
  bodyKindLabelKey,
  parseCurl,
  type CurlParseResult,
  type CurlWarning,
} from "@/utils/curlParser";
import { HttpMethodCode, methodColor } from "@/utils/apiClient/model";
import { Delete, Document, DocumentCopy, Upload } from '@element-plus/icons-vue';

/**
 * 导入 cURL 对话框（清单 ⑧.64）
 * ----------------------------------------------------------------------------
 * 只做「文本 → 解析结果 → 交给调用方落地」三段，**不碰宿主、不写库**：
 * 落成新请求还是覆盖当前请求，由主视图决定（同一份解析结果两种去处，
 * 把落库逻辑留在主视图才不会出现两套保存代码）。
 *
 * 🔴 解析器（`utils/curlParser.ts`）只回稳定码，文案全部在这里 `t()` ——
 *    切语言时提示立即跟着变，不会留旧语言。
 *
 * 🔴 「填入示例」的示例命令是**数据**（要能真的粘贴运行），不做翻译；
 *    与 `regexCodegen` / `codegen` 的既有范式一致。
 */
const { t } = useI18n();

const props = defineProps<{
  /** 对话框可见性 */
  modelValue: boolean;
  /** 当前是否选中了一个请求（决定「覆盖当前请求」是否可选） */
  hasRequest: boolean;
}>();

const emit = defineEmits<{
  "update:modelValue": [value: boolean];
  /** 用户确认导入：`overlay` 为真表示覆盖当前请求，否则新建 */
  apply: [payload: { overlay: boolean; result: CurlParseResult }];
}>();

/** 示例命令（含 `\` 续行与单引号，覆盖最常见的浏览器「Copy as cURL」形态） */
const SAMPLE = `curl 'https://api.example.com/users?page=1&size=20' \\
  -H 'accept: application/json' \\
  -H 'content-type: application/json' \\
  --data-raw '{"name":"Ada","role":"admin"}'`;

/** 输入的命令文本 */
const text = ref("");
/** 导入目标：true = 覆盖当前请求，false = 新建请求 */
const overlay = ref(true);

/** 双向绑定可见性 */
const visible = computed<boolean>({
  get: () => props.modelValue,
  set: (value) => emit("update:modelValue", value),
});

// 每次打开都把目标重置为「有选中请求就覆盖」—— 上一次的选择不该跨会话残留
watch(
  () => props.modelValue,
  (open) => {
    if (open) overlay.value = props.hasRequest;
  },
);

/** 解析结果（输入为空时也是 `ok:false`，但错误不展示） */
const parsed = computed<CurlParseResult>(() => parseCurl(text.value));

/** 是否已有输入 */
const hasText = computed<boolean>(() => text.value.trim().length > 0);

/** 是否展示解析错误（空输入不算错误，属「还没开始」） */
const showError = computed<boolean>(() => hasText.value && !parsed.value.ok);

/** 解析错误文案 */
const errorText = computed<string>(() =>
  parsed.value.error ? t(`pages.apiClientCurl.err.${parsed.value.error}`) : "",
);

/** 方法徽标配色（未知方法回退到中性色） */
const methodBadgeColor = computed<string>(() => {
  const code = HttpMethodCode[parsed.value.method as keyof typeof HttpMethodCode];
  return code === undefined ? "var(--el-text-color-regular)" : methodColor(code);
});

/** 预览里展示的请求头（最多 6 条，其余收成 `+N`） */
const headerPreview = computed(() =>
  parsed.value.headers.slice(0, 6).map((item) => `${item.key}: ${item.value}`),
);

/** 预览里展示的选项徽标 */
const optionChips = computed<string[]>(() => {
  const chips: string[] = [];
  const options = parsed.value.options;
  if (options.followRedirects) {
    chips.push(
      t("pages.apiClientCurl.optFollow", { count: options.maxRedirects || 10 }),
    );
  }
  if (options.ignoreSslErrors) chips.push(t("pages.apiClientCurl.optInsecure"));
  if (options.proxyUrl) {
    chips.push(t("pages.apiClientCurl.optProxy", { url: options.proxyUrl }));
  }
  if (options.timeoutMs) {
    chips.push(t("pages.apiClientCurl.optTimeout", { ms: options.timeoutMs }));
  }
  if (parsed.value.basicAuth) {
    chips.push(
      t("pages.apiClientCurl.authBasic", {
        user: parsed.value.basicAuth.username,
      }),
    );
  }
  return chips;
});

/** 请求体摘要（urlencoded / form-data 显示项数） */
const bodySummary = computed<string>(() => {
  const result = parsed.value;
  if (result.bodyKind === "none") return t("pages.apiClientCurl.noBody");
  const label = t(bodyKindLabelKey(result.bodyKind));
  if (result.bodyKind === "urlencoded" && result.urlencoded.length > 0) {
    return `${label} · ${result.urlencoded.length}`;
  }
  if (result.bodyKind === "formdata" && result.formFields.length > 0) {
    return `${label} · ${result.formFields.length}`;
  }
  if (result.bodyKind === "binary" && result.binaryFile) {
    return `${label} · ${result.binaryFile}`;
  }
  return label;
});

/** 告警文案（键名与解析器的稳定码一一对应） */
function warnText(warning: CurlWarning): string {
  return t(`pages.apiClientCurl.warn.${warning.code}`, {
    detail: warning.detail ?? "",
  });
}

/** 从系统剪贴板读取（宿主可用走宿主，浏览器里退回标准 API） */
async function pasteFromClipboard(): Promise<void> {
  try {
    if (isDomainAvailable("native")) {
      text.value = (await hostApi.native.readClipboardText()).text;
      return;
    }
    text.value = await navigator.clipboard.readText();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.apiClientCurl.errClipboard", {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    );
  }
}

/** 填入示例 */
function fillSample(): void {
  text.value = SAMPLE;
}

/** 清空输入 */
function clearText(): void {
  text.value = "";
}

/** 确认导入 */
function confirm(): void {
  if (!parsed.value.ok) return;
  emit("apply", {
    overlay: overlay.value && props.hasRequest,
    result: parsed.value,
  });
  visible.value = false;
  text.value = "";
}
</script>

<template>
  <el-dialog
    v-model="visible"
    :title="t('pages.apiClientCurl.title')"
    width="680px"
    align-center
    append-to-body
    :close-on-click-modal="false"
    class="curl-import"
  >
    <p class="curl-import__subtitle">{{ t("pages.apiClientCurl.subtitle") }}</p>

    <div class="curl-import__bar">
      <el-button link size="small" :icon="DocumentCopy" @click="pasteFromClipboard">
        {{ t("pages.apiClientCurl.paste") }}
      </el-button>
      <el-button link size="small" :icon="Document" @click="fillSample">
        {{ t("pages.apiClientCurl.sample") }}
      </el-button>
      <el-button
        link
        size="small"
        :disabled="!hasText"
        :icon="Delete"
        @click="clearText"
      >
        {{ t("pages.apiClientCurl.clear") }}
      </el-button>
      <span class="curl-import__spacer" />
      <el-radio-group v-model="overlay" size="small">
        <el-radio-button :value="true" :disabled="!hasRequest">
          {{ t("pages.apiClientCurl.targetOverlay") }}
        </el-radio-button>
        <el-radio-button :value="false">
          {{ t("pages.apiClientCurl.targetNew") }}
        </el-radio-button>
      </el-radio-group>
    </div>

    <el-input
      v-model="text"
      type="textarea"
      :rows="8"
      spellcheck="false"
      resize="vertical"
      class="curl-import__input"
      :placeholder="t('pages.apiClientCurl.placeholder')"
    />

    <p v-if="overlay && hasRequest" class="curl-import__hint">
      {{ t("pages.apiClientCurl.targetOverlayHint") }}
    </p>
    <p v-else-if="!overlay" class="curl-import__hint">
      {{ t("pages.apiClientCurl.targetNewHint") }}
    </p>

    <div class="curl-import__preview">
      <div class="curl-import__preview-head">
        <span class="curl-import__preview-title">{{
          t("pages.apiClientCurl.preview")
        }}</span>
      </div>

      <p v-if="!hasText" class="curl-import__empty">
        {{ t("pages.apiClientCurl.previewEmpty") }}
      </p>

      <p v-else-if="showError" class="curl-import__error">{{ errorText }}</p>

      <template v-else>
        <div class="curl-import__line">
          <span
            class="curl-import__method"
            :style="{ color: methodBadgeColor }"
            >{{ parsed.method }}</span
          >
          <span class="curl-import__url" :title="parsed.url">{{
            parsed.url
          }}</span>
        </div>

        <dl class="curl-import__meta">
          <dt>{{ t("pages.apiClientCurl.labelBody") }}</dt>
          <dd>{{ bodySummary }}</dd>
          <dt>{{ t("pages.apiClientCurl.labelHeaders") }}</dt>
          <dd>
            <template v-if="parsed.headers.length === 0">{{
              t("pages.apiClientCurl.noHeaders")
            }}</template>
            <template v-else>
              <span class="curl-import__chips">
                <span
                  v-for="item in headerPreview"
                  :key="item"
                  class="curl-import__chip"
                  :title="item"
                  >{{ item }}</span
                >
                <span
                  v-if="parsed.headers.length > headerPreview.length"
                  class="curl-import__chip"
                  >+{{ parsed.headers.length - headerPreview.length }}</span
                >
              </span>
            </template>
          </dd>
          <template v-if="optionChips.length > 0">
            <dt>{{ t("pages.apiClientCurl.labelOptions") }}</dt>
            <dd>
              <span class="curl-import__chips">
                <span
                  v-for="chip in optionChips"
                  :key="chip"
                  class="curl-import__chip"
                  >{{ chip }}</span
                >
              </span>
            </dd>
          </template>
        </dl>

        <div v-if="parsed.warnings.length > 0" class="curl-import__warns">
          <p class="curl-import__warns-title">
            {{ t("pages.apiClientCurl.warnTitle") }}
          </p>
          <ul class="curl-import__warns-list">
            <li v-for="(warning, index) in parsed.warnings" :key="index">
              {{ warnText(warning) }}
            </li>
          </ul>
        </div>
      </template>
    </div>

    <template #footer>
      <el-button size="small" @click="visible = false">
        {{ t("pages.apiClientCurl.btnCancel") }}
      </el-button>
      <el-button
        type="primary"
        size="small"
        :disabled="!parsed.ok"
        :icon="Upload"
        @click="confirm"
      >
        {{ t("pages.apiClientCurl.btnImport") }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped lang="scss">
.curl-import {
  &__subtitle {
    margin: 0 0 10px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    line-height: 1.6;
  }

  &__bar {
    display: flex;
    align-items: center;
    gap: 10px;
    margin-bottom: 8px;

    // 按钮组之间不要贴死（link 按钮自带 padding 很窄）
    :deep(.el-button + .el-button) {
      margin-left: 0;
    }
  }

  &__spacer {
    flex: 1;
  }

  &__input {
    :deep(.el-textarea__inner) {
      font-family: var(--yd-font-mono);
      font-size: var(--yd-font-xs);
      line-height: 1.6;
      tab-size: 2;
    }
  }

  &__hint {
    margin: 6px 0 0;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  &__preview {
    margin-top: 12px;
    padding: 10px 12px;
    border: 1px solid var(--yd-border-subtle);
    border-radius: 6px;
    background: var(--el-fill-color-light);
    min-height: 88px;
  }

  &__preview-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 8px;
  }

  &__preview-title {
    font-size: var(--yd-font-xs);
    font-weight: 600;
    color: var(--el-text-color-regular);
  }

  &__empty,
  &__error {
    margin: 0;
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }

  &__empty {
    color: var(--el-text-color-secondary);
  }

  &__error {
    color: var(--el-color-danger);
  }

  &__line {
    display: flex;
    align-items: baseline;
    gap: 8px;
    min-width: 0;
  }

  &__method {
    flex: none;
    font-family: var(--yd-font-mono);
    font-size: var(--yd-font-xs);
    font-weight: 600;
  }

  &__url {
    flex: 1;
    min-width: 0;
    font-family: var(--yd-font-mono);
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-regular);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__meta {
    display: grid;
    grid-template-columns: auto 1fr;
    gap: 4px 12px;
    margin: 8px 0 0;
    font-size: var(--yd-font-xs);

    dt {
      color: var(--el-text-color-secondary);
      white-space: nowrap;
    }

    dd {
      margin: 0;
      min-width: 0;
      color: var(--el-text-color-regular);
      overflow-wrap: anywhere;
    }
  }

  &__chips {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }

  &__chip {
    max-width: 100%;
    padding: 1px 6px;
    border-radius: 4px;
    background: var(--el-fill-color-dark);
    font-family: var(--yd-font-mono);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__warns {
    margin-top: 10px;
    padding-top: 8px;
    border-top: 1px dashed var(--yd-border-subtle);
  }

  &__warns-title {
    margin: 0 0 4px;
    font-size: var(--yd-font-xs);
    font-weight: 600;
    color: var(--el-color-warning);
  }

  &__warns-list {
    margin: 0;
    padding-left: 16px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    line-height: 1.7;
  }
}
</style>
