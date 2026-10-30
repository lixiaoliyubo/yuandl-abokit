<script setup lang="ts">

/**
 * 拼音 / 简繁转换 —— 纯前端：pinyin-pro（拼音）+ opencc-js（简繁），
 * 拼音支持多音字 / 声调样式 / 分隔符 / 只取首字母；简繁支持大陆↔台湾↔香港（含词汇转换）
 *
 * 🔴 两个库都带**大字典数据**（合计 ~1.4MB），全部**动态 import**：
 *    页面骨架秒开，字典在首次转换时才拉取（之后走模块缓存，无重复成本）。
 *    输入是同步响应式 —— 字典未就绪前输出区为空，就绪后随输入实时更新。
 */
import { ref, computed, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { CopyDocument } from '@element-plus/icons-vue'
defineOptions({ name: "string-pinyin" });

const { t } = useI18n()

const text = ref(t('pages.pinyinConvert.sampleText'))

/* ---------- 拼音 ---------- */
const toneType = ref<'symbol' | 'num' | 'none'>('symbol')
const v = ref(true)
const sep = ref(' ')
const firstLetter = ref(false)

const pinyinOut = ref('')

/** 请求序号：异步加载 / 计算期间输入又变了时，只有最后一次的结果允许落盘（防乱序覆盖）。 */
let pinyinSeq = 0

watch([text, toneType, v, sep, firstLetter], async () => {
  const seq = ++pinyinSeq
  try {
    const { pinyin } = await import('pinyin-pro')
    const out = pinyin(text.value, {
      toneType: toneType.value,
      v: v.value,
      separator: firstLetter.value ? '' : sep.value,
      pattern: firstLetter.value ? 'first' : 'pinyin',
      nonZh: 'consecutive',
    })
    if (seq === pinyinSeq) pinyinOut.value = out
  } catch {
    if (seq === pinyinSeq) pinyinOut.value = ''
  }
}, { immediate: true })

const perLine = computed(() =>
  pinyinOut.value
    .split(/\s+/)
    .filter(Boolean)
    .map((p) => ({ hanzi: '', py: p })),
)

/* ---------- 简繁 ---------- */
const convKey = ref('s2t')
/**
 * 转换方向。
 *
 * 🔴 存的是**词条 key** 而不是现成的文案 —— 显示时由视图 `t(labelKey)` 翻译，
 *    这样切换语言不用重算这张表。`make` 收动态加载到的 opencc-js 模块。
 */
const CONVS: Record<string, { labelKey: string; make: (cc: typeof import('opencc-js')) => (value: string) => string }> = {
  s2t: { labelKey: 'pages.pinyinConvert.convS2t', make: (cc) => cc.Converter({ from: 'cn', to: 'tw' }) },
  t2s: { labelKey: 'pages.pinyinConvert.convT2s', make: (cc) => cc.Converter({ from: 't', to: 'cn' }) },
  s2hk: { labelKey: 'pages.pinyinConvert.convS2hk', make: (cc) => cc.Converter({ from: 'cn', to: 'hk' }) },
  tw2s: { labelKey: 'pages.pinyinConvert.convTw2s', make: (cc) => cc.Converter({ from: 'tw', to: 'cn' }) },
  hk2s: { labelKey: 'pages.pinyinConvert.convHk2s', make: (cc) => cc.Converter({ from: 'hk', to: 'cn' }) },
}

const convOut = ref('')

let convSeq = 0

watch([text, convKey], async () => {
  const seq = ++convSeq
  try {
    const cc = await import('opencc-js')
    const out = CONVS[convKey.value].make(cc)(text.value)
    if (seq === convSeq) convOut.value = out
  } catch {
    if (seq === convSeq) convOut.value = ''
  }
}, { immediate: true })

/** 复制文本。 */
async function copyText(value: string): Promise<void> {
  await navigator.clipboard.writeText(value)
}
</script>

<template>
  <div class="py-page">
    <el-card shadow="never">
      <template #header>{{ t('pages.pinyinConvert.inputTitle', { count: text.length }) }}</template>
      <el-input v-model="text" type="textarea" :rows="4" :placeholder="t('pages.pinyinConvert.inputPlaceholder')" />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="head">{{ t('pages.pinyinConvert.pinyinTitle') }}
          <div class="opts">
            <el-radio-group v-model="toneType" size="small">
              <el-radio-button value="symbol">{{ t('pages.pinyinConvert.toneSymbol') }}</el-radio-button>
              <el-radio-button value="num">{{ t('pages.pinyinConvert.toneNumber') }}</el-radio-button>
              <el-radio-button value="none">{{ t('pages.pinyinConvert.toneNone') }}</el-radio-button>
            </el-radio-group>
            <el-checkbox v-model="v" size="small">{{ t('pages.pinyinConvert.useV') }}</el-checkbox>
            <el-checkbox v-model="firstLetter" size="small">{{ t('pages.pinyinConvert.firstLetterOnly') }}</el-checkbox>
            <el-input
              v-if="!firstLetter"
              v-model="sep"
              size="small"
              style="width: 90px"
              :placeholder="t('pages.pinyinConvert.separatorPlaceholder')"
            />
          </div>
        </div>
      </template>
      <!-- 🔴 `row-value` 是校验器登记的「数据区」类名（tools/verify-i18n-migration.mjs 的
           DATA_SELECTORS）：这里显示的是**转换结果本身**，属被展示的数据，不翻译。 -->
      <div class="out mono selectable row-value">{{ pinyinOut }}</div>
      <div class="btn-row">
        <el-button size="small" :icon="CopyDocument" @click="copyText(pinyinOut)">{{ t('pages.pinyinConvert.copyPinyin') }}</el-button>
        <el-button size="small" :icon="CopyDocument" @click="copyText(convOut)">{{ t('pages.pinyinConvert.copyConverted') }}</el-button>
      </div>
      <el-divider />
      <div class="segmented selectable mono">
        <span v-for="(seg, i) in perLine" :key="i" class="seg">{{ seg.py }}</span>
      </div>
      <div class="tip">{{ t('pages.pinyinConvert.polyphonicTip') }}</div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="head">{{ t('pages.pinyinConvert.convertTitle') }}
          <el-select v-model="convKey" size="small" style="width: 300px">
            <el-option v-for="(c, k) in CONVS" :key="k" :label="t(c.labelKey)" :value="k" />
          </el-select>
        </div>
      </template>
      <div class="out selectable row-value">{{ convOut }}</div>
      <div class="tip">{{ t('pages.pinyinConvert.openccTip') }}</div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.py-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;

  .opts {
    display: flex;
    align-items: center;
    gap: 12px;
  }
}

.out {
  min-height: 52px;
  padding: 10px 12px;
  border-radius: 8px;
  background: var(--el-fill-color-light);
  font-size: var(--yd-font-base);
  line-height: 1.8;
  word-break: break-all;
  white-space: pre-wrap;
}

.mono {
  font-family: Consolas, monospace;
}

.segmented {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-top: 10px;

  .seg {
    padding: 2px 8px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    font-size: var(--yd-font-xs);
  }
}

.btn-row {
  margin-top: 8px;
}

.tip {
  margin-top: 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.7;
}
</style>
