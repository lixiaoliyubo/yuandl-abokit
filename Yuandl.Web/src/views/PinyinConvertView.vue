<script setup lang="ts">

/**
 * 拼音 / 简繁转换 —— 纯前端：pinyin-pro（拼音）+ opencc-js（简繁），
 * 拼音支持多音字 / 声调样式 / 分隔符 / 只取首字母；简繁支持大陆↔台湾↔香港（含词汇转换）
 */
import { ref, computed } from 'vue'
import { pinyin } from 'pinyin-pro'
import * as OpenCC from 'opencc-js'
defineOptions({ name: "string-pinyin" });

const text = ref('中文工具箱，长风破浪会有时。')

/* ---------- 拼音 ---------- */
const toneType = ref<'symbol' | 'num' | 'none'>('symbol')
const v = ref(true)
const sep = ref(' ')
const firstLetter = ref(false)

const pinyinOut = computed(() => {
  try {
    return pinyin(text.value, {
      toneType: toneType.value,
      v: v.value,
      separator: firstLetter.value ? '' : sep.value,
      pattern: firstLetter.value ? 'first' : 'pinyin',
      nonZh: 'consecutive',
    })
  } catch {
    return ''
  }
})

const perLine = computed(() =>
  pinyinOut.value
    .split(/\s+/)
    .filter(Boolean)
    .map((p) => ({ hanzi: '', py: p })),
)

/* ---------- 简繁 ---------- */
const convKey = ref('s2t')
const CONVS: Record<string, { label: string; make: () => (t: string) => string }> = {
  s2t: { label: '简 → 繁（大陆）', make: () => OpenCC.Converter({ from: 'cn', to: 'tw' }) },
  t2s: { label: '繁 → 简', make: () => OpenCC.Converter({ from: 't', to: 'cn' }) },
  s2hk: { label: '简 → 繁（香港）', make: () => OpenCC.Converter({ from: 'cn', to: 'hk' }) },
  tw2s: { label: '繁（台湾）→ 简', make: () => OpenCC.Converter({ from: 'tw', to: 'cn' }) },
  hk2s: { label: '繁（香港）→ 简', make: () => OpenCC.Converter({ from: 'hk', to: 'cn' }) },
}

const convOut = computed(() => {
  try {
    return CONVS[convKey.value].make()(text.value)
  } catch {
    return ''
  }
})

async function copyText(t: string): Promise<void> {
  await navigator.clipboard.writeText(t)
}
</script>

<template>
  <div class="py-page">
    <el-card shadow="never">
      <template #header>输入（{{ text.length }} 字）</template>
      <el-input v-model="text" type="textarea" :rows="4" placeholder="输入中文文本…" />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="head">拼音转换
          <div class="opts">
            <el-radio-group v-model="toneType" size="small">
              <el-radio-button value="symbol">声调符号</el-radio-button>
              <el-radio-button value="num">声调数字</el-radio-button>
              <el-radio-button value="none">无声调</el-radio-button>
            </el-radio-group>
            <el-checkbox v-model="v" size="small">ü 用 v</el-checkbox>
            <el-checkbox v-model="firstLetter" size="small">只取首字母</el-checkbox>
            <el-input v-if="!firstLetter" v-model="sep" size="small" style="width: 70px" placeholder="分隔符" />
          </div>
        </div>
      </template>
      <div class="out mono selectable">{{ pinyinOut }}</div>
      <div class="btn-row">
        <el-button size="small" @click="copyText(pinyinOut)">复制拼音</el-button>
        <el-button size="small" @click="copyText(convOut)">复制简繁结果</el-button>
      </div>
      <el-divider />
      <div class="segmented selectable mono">
        <span v-for="(seg, i) in perLine" :key="i" class="seg">{{ seg.py }}</span>
      </div>
      <div class="tip">多音字按整句智能匹配（如「重庆」「银行」「长大」）；分段视图便于逐字对齐</div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="head">简繁转换
          <el-select v-model="convKey" size="small" style="width: 200px">
            <el-option v-for="(c, k) in CONVS" :key="k" :label="c.label" :value="k" />
          </el-select>
        </div>
      </template>
      <div class="out selectable">{{ convOut }}</div>
      <div class="tip">基于 OpenCC 词库：不只是逐字映射，「内存」「软件」「鼠标」等词汇按目标地区习惯转换（如「内存→記憶體」「软件→軟體」）</div>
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
  font-size: 15px;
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
    font-size: 13px;
  }
}

.btn-row {
  margin-top: 8px;
}

.tip {
  margin-top: 8px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
  line-height: 1.7;
}
</style>
