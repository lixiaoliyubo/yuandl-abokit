<script setup lang="ts">

/**
 * Unix 权限计算器 —— 数字 ↔ rwx 字符双向换算 + chmod 命令输出
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
defineOptions({ name: "utility-permission-calc" });

interface Tri { owner: boolean; group: boolean; other: boolean }

const setuid = ref(false)
const setgid = ref(false)
const sticky = ref(false)
// r / w / x 三个方向
const read = ref<Tri>({ owner: true, group: true, other: true })
const write = ref<Tri>({ owner: true, group: false, other: false })
const exec = ref<Tri>({ owner: true, group: true, other: true })

const SPECIALS = [
  { key: 'setuid', label: 'setuid (4000)', desc: '执行时以文件属主身份运行', model: setuid },
  { key: 'setgid', label: 'setgid (2000)', desc: '目录内新建文件继承目录属组', model: setgid },
  { key: 'sticky', label: 'sticky (1000)', desc: '目录内仅属主可删除自己的文件（如 /tmp）', model: sticky },
]

function octetOf(t: Tri): number {
  return (t.owner ? 4 : 0) + (t.group ? 2 : 0) + (t.other ? 1 : 0)
}

const octal = computed(() => {
  const special = (setuid.value ? 4 : 0) + (setgid.value ? 2 : 0) + (sticky.value ? 1 : 0)
  const digits = [special, octetOf(read.value), octetOf(write.value), octetOf(exec.value)]
  return special === 0 ? digits.slice(1).join('') : digits.join('')
})

const symbolicFull = computed(() => {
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

async function copy(text: string) {
  try {
    await navigator.clipboard.writeText(text)
    ElMessage.success('已复制')
  } catch {
    ElMessage.error('复制失败')
  }
}

const COMMON = [
  { octal: '755', desc: '目录 / 可执行脚本：属主全权，其他人只读+进入' },
  { octal: '644', desc: '普通文件：属主读写，其他人只读' },
  { octal: '700', desc: '私有目录 / 私钥：仅属主可访问' },
  { octal: '600', desc: '私钥文件：仅属主读写' },
  { octal: '664', desc: '协作文件：属组可写' },
  { octal: '777', desc: '完全开放（不推荐，安全风险）' },
  { octal: '1777', desc: '共享临时目录（如 /tmp，带 sticky）' },
  { octal: '4755', desc: 'setuid 可执行：以属主身份运行' },
]
</script>

<template>
  <div class="perm-page">
    <el-card shadow="never">
      <template #header><span>勾选权限（点选即得数字与符号形式）</span></template>

      <div class="special-bar">
        <el-checkbox v-model="setuid">setuid</el-checkbox>
        <el-checkbox v-model="setgid">setgid</el-checkbox>
        <el-checkbox v-model="sticky">sticky</el-checkbox>
        <span class="num-in">反推数字：
          <el-input v-model="numInput" size="small" class="num-field mono" placeholder="755 / 1777" />
        </span>
      </div>

      <el-table :data="[
        { p: '读 r (4)', m: read, e: read },
        { p: '写 w (2)', m: write, e: write },
        { p: '执行 x (1)', m: exec, e: exec },
      ]" size="default" class="perm-table">
        <el-table-column prop="p" label="权限" width="120" />
        <el-table-column label="属主 u">
          <template #default="{ row }">
            <el-checkbox v-model="row.m.owner" />
          </template>
        </el-table-column>
        <el-table-column label="属组 g">
          <template #default="{ row }">
            <el-checkbox v-model="row.m.group" />
          </template>
        </el-table-column>
        <el-table-column label="其他 o">
          <template #default="{ row }">
            <el-checkbox v-model="row.m.other" />
          </template>
        </el-table-column>
      </el-table>

      <div class="result-bar">
        <div class="result-item">
          <span class="result-label">数字形式</span>
          <code class="mono big">{{ octal }}</code>
          <el-button size="small" text type="primary" @click="copy(octal)">复制</el-button>
        </div>
        <div class="result-item">
          <span class="result-label">符号形式</span>
          <code class="mono big">{{ symbolicFull }}</code>
          <el-button size="small" text type="primary" @click="copy(symbolicFull)">复制</el-button>
        </div>
        <div class="result-item">
          <span class="result-label">命令</span>
          <code class="mono">{{ chmodCmd }}</code>
          <el-button size="small" text type="primary" @click="copy(chmodCmd)">复制</el-button>
          <code class="mono dim">{{ chmodSymCmd }}</code>
        </div>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header><span>特殊位说明</span></template>
      <el-descriptions :column="1" border size="small">
        <el-descriptions-item v-for="s in SPECIALS" :key="s.key" :label="s.label">{{ s.desc }}</el-descriptions-item>
      </el-descriptions>
    </el-card>

    <el-card shadow="never">
      <template #header><span>常用权限速查</span></template>
      <el-table :data="COMMON" size="small" @row-click="(r: { octal: string }) => (numInput = r.octal)">
        <el-table-column prop="octal" label="权限" width="100">
          <template #default="{ row }"><code class="mono">{{ row.octal }}</code></template>
        </el-table-column>
        <el-table-column prop="desc" label="用途" />
      </el-table>
      <div class="tip">点击行可回填到上方计算</div>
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
    font-size: 13px;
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
      width: 72px;
      color: var(--el-text-color-secondary);
      font-size: 13px;
    }

    .big {
      font-size: 18px;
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
  font-size: 12px;
}
</style>
