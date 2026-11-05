<!--
  工具：多引擎翻译（菜单：AI 助手）
  路由：/ai/translate
  形态：桌面专属（浏览器不可用：Bing/DeepL 网页端点无 CORS，必须走宿主 HttpClient）
  前后端链路：hostApi.translator.translate / getConfig / saveConfig → native.Translate / GetTranslatorConfig / SaveTranslatorConfig
             → Yuandl.Services/Translate/TranslateService.cs（引擎移植自「开发工具集」Yuandl.Extensions.Translator）
-->

<script setup lang="ts">
/**
 * 多引擎翻译页。
 *
 * 引擎：Bing（免密钥）/ 微软 / 百度 / 有道 / DeepL / 自定义 API。
 * 密钥落在 appsettings 的 Translator 段（配置弹窗原值读写）。
 * 语种清单用「语言自称」（English / 日本語 …）—— 语种名跨语言不翻译，是语言选择器的国际惯例；
 * 「自动检测」这类界面语汇仍走 i18n。
 */

import { hostApi } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { CopyDocument, Delete, Loading, Refresh, Setting } from '@element-plus/icons-vue'
import type { TranslateOutcomeDto } from '@/types/host'

defineOptions({ name: 'ai-translate' })

const { t } = useI18n()
const router = useRouter()

/** 引擎清单（键与宿主 TranslateService 的分发分支逐字对齐） */
const ENGINES = [
  { key: 'bing', needKey: false },
  { key: 'microsoft', needKey: true },
  { key: 'baidu', needKey: true },
  { key: 'youdao', needKey: true },
  { key: 'deepl', needKey: false },
  { key: 'api', needKey: true },
] as const

/** 引擎键 → 词条键后缀 */
const engineKeys = Object.fromEntries(ENGINES.map((e) => [e.key, e.key]))

/**
 * 语种清单（语言自称，非界面文案故不进词条）。
 * 🔴 与宿主各引擎 Lang 映射的覆盖范围对齐 —— 加语种要同步宿主 switch。
 */
const LANGS = [
  'zh-CN', 'zh-TW', 'yue', 'en', 'ja', 'ko', 'fr', 'es', 'ru', 'de', 'it',
  'tr', 'pt', 'vi', 'id', 'th', 'ms', 'ar', 'hi', 'fa', 'sv', 'pl', 'nl',
  'uk', 'km', 'mn',
] as const

/** 语言自称表（键 = 规范代码） */
const LANG_NAMES: Record<string, string> = {
  'zh-CN': '简体中文',
  'zh-TW': '繁體中文',
  yue: '粤语',
  en: 'English',
  ja: '日本語',
  ko: '한국어',
  fr: 'Français',
  es: 'Español',
  ru: 'Русский',
  de: 'Deutsch',
  it: 'Italiano',
  tr: 'Türkçe',
  pt: 'Português',
  vi: 'Tiếng Việt',
  id: 'Bahasa Indonesia',
  th: 'ไทย',
  ms: 'Melayu',
  ar: 'العربية',
  hi: 'हिन्दी',
  fa: 'فارسی',
  sv: 'Svenska',
  pl: 'Polski',
  nl: 'Nederlands',
  uk: 'Українська',
  km: 'ខ្មែរ',
  mn: 'Монгол',
}

/** 记忆键（localStorage：上次用的引擎与语种对） */
const LS_ENGINE = 'yd-translate-engine'
const LS_FROM = 'yd-translate-from'
const LS_TO = 'yd-translate-to'

/** 当前引擎 */
const engine = ref(localStorage.getItem(LS_ENGINE) ?? 'bing')
/** 源语言 */
const from = ref(localStorage.getItem(LS_FROM) ?? 'auto')
/** 目标语言 */
const to = ref(localStorage.getItem(LS_TO) ?? 'zh-CN')
/** 原文 */
const source = ref('')
/** 译文 */
const result = ref<TranslateOutcomeDto | null>(null)
/** 翻译中 */
const translating = ref(false)
/** 耗时（毫秒） */
const elapsedMs = ref(0)

/** 配置弹窗 */
const configVisible = ref(false)
/** 配置加载中 */
const configLoading = ref(false)
/** 配置表单（与 appsettings Translator 段同构） */
const configForm = ref<Record<string, Record<string, string>>>({})

/** 交换语种（auto 不能作为目标语言，交换前若是 auto 落到 en） */
function swapLangs(): void {
  const oldFrom = from.value
  from.value = to.value === 'auto' ? 'en' : to.value
  to.value = oldFrom === 'auto' ? 'en' : oldFrom
}

/** 能否翻译（原文非空即可；密钥缺失由引擎回明确错误） */
const canRun = computed(() => source.value.trim().length > 0 && !translating.value)

/** 自动翻译的停止输入判定时长（毫秒）——短了打字中途会连发请求，长了显得迟钝 */
const AUTO_DELAY = 700

/** 自动翻译的定时器 */
let autoTimer: number | undefined

/**
 * 请求序号：只用**最后一次**请求的结果。
 *
 * 🔴 自动翻译会在连续输入时并发多个请求（每个 700ms 静默窗口一个），
 *    HTTP 返回顺序不保证 —— 不用序号的话，先发的慢请求后到会把新译文覆盖掉，
 *    看起来就是"译文老是慢半拍、对不上原文"。
 */
let reqSeq = 0

/** 自定义 API 是否已配置（地址为空时自动翻译直接跳过，免得每次输入都弹错误） */
const apiConfigured = ref(true)

/**
 * 发起翻译。引擎失败折成 ok:false 的结果展示，不抛异常。
 */
async function runTranslate(): Promise<void> {
  const text = source.value
  if (text.trim().length === 0) {
    result.value = null
    return
  }

  const seq = ++reqSeq
  translating.value = true
  result.value = null
  const start = performance.now()
  try {
    const outcome = await hostApi.translator.translate({
      engine: engine.value,
      text,
      from: from.value,
      to: to.value,
    })
    if (seq !== reqSeq) {
      return
    }
    result.value = outcome
  } catch (cause) {
    // 网络层 / 桥接层异常（引擎业务失败不进这里）
    if (seq !== reqSeq) {
      return
    }
    result.value = { ok: false, text: '', error: formatHostError(cause) }
  } finally {
    if (seq === reqSeq) {
      elapsedMs.value = Math.round(performance.now() - start)
      translating.value = false
    }
  }
}

/**
 * 排一次自动翻译（防抖：连续输入只在停手 700ms 后发一次）。
 */
function scheduleAutoTranslate(): void {
  window.clearTimeout(autoTimer)
  autoTimer = window.setTimeout(() => {
    void runTranslate()
  }, AUTO_DELAY)
}

/**
 * 复制译文到剪贴板。
 * @param text 待复制文本
 */
async function copyResult(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.translate.copied'))
}

/**
 * 清空输入与结果。
 */
function clear(): void {
  source.value = ''
}

/** 去设置页配置自定义翻译 API（接口地址/令牌都在那里配） */
function goSettings(): void {
  void router.push('/settings')
}

/**
 * 打开配置弹窗并回读当前配置（原值回显，与设置页纪律一致）。
 *
 * 🔴 自定义 API（地址/令牌）**不在这里**：它是"服务端点"级别的配置，
 *    与其它引擎的密钥不是一类东西，统一收在「设置 → 翻译服务」里配（带协议格式说明）。
 */
async function openConfig(): Promise<void> {
  configVisible.value = true
  configLoading.value = true
  try {
    const res = await hostApi.translator.getConfig()
    const c = res.config ?? {}
    configForm.value = {
      Microsoft: { Key: c.Microsoft?.Key ?? '', Region: c.Microsoft?.Region ?? '' },
      Baidu: { AppId: c.Baidu?.AppId ?? '', Key: c.Baidu?.Key ?? '' },
      Youdao: { AppId: c.Youdao?.AppId ?? '', Key: c.Youdao?.Key ?? '' },
      DeepL: { Key: c.DeepL?.Key ?? '' },
    }
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  } finally {
    configLoading.value = false
  }
}

/**
 * 保存配置（按键合并写回 appsettings Translator 段）。
 */
async function saveConfig(): Promise<void> {
  try {
    await hostApi.translator.saveConfig(configForm.value)
    ElMessage.success(t('pages.translate.configSaved'))
    configVisible.value = false
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

// 持久化最近选择（切页面回来不重选）
watch(engine, (v) => localStorage.setItem(LS_ENGINE, v))
watch(from, (v) => localStorage.setItem(LS_FROM, v))
watch(to, (v) => localStorage.setItem(LS_TO, v))

/* 自动翻译（用户 2026-11-05：输入完就自动翻，不用再点按钮）                      */

/**
 * 输入/语种/引擎任一变化 → 排一次自动翻译。
 *
 * 🔴 空文本必须**取消在途请求并清空结果**：否则清空输入框后，上一笔请求回来的
 *    译文会留在右侧，看起来像"删了原文译文还在"。
 * 🔴 自定义 API 未配置时直接跳过：地址为空一定失败，自动重试只会每 700ms 弹一次错误。
 */
watch([source, engine, from, to], () => {
  window.clearTimeout(autoTimer)

  if (source.value.trim().length === 0) {
    reqSeq++
    translating.value = false
    result.value = null
    elapsedMs.value = 0
    return
  }

  if (engine.value === 'api' && !apiConfigured.value) {
    return
  }

  scheduleAutoTranslate()
})

onMounted(async () => {
  // 只探一次「自定义 API 是否配了地址」，用于决定自动翻译要不要跳过
  try {
    const res = await hostApi.translator.getConfig()
    apiConfigured.value = (res.config?.Api?.Url ?? '').trim().length > 0
  } catch {
    /* 读不到配置就按"已配置"处理，让引擎自己回明确错误 */
  }
})

onUnmounted(() => {
  window.clearTimeout(autoTimer)
  reqSeq++
})

/** 当前引擎是否需要密钥（顶栏给个提示点） */
const needKey = computed(
  () => engine.value !== 'api' && (ENGINES.find((e) => e.key === engine.value)?.needKey ?? false),
)

/** 自定义 API 选了但没配地址 —— 提示去设置页配，而不是让用户对着错误信息猜 */
const apiMissing = computed(() => engine.value === 'api' && !apiConfigured.value)
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="bar">
          <div class="bar-left">
            <el-select v-model="engine" class="engine-select">
              <el-option
                v-for="e in ENGINES"
                :key="e.key"
                :value="e.key"
                :label="t(`pages.translate.engine.${e.key}`)"
              />
            </el-select>
            <el-select v-model="from" class="lang-select">
              <el-option value="auto" :label="t('pages.translate.autoDetect')" />
              <el-option v-for="l in LANGS" :key="l" :value="l" :label="LANG_NAMES[l]" />
            </el-select>
            <el-button
              text
              :title="t('pages.translate.swap')"
              class="swap-btn"
              @click="swapLangs"
            >
              ⇄
            </el-button>
            <el-select v-model="to" class="lang-select">
              <el-option v-for="l in LANGS" :key="l" :value="l" :label="LANG_NAMES[l]" />
            </el-select>
          </div>
          <div class="bar-right">
            <el-button text :icon="Setting" @click="openConfig">
              {{ t('pages.translate.configTitle') }}
            </el-button>
          </div>
        </div>
      </template>

      <el-alert
        v-if="apiMissing"
        type="warning"
        :title="t('pages.translate.apiMissingHint')"
        :closable="false"
        show-icon
        class="key-hint"
      >
        <el-button text type="primary" class="key-hint-link" @click="goSettings">
          {{ t('pages.translate.goSettings') }}
        </el-button>
      </el-alert>

      <el-alert
        v-else-if="needKey"
        type="info"
        :title="t('pages.translate.needKeyHint')"
        :closable="false"
        show-icon
        class="key-hint"
      />

      <div class="editors">
        <div class="editor-col">
          <div class="col-head">
            <span class="col-title">{{ t('pages.translate.sourceTitle') }}</span>
            <el-button
              size="small"
              text
              :icon="Delete"
              :disabled="!source && !result"
              @click="clear"
            >
              {{ t('pages.translate.clear') }}
            </el-button>
          </div>
          <el-input
            v-model="source"
            type="textarea"
            resize="none"
            class="source-input"
            :placeholder="t('pages.translate.sourcePlaceholder')"
            @keydown.ctrl.enter="runTranslate"
          />
        </div>

        <div class="editor-col">
          <div class="col-head">
            <span class="col-title">{{ t('pages.translate.resultTitle') }}</span>
            <el-button
              v-if="result?.ok"
              size="small"
              text
              type="primary"
              :icon="CopyDocument"
              @click="copyResult(result.text)"
            >
              {{ t('pages.translate.copy') }}
            </el-button>
          </div>
          <div class="result-box">
            <div v-if="translating" class="result-state">
              <el-icon class="is-loading"><Loading /></el-icon>
              {{ t('pages.translate.translating') }}
            </div>
            <div v-else-if="result && !result.ok" class="result-state result-error">
              {{ result.error || t('pages.translate.unknownError') }}
            </div>
            <div v-else-if="result?.ok" class="result-text">{{ result.text }}</div>
            <div v-else class="result-state muted">{{ t('pages.translate.resultPlaceholder') }}</div>
          </div>
        </div>
      </div>

      <div v-if="result?.ok" class="meta">
        <el-tag v-if="result.detected" size="small" effect="plain">
          {{ t('pages.translate.detected') }}: {{ LANG_NAMES[result.detected] ?? result.detected }}
        </el-tag>
        <span class="meta-time">{{ t('pages.translate.elapsed', { ms: elapsedMs }) }}</span>
      </div>

      <div class="actions">
        <el-button
          :icon="Refresh"
          :disabled="!canRun"
          :loading="translating"
          @click="runTranslate"
        >
          {{ t('pages.translate.translateBtn') }}
        </el-button>
        <span class="shortcut-hint">{{ t('pages.translate.autoHint') }}</span>
      </div>
    </el-card>

    <el-dialog
      v-model="configVisible"
      :title="t('pages.translate.configTitle')"
      width="560px"
      append-to-body
    >
      <div v-loading="configLoading" class="config-body">
        <el-alert
          v-if="!configLoading"
          type="info"
          :title="t('pages.translate.configHint')"
          :closable="false"
          show-icon
          class="config-hint"
        />
        <template v-for="sec in ['Microsoft', 'Baidu', 'Youdao', 'DeepL']" :key="sec">
          <div class="config-section">
            <div class="config-section-title">
              {{ t(`pages.translate.engine.${engineKeys[sec] ?? sec.toLowerCase()}`) }}
            </div>
            <div class="config-fields">
              <el-input
                v-for="(_, field) in configForm[sec]"
                :key="field"
                v-model="configForm[sec][field]"
                :placeholder="t(`pages.translate.field.${sec}.${field}`)"
                clearable
                class="config-field"
              />
            </div>
          </div>
        </template>

        <!-- 自定义 API 是「服务端点」级配置，统一收在设置页（那里带协议格式说明） -->
        <div class="config-section">
          <div class="config-section-title">
            {{ t('pages.translate.engine.api') }}
          </div>
          <div class="config-note">
            <span>{{ t('pages.translate.apiInSettings') }}</span>
            <el-button text type="primary" @click="configVisible = false; goSettings()">
              {{ t('pages.translate.goSettings') }}
            </el-button>
          </div>
        </div>
      </div>
      <template #footer>
        <el-button @click="configVisible = false">{{ t('pages.translate.cancel') }}</el-button>
        <el-button type="primary" :loading="configLoading" @click="saveConfig">
          {{ t('pages.translate.save') }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.panel {
  /* 🔴 卡片必须自己撑满页面：`.page` 是 flex 列容器，卡片不给 flex 就按内容高度收缩，
     于是下面的 `.editors { flex: 1 }` 拿不到剩余空间 —— 输入框永远只有两行高。
     这是上一版「输入框高度不自适应」的真正根因。 */
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 12px 16px;
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
}

.bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.bar-left {
  display: flex;
  align-items: center;
  gap: 8px;
}

.bar-right {
  display: flex;
  align-items: center;
}

.engine-select {
  width: 150px;
}

.lang-select {
  width: 140px;
}

.swap-btn {
  font-size: 16px;
  padding: 0;
}

.key-hint {
  margin-bottom: 0;
}

/* 提示条里的「去设置」按钮：贴在文字下方，不撑高整条 */
.key-hint-link {
  padding: 0;
  height: auto;
  font-size: var(--ydl-font-sm);
}

.config-note {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.editors {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.editor-col {
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-height: 0;
}

/* 输入框铺满整列高度（用户 2026-11-05：高度要自适应，不要固定 10 行）。
   el-input type=textarea 的根元素就是 .el-textarea，给它 flex:1 后
   内层 textarea 吃满父高 —— 左右两栏始终等高，窗口变大时一起变高。 */
.source-input {
  flex: 1;
  min-height: 0;

  :deep(.el-textarea__inner) {
    height: 100%;
  }
}

.col-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.col-title {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.result-box {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 5px 11px;
  border-radius: var(--el-border-radius-base);
  background: var(--el-fill-color-light);
  font-size: var(--el-font-size-base);
  line-height: 1.6;
}

.result-state {
  display: flex;
  align-items: center;
  gap: 8px;
  color: var(--el-text-color-secondary);
  padding: 8px 0;

  &.muted {
    opacity: 0.7;
  }

  &.result-error {
    color: var(--el-color-danger);
    white-space: pre-wrap;
    word-break: break-word;
  }
}

.result-text {
  white-space: pre-wrap;
  word-break: break-word;
}

.meta {
  display: flex;
  align-items: center;
  gap: 12px;
}

.meta-time {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.actions {
  display: flex;
  align-items: center;
  gap: 12px;
}

.shortcut-hint {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.config-body {
  display: flex;
  flex-direction: column;
  gap: 16px;
  min-height: 120px;
}

.config-hint {
  margin-bottom: 0;
}

.config-section-title {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
  margin-bottom: 8px;
}

.config-fields {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.config-field {
  width: 100%;
}
</style>
