<script setup lang="ts">

/**
 * Unix 权限计算器 —— 数字 ↔ rwx 字符双向换算 + chmod 命令输出
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/permissionCalc.ts`
 *    的 `permissionCalc` 命名空间下。
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument } from '@element-plus/icons-vue'
defineOptions({ name: "utility-permission-calc" });

const { t } = useI18n()

interface Tri { owner: boolean; group: boolean; other: boolean }

const setuid = ref(false)
const setgid = ref(false)
const sticky = ref(false)
// r / w / x 三个方向
const read = ref<Tri>({ owner: true, group: true, other: true })
const write = ref<Tri>({ owner: true, group: false, other: false })
const exec = ref<Tri>({ owner: true, group: true, other: true })

/**
 * 特殊位。
 *
 * 🔴 `label` 是 **Unix 技术名词 + 码值**（setuid (4000)），不翻译；
 *    中文说明走词条（`descKey`），渲染时 `t()` 取值。
 */
const SPECIALS = [
  { key: 'setuid', label: 'setuid (4000)', descKey: 'pages.permissionCalc.setuidDesc', model: setuid },
  { key: 'setgid', label: 'setgid (2000)', descKey: 'pages.permissionCalc.setgidDesc', model: setgid },
  { key: 'sticky', label: 'sticky (1000)', descKey: 'pages.permissionCalc.stickyDesc', model: sticky },
]

/** 返回八位组。 */
function octetOf(t: Tri): number {
  return (t.owner ? 4 : 0) + (t.group ? 2 : 0) + (t.other ? 1 : 0)
}

const octal = computed(() => {
  const special = (setuid.value ? 4 : 0) + (setgid.value ? 2 : 0) + (sticky.value ? 1 : 0)
  const digits = [special, octetOf(read.value), octetOf(write.value), octetOf(exec.value)]
  return special === 0 ? digits.slice(1).join('') : digits.join('')
})

const symbolicFull = computed(() => {
  /** 返回 one。 */
  const one = (r: boolean, w: boolean, x: boolean, special: 's' | 'S' | 't' | 'T' | null): string => {
    let s = (r ? 'r' : '-') + (w ? 'w' : '-')
    if (special) s += special
    else s += x ? 'x' : '-'
    return s
  }
  const ownerSpecial = setuid.value ? (exec.value.owner ? 's' : 'S') : null
  const groupSpecial = setgid.value ? (exec.value.group ? 's' : 'S') : null
  const otherSpecial = sticky.value ? (exec.value.other ? 't' : 'T') : null
  return one(read.value.owner, write.value.owner, exec.value.owner, ownerSpecial) +
    one(read.value.group, write.value.group, exec.value.group, groupSpecial) +
    one(read.value.other, write.value.other, exec.value.other, otherSpecial)
})

const chmodCmd = computed(() => `chmod ${octal.value} <file>`)
const chmodSymCmd = computed(() => {
  // 输出符号式备用
  return `chmod u=${permPart('owner')},g=${permPart('group')},o=${permPart('other')} <file>`
})
/** 返回权限 Part。 */
function permPart(which: 'owner' | 'group' | 'other'): string {
  const r = read.value[which], w = write.value[which], x = exec.value[which]
  return (r ? 'r' : '') + (w ? 'w' : '') + (x ? 'x' : '') || '-'
}

// 数字输入反推
const numInput = ref('755')
watch(numInput, (v) => {
  const t = v.trim()
  if (!/^\d{3,4}$/.test(t)) return
  const digits = t.padStart(4, '0').split('').map(Number)
  const [sp, o, g, w] = t.length === 4 ? digits : [0, ...digits]
  setuid.value = (sp & 4) !== 0
  setgid.value = (sp & 2) !== 0
  sticky.value = (sp & 1) !== 0
  read.value = { owner: (o & 4) !== 0, group: (g & 4) !== 0, other: (w & 4) !== 0 }
  write.value = { owner: (o & 2) !== 0, group: (g & 2) !== 0, other: (w & 2) !== 0 }
  exec.value = { owner: (o & 1) !== 0, group: (g & 1) !== 0, other: (w & 1) !== 0 }
})

/** 复制内容。 */
async function copy(text: string) {
  try {
    await navigator.clipboard.writeText(text)
    ElMessage.success(t('pages.permissionCalc.copied'))
  } catch {
    ElMessage.error(t('pages.permissionCalc.copyFailed'))
  }
}

/**
 * 常用权限速查表。
 *
 * 🔴 码值（755 / 1777 …）是**被展示的数据**，不翻译；中文说明走词条（`descKey`）。
 */
const COMMON = [
  { octal: '755', descKey: 'pages.permissionCalc.common755' },
  { octal: '644', descKey: 'pages.permissionCalc.common644' },
  { octal: '700', descKey: 'pages.permissionCalc.common700' },
  { octal: '600', descKey: 'pages.permissionCalc.common600' },
  { octal: '664', descKey: 'pages.permissionCalc.common664' },
  { octal: '777', descKey: 'pages.permissionCalc.common777' },
  { octal: '1777', descKey: 'pages.permissionCalc.common1777' },
  { octal: '4755', descKey: 'pages.permissionCalc.common4755' },
]
</script>

<template>
  <div class="perm-page">
    <el-card shadow="never">
      <template #header><span>{{ t('pages.permissionCalc.cardTitle') }}</span></template>

      <div class="special-bar">
        <el-checkbox v-model="setuid">setuid</el-checkbox>
        <el-checkbox v-model="setgid">setgid</el-checkbox>
        <el-checkbox v-model="sticky">sticky</el-checkbox>
        <span class="num-in">{{ t('pages.permissionCalc.reverseFromNumber') }}
          <el-input v-model="numInput" size="small" class="num-field mono" placeholder="755 / 1777" />
        </span>
      </div>

      <el-table :data="[
        { p: 'pages.permissionCalc.permRead', m: read, e: read },
        { p: 'pages.permissionCalc.permWrite', m: write, e: write },
        { p: 'pages.permissionCalc.permExecute', m: exec, e: exec },
      ]" size="default" class="perm-table">
        <el-table-column prop="p" :label="t('pages.permissionCalc.labelPermission')" width="120">
          <template #default="{ row }">{{ t(row.p) }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.permissionCalc.labelOwner')">
          <template #default="{ row }">
            <el-checkbox v-model="row.m.owner" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.permissionCalc.labelGroup')">
          <template #default="{ row }">
            <el-checkbox v-model="row.m.group" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.permissionCalc.labelOther')">
          <template #default="{ row }">
            <el-checkbox v-model="row.m.other" />
          </template>
        </el-table-column>
      </el-table>

      <div class="result-bar">
        <div class="result-item">
          <span class="result-label">{{ t('pages.permissionCalc.labelNumeric') }}</span>
          <code class="mono big">{{ octal }}</code>
          <el-button size="small" text type="primary" :icon="CopyDocument" @click="copy(octal)">{{ t('pages.permissionCalc.copy') }}</el-button>
        </div>
        <div class="result-item">
          <span class="result-label">{{ t('pages.permissionCalc.labelSymbolic') }}</span>
          <code class="mono big">{{ symbolicFull }}</code>
          <el-button size="small" text type="primary" :icon="CopyDocument" @click="copy(symbolicFull)">{{ t('pages.permissionCalc.copy') }}</el-button>
        </div>
        <div class="result-item">
          <span class="result-label">{{ t('pages.permissionCalc.labelCommand') }}</span>
          <code class="mono">{{ chmodCmd }}</code>
          <el-button size="small" text type="primary" :icon="CopyDocument" @click="copy(chmodCmd)">{{ t('pages.permissionCalc.copy') }}</el-button>
          <code class="mono dim">{{ chmodSymCmd }}</code>
        </div>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header><span>{{ t('pages.permissionCalc.specialsTitle') }}</span></template>
      <el-descriptions :column="1" border size="small">
        <el-descriptions-item v-for="s in SPECIALS" :key="s.key" :label="s.label">{{ t(s.descKey) }}</el-descriptions-item>
      </el-descriptions>
    </el-card>

    <el-card shadow="never">
      <template #header><span>{{ t('pages.permissionCalc.commonTitle') }}</span></template>
      <el-table :data="COMMON" size="small" @row-click="(r: { octal: string }) => (numInput = r.octal)">
        <el-table-column prop="octal" :label="t('pages.permissionCalc.labelPermission')" width="100">
          <template #default="{ row }"><code class="mono">{{ row.octal }}</code></template>
        </el-table-column>
        <el-table-column :label="t('pages.permissionCalc.labelUsage')">
          <template #default="{ row }">{{ t(row.descKey) }}</template>
        </el-table-column>
      </el-table>
      <div class="tip">{{ t('pages.permissionCalc.tipClickRow') }}</div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.perm-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.special-bar {
  display: flex;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
  margin-bottom: 12px;

  .num-in {
    color: var(--el-text-color-secondary);
    font-size: var(--yd-font-xs);
    display: flex;
    align-items: center;
    gap: 8px;

    .num-field {
      width: 120px;
    }
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
}

.perm-table {
  max-width: 560px;
}

.result-bar {
  margin-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;

  .result-item {
    display: flex;
    align-items: center;
    gap: 10px;
    flex-wrap: wrap;

    .result-label {
      /* 英文态标签更长（Symbolic form / Numeric form）—— 给足宽度，别把内容挤出去 */
      flex: none;
      min-width: 72px;
      color: var(--el-text-color-secondary);
      font-size: var(--yd-font-xs);
    }

    .big {
      font-size: var(--yd-font-md);
      font-weight: 600;
    }

    .dim {
      color: var(--el-text-color-secondary);
    }
  }
}

.tip {
  margin-top: 8px;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}
</style>
