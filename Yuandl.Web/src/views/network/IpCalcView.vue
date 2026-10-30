<script setup lang="ts">

/**
 * IP / CIDR 子网计算器 —— 纯前端
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { calcSubnet, splitSubnets, ipToInt, intToIp, ipToHex, maskToCidr, type SubnetInfo, type SubnetError } from '@/utils/ipCalc'
import { Check, Document } from '@element-plus/icons-vue'
defineOptions({ name: "debugging-ip-calc" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/ipCalc.ts` 的 `ipCalc` 命名空间下。
 */
const { t } = useI18n()

const input = ref('192.168.1.0/24')
const newCidr = ref<number | null>(28)
const splitCount = ref(8)

const result = computed<SubnetInfo | SubnetError>(() => calcSubnet(input.value))
const info = computed(() => (result.value.valid ? (result.value as SubnetInfo) : null))
const errMsg = computed(() => (!result.value.valid ? t((result.value as SubnetError).messageKey) : ''))

const subnets = computed(() => {
  if (!info.value || !newCidr.value || newCidr.value <= info.value.cidr) return []
  return splitSubnets(info.value.network, info.value.cidr, newCidr.value, splitCount.value)
})

/** 复制内容。 */
function copy(text: string) {
  navigator.clipboard.writeText(text).then(
    () => ElMessage.success(t('pages.ipCalc.copied')),
    () => ElMessage.error(t('pages.ipCalc.copyFailed')),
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
      return n === null ? t('pages.ipCalc.invalidIp') : t('pages.ipCalc.intFormat', { n: n >>> 0, hex: (n >>> 0).toString(16).toUpperCase() })
    }
    if (convMode.value === 'int2ip') {
      const n = Number(convA.value)
      if (!Number.isInteger(n) || n < 0 || n > 0xffffffff) return t('pages.ipCalc.invalidInteger')
      return intToIp(n)
    }
    const cidr = maskToCidr(ipToInt(convA.value) ?? 0)
    return convA.value && ipToInt(convA.value) !== null ? (cidr === -1 ? t('pages.ipCalc.nonContiguousMask') : `/${cidr}`) : t('pages.ipCalc.maskHint')
  } catch {
    return t('pages.ipCalc.invalidInput')
  }
})

/** 应用 Conv。 */
function applyConv() {
  // 🔴 切分用的是「整数（0x…）」里的括号，中文是全角「（」，英文是半角「(」——
  //    不能硬编码某一个，只能取第一个出现的括号（半角或全角）来切。
  const raw = convResult.value
  const idx = Math.min(
    ...[raw.indexOf('（'), raw.indexOf('(')].filter((i) => i >= 0),
  )
  const val = (idx >= 0 ? raw.slice(0, idx) : raw).replace('/', '')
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
    { label: t('pages.ipCalc.labelNetwork'), value: `${i.network}/${i.cidr}` },
    { label: t('pages.ipCalc.labelNetmask'), value: i.netmask },
    { label: t('pages.ipCalc.labelWildcard'), value: i.wildcard },
    { label: t('pages.ipCalc.labelBroadcast'), value: i.broadcast },
    { label: t('pages.ipCalc.colHostRange'), value: `${i.firstHost} - ${i.lastHost}` },
    { label: t('pages.ipCalc.labelHostCount'), value: t('pages.ipCalc.hostCount', { usable: i.usableHosts.toLocaleString(), total: i.totalHosts.toLocaleString() }) },
    { label: t('pages.ipCalc.labelHex'), value: ipToHex(i.network) },
    { label: t('pages.ipCalc.labelNetworkBinary'), value: i.networkBinary },
    {
      label: t('pages.ipCalc.labelAddressType'),
      value: i.isLoopback ? t('pages.ipCalc.typeLoopback') : i.isLinkLocal ? t('pages.ipCalc.typeLinkLocal') : i.isPrivate ? t('pages.ipCalc.typePrivate') : t('pages.ipCalc.typePublic'),
    },
  ]
})
</script>

<template>
  <div class="ipcalc-page">
    <el-card shadow="never">
      <div class="input-bar">
        <el-input v-model="input" :placeholder="t('pages.ipCalc.inputPlaceholder')" clearable class="cidr-input" @keyup.enter="">
          <template #prepend>{{ t('pages.ipCalc.prepend') }}</template>
        </el-input>
        <el-button :icon="Document" @click="input = '192.168.1.0/24'">{{ t('pages.ipCalc.example') }}</el-button>
      </div>
      <el-alert v-if="errMsg" :title="errMsg" type="error" :closable="false" class="err-tip" />
    </el-card>

    <template v-if="info">
      <el-card shadow="never">
        <template #header>
          <div class="card-head">
            <span>{{ t('pages.ipCalc.resultTitle') }}</span>
            <el-button size="small" @click="copy(summaryRows.map((r) => `${r.label}: ${r.value}`).join('\n'))">{{ t('pages.ipCalc.copyAll') }}</el-button>
          </div>
        </template>
        <el-descriptions :column="1" border size="default">
          <el-descriptions-item v-for="r in summaryRows" :key="r.label" :label="r.label" label-class-name="mono-label">
            <span class="mono">{{ r.value }}</span>
          </el-descriptions-item>
        </el-descriptions>
      </el-card>

      <el-card shadow="never">
        <template #header><span>{{ t('pages.ipCalc.splitTitle') }}</span></template>
        <div class="split-bar">
          <span>{{ t('pages.ipCalc.splitInto', { cidr: info.cidr }) }}</span>
          <el-input-number v-model="newCidr" :min="info.cidr + 1" :max="32" size="small" />
          <span>{{ t('pages.ipCalc.splitPreview') }}</span>
          <el-input-number v-model="splitCount" :min="1" :max="64" size="small" />
          <span>{{ t('pages.ipCalc.splitUnit') }}</span>
        </div>
        <el-table v-if="subnets.length" :data="subnets" stripe size="small" class="split-table">
          <el-table-column type="index" label="#" width="60" />
          <el-table-column prop="network" :label="t('pages.ipCalc.colSubnet')">
            <template #default="{ row }">
              <span class="mono">{{ row.network }}/{{ row.cidr }}</span>
            </template>
          </el-table-column>
          <el-table-column prop="range" :label="t('pages.ipCalc.colHostRange')">
            <template #default="{ row }">
              <span class="mono">{{ row.range }}</span>
            </template>
          </el-table-column>
        </el-table>
        <el-alert v-else :title="t('pages.ipCalc.newPrefixTip')" type="info" :closable="false" />
      </el-card>

      <el-card shadow="never">
        <template #header><span>{{ t('pages.ipCalc.convTitle') }}</span></template>
        <div class="conv-bar">
          <el-radio-group v-model="convMode" size="small">
            <el-radio-button value="ip2int">{{ t('pages.ipCalc.convIp2Int') }}</el-radio-button>
            <el-radio-button value="int2ip">{{ t('pages.ipCalc.convInt2Ip') }}</el-radio-button>
            <el-radio-button value="mask2cidr">{{ t('pages.ipCalc.convMask2Cidr') }}</el-radio-button>
          </el-radio-group>
          <el-input v-model="convA" :placeholder="convMode === 'int2ip' ? t('pages.ipCalc.convPlaceholderInt') : t('pages.ipCalc.convPlaceholderIp')" class="conv-input" clearable />
          <el-tag class="conv-out mono" effect="plain">{{ convResult }}</el-tag>
          <el-button size="small" :icon="Check" @click="applyConv">{{ t('pages.ipCalc.applyToTop') }}</el-button>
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
  font-size: var(--yd-font-xs);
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
