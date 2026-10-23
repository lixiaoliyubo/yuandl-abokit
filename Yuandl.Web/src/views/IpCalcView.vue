<script setup lang="ts">

/**
 * IP / CIDR 子网计算器 —— 纯前端
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { calcSubnet, splitSubnets, ipToInt, intToIp, ipToHex, maskToCidr, type SubnetInfo, type SubnetError } from '@/utils/ipCalc'
defineOptions({ name: "debugging-ip-calc" });

const input = ref('192.168.1.0/24')
const newCidr = ref<number | null>(28)
const splitCount = ref(8)

const result = computed<SubnetInfo | SubnetError>(() => calcSubnet(input.value))
const info = computed(() => (result.value.valid ? (result.value as SubnetInfo) : null))
const errMsg = computed(() => (!result.value.valid ? (result.value as SubnetError).message : ''))

const subnets = computed(() => {
  if (!info.value || !newCidr.value || newCidr.value <= info.value.cidr) return []
  return splitSubnets(info.value.network, info.value.cidr, newCidr.value, splitCount.value)
})

function copy(text: string) {
  navigator.clipboard.writeText(text).then(
    () => ElMessage.success('已复制'),
    () => ElMessage.error('复制失败'),
  )
}

// 换算小工具
const convMode = ref<'ip2int' | 'int2ip' | 'mask2cidr'>('ip2int')
const convA = ref('192.168.1.10')
const convB = ref('')
const convResult = computed(() => {
  try {
    if (convMode.value === 'ip2int') {
      const n = ipToInt(convA.value)
      return n === null ? '无效 IP' : `${n >>> 0}（0x${(n >>> 0).toString(16).toUpperCase()}）`
    }
    if (convMode.value === 'int2ip') {
      const n = Number(convA.value)
      if (!Number.isInteger(n) || n < 0 || n > 0xffffffff) return '无效整数'
      return intToIp(n)
    }
    const cidr = maskToCidr(ipToInt(convA.value) ?? 0)
    return convA.value && ipToInt(convA.value) !== null ? (cidr === -1 ? '非连续掩码' : `/${cidr}`) : '输入掩码如 255.255.255.0'
  } catch {
    return '输入无效'
  }
})

function applyConv() {
  const val = convResult.value.split('（')[0].replace('/', '')
  if (convMode.value === 'ip2int') input.value = `${convA.value}/32`
  else if (/^\d+\.\d+\.\d+\.\d+$/.test(val)) input.value = `${val}/32`
  else if (/^\d+$/.test(val)) {
    const ip = intToIp(Number(val))
    input.value = `${ip}/32`
  }
  void convB
}

const summaryRows = computed(() => {
  if (!info.value) return []
  const i = info.value
  return [
    { label: '网络地址', value: `${i.network}/${i.cidr}` },
    { label: '子网掩码', value: i.netmask },
    { label: '反掩码', value: i.wildcard },
    { label: '广播地址', value: i.broadcast },
    { label: '可用主机范围', value: `${i.firstHost} - ${i.lastHost}` },
    { label: '可用主机数', value: `${i.usableHosts.toLocaleString()}（总 ${i.totalHosts.toLocaleString()}）` },
    { label: '十六进制', value: ipToHex(i.network) },
    { label: '网络地址（二进制）', value: i.networkBinary },
    {
      label: '地址性质',
      value: i.isLoopback ? '回环地址' : i.isLinkLocal ? '链路本地' : i.isPrivate ? '私网地址' : '公网地址',
    },
  ]
})
</script>

<template>
  <div class="ipcalc-page">
    <el-card shadow="never">
      <div class="input-bar">
        <el-input v-model="input" placeholder="192.168.1.0/24 或 192.168.1.10 255.255.255.0" clearable class="cidr-input" @keyup.enter="">
          <template #prepend>IP / CIDR</template>
        </el-input>
        <el-button @click="input = '192.168.1.0/24'">示例</el-button>
      </div>
      <el-alert v-if="errMsg" :title="errMsg" type="error" :closable="false" class="err-tip" />
    </el-card>

    <template v-if="info">
      <el-card shadow="never">
        <template #header>
          <div class="card-head">
            <span>计算结果</span>
            <el-button size="small" @click="copy(summaryRows.map((r) => `${r.label}: ${r.value}`).join('\n'))">复制全部</el-button>
          </div>
        </template>
        <el-descriptions :column="1" border size="default">
          <el-descriptions-item v-for="r in summaryRows" :key="r.label" :label="r.label" label-class-name="mono-label">
            <span class="mono">{{ r.value }}</span>
          </el-descriptions-item>
        </el-descriptions>
      </el-card>

      <el-card shadow="never">
        <template #header><span>拆分子网</span></template>
        <div class="split-bar">
          <span>把 /{{ info.cidr }} 拆为</span>
          <el-input-number v-model="newCidr" :min="info.cidr + 1" :max="32" size="small" />
          <span>，预览前</span>
          <el-input-number v-model="splitCount" :min="1" :max="64" size="small" />
          <span>个</span>
        </div>
        <el-table v-if="subnets.length" :data="subnets" stripe size="small" class="split-table">
          <el-table-column type="index" label="#" width="60" />
          <el-table-column prop="network" label="子网">
            <template #default="{ row }">
              <span class="mono">{{ row.network }}/{{ row.cidr }}</span>
            </template>
          </el-table-column>
          <el-table-column prop="range" label="可用主机范围">
            <template #default="{ row }">
              <span class="mono">{{ row.range }}</span>
            </template>
          </el-table-column>
        </el-table>
        <el-alert v-else title="新前缀需大于当前前缀" type="info" :closable="false" />
      </el-card>

      <el-card shadow="never">
        <template #header><span>换算小工具</span></template>
        <div class="conv-bar">
          <el-radio-group v-model="convMode" size="small">
            <el-radio-button value="ip2int">IP → 整数</el-radio-button>
            <el-radio-button value="int2ip">整数 → IP</el-radio-button>
            <el-radio-button value="mask2cidr">掩码 → 位数</el-radio-button>
          </el-radio-group>
          <el-input v-model="convA" :placeholder="convMode === 'int2ip' ? '如 3232235786' : 'IP 或掩码'" class="conv-input" clearable />
          <el-tag class="conv-out mono" effect="plain">{{ convResult }}</el-tag>
          <el-button size="small" @click="applyConv">应用到上方</el-button>
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
.ipcalc-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.input-bar {
  display: flex;
  gap: 10px;

  .cidr-input {
    flex: 1;
    min-width: 280px;
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: 13px;
  word-break: break-all;
}

.err-tip {
  margin-top: 10px;
}

.split-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  margin-bottom: 10px;
}

.split-table {
  width: 100%;
}

.conv-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .conv-input {
    width: 220px;
  }

  .conv-out {
    max-width: 320px;
    overflow: hidden;
    text-overflow: ellipsis;
  }
}
</style>
