<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { isDomainAvailable } from '@/api/host'
import {
  CODE_LANGUAGE_LABELS,
  generateCode,
  type CodeLanguage,
  type EffectiveRequest,
} from '@/utils/apiClient/codegen'
import { CopyDocument } from '@element-plus/icons-vue'
import { copyText } from '@/api/web'

/**
 * 代码片段面板（清单 ①.10）
 * ----------------------------------------------------------------------------
 * 生成用的是**插值后的实际请求**（与「发送」同一份数据），不是编辑区里的原始模板。
 * 这样复制出去的 curl 可以直接粘贴运行 —— 否则会带着 `{{baseUrl}}` 这种跑不通的占位符。
 *
 * 支持 curl / JavaScript(fetch) / Python(requests) 三种：
 * 这三个覆盖了「贴到终端复现」「贴进前端代码」「贴进脚本」的绝大多数场景，
 * 且生成逻辑是纯文本模板（`codegen.ts`），加新语言只需加一个函数（开闭原则）。
 *
 * 🔴 词条在 `pages.apiClientCodegen.*`（本面板专属）。
 *    生成出来的代码（含其中的注释）属「数据」，不翻译 —— 与
 *    `utils/regexCodegen.ts` 的既有范式一致。
 */
const { t } = useI18n()

const props = defineProps<{
  /** 已完成变量插值的有效请求；无选中请求时为 null */
  request: EffectiveRequest | null
  /** 生成不出来的原因（如 gRPC 需要 .proto，curl 表达不了）*/
  hint?: string
}>()

const language = ref<CodeLanguage>('curl')
const clipboardAvailable = isDomainAvailable('native')

const code = computed(() => {
  if (!props.request) return ''
  try {
    return generateCode(language.value, props.request)
  } catch (cause: unknown) {
    // 生成失败不该把面板打成异常态 —— 给一行可见的说明即可
    return t('pages.apiClientCodegen.errGenerate', {
      msg: cause instanceof Error ? cause.message : String(cause),
    })
  }
})

/** 复制内容。 */
async function copy(): Promise<void> {
  if (!code.value) return
  try {
    if (clipboardAvailable) {
      await copyText(code.value)
    } else {
      await navigator.clipboard.writeText(code.value)
    }
    ElMessage.success(
      t('pages.apiClientCodegen.msgCopied', { lang: CODE_LANGUAGE_LABELS[language.value] }),
    )
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.apiClientCodegen.errCopy', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    )
  }
}
</script>

<template>
  <div class="codegen">
    <div class="codegen__bar">
      <el-radio-group v-model="language" size="small">
        <el-radio-button
          v-for="(label, key) in CODE_LANGUAGE_LABELS"
          :key="key"
          :value="key"
        >
          {{ label }}
        </el-radio-button>
      </el-radio-group>

      <el-button link size="small" :disabled="!code" :icon="CopyDocument" @click="copy">{{
        t('pages.apiClientCodegen.btnCopy')
      }}</el-button>
    </div>

    <el-alert
      v-if="hint"
      class="codegen__hint"
      type="info"
      :closable="false"
      show-icon
      :title="hint"
    />

    <pre v-if="code" class="codegen__code mono">{{ code }}</pre>
    <el-empty
      v-else
      :image-size="60"
      :description="t('pages.apiClientCodegen.emptyNoRequest')"
    />
  </div>
</template>

<style scoped lang="scss">
.codegen {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;

  &__bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    margin-bottom: 8px;
    flex: none;
  }

  &__hint {
    margin-bottom: 8px;
    flex: none;
  }

  &__code {
    flex: 1;
    min-height: 0;
    margin: 0;
    padding: 10px 12px;
    border-radius: 6px;
    background: var(--el-fill-color-light);
    font-size: var(--yd-font-xs);
    line-height: 1.6;
    overflow: auto;
    white-space: pre;
    tab-size: 2;
  }
}
</style>
