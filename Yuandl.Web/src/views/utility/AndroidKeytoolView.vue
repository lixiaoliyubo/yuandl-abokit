<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { MagicStick, Select } from '@element-plus/icons-vue'
defineOptions({ name: "utility-android-keytool" });

/**
 * Android 证书生成（keytool）
 * ----------------------------------------------------------------------------
 * 核心是 keytool 生成 Android 签名 keystore → 走桥接
 * （`native.FindKeytoolPath` / `native.GenerateKeystore`，keytool 进程调用）。
 * 路径选择复用 `file.PickSave` / `file.PickOpen`；随机密码前端生成。
 */

const { t, locale } = useI18n()

const nativeBridgeAvailable = isDomainAvailable('native')

/**
 * 表单 label 宽度 —— 英文标签更长（如 "Organizational unit (OU)"），
 * 120px 会被挤成两行、行高参差，故按语言给不同宽度。
 */
const labelWidth = computed(() => (locale.value === 'en-US' ? '170px' : '120px'))

/**
 * 表单默认值。
 *
 * 🔴 这里的公司名 / 城市等是**示例数据**（用户会改成自己的信息），
 *    不是 UI 文案 —— 不翻译。
 */
const form = ref({
  alias: 'YuandlAlias',
  keyPassword: 'Cbl123456',
  storePassword: 'Cbl123456',
  validityYears: '365',
  commonName: t('pages.androidKeytool.certCommonName'),
  organizationalUnit: t('pages.androidKeytool.certOrg'),
  organization: t('pages.androidKeytool.certOrg'),
  city: t('pages.androidKeytool.certCity'),
  state: t('pages.androidKeytool.certState'),
  country: 'CN',
  outputPath: '',
  keytoolPath: '',
})

const resultMessage = ref('')
const generating = ref(false)

/** 生成随机密码。 */
function generateRandomPassword(): void {
  const chars = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
  let pwd = ''
  for (let i = 0; i < 12; i++) {
    pwd += chars[Math.floor(Math.random() * chars.length)]
  }
  form.value.keyPassword = pwd
  form.value.storePassword = pwd
}

/** 选择输出路径。 */
async function selectOutputPath(): Promise<void> {
  try {
    const r = await hostApi.file.pickSave({
      title: t('pages.androidKeytool.pickSaveTitle'),
      filter: t('pages.androidKeytool.pickSaveFilter'),
      fileName: 'android_certificate.keystore',
    })
    if (!r.canceled && r.path) {
      form.value.outputPath = r.path
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.androidKeytool.pickFailed', { msg: formatHostError(cause) }))
  }
}

/** 选择 keytool 路径。 */
async function selectKeytoolPath(): Promise<void> {
  try {
    const r = await hostApi.file.pickOpen({
      title: t('pages.androidKeytool.pickOpenTitle'),
      filter: t('pages.androidKeytool.pickOpenFilter'),
    })
    if (!r.canceled && r.paths.length > 0) {
      form.value.keytoolPath = r.paths[0]
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.androidKeytool.pickFailed', { msg: formatHostError(cause) }))
  }
}

/** 响应生成事件。 */
async function onGenerate(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.androidKeytool.bridgeUnavailable'))
    return
  }
  generating.value = true
  resultMessage.value = ''
  try {
    const r = await hostApi.native.generateKeystore(form.value)
    if (r.exitCode === 0) {
      resultMessage.value = t('pages.androidKeytool.resultSuccess', { path: form.value.outputPath })
      ElMessage.success(t('pages.androidKeytool.generateSuccess'))
    } else {
      resultMessage.value = t('pages.androidKeytool.resultFailed', { msg: r.error })
      ElMessage.error(t('pages.androidKeytool.generateFailed'))
    }
  } catch (cause: unknown) {
    resultMessage.value = t('pages.androidKeytool.resultError', { msg: formatHostError(cause) })
    ElMessage.error(t('pages.androidKeytool.generateError'))
  } finally {
    generating.value = false
  }
}

onMounted(async () => {
  if (!nativeBridgeAvailable) return
  try {
    const desktop = await hostApi.file.getSpecialFolder('desktop')
    form.value.outputPath = `${desktop.path}\\android_certificate.keystore`
    const r = await hostApi.native.findKeytoolPath()
    form.value.keytoolPath = r.path
  } catch (cause: unknown) {
    ElMessage.error(t('pages.androidKeytool.initFailed', { msg: formatHostError(cause) }))
  }
})
</script>

<template>
  <div class="keytool-page">
    <el-card shadow="never">
      <el-form :label-width="labelWidth" class="form">
        <el-row :gutter="16">
          <el-col :span="12">
            <el-form-item :label="t('pages.androidKeytool.fields.alias')"><el-input v-model="form.alias" /></el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.keyPassword')">
              <el-input v-model="form.keyPassword" show-password />
            </el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.storePassword')">
              <el-input v-model="form.storePassword" show-password />
            </el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.validity')"><el-input v-model="form.validityYears" /></el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.commonName')"><el-input v-model="form.commonName" /></el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.organizationalUnit')"><el-input v-model="form.organizationalUnit" /></el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item :label="t('pages.androidKeytool.fields.organization')"><el-input v-model="form.organization" /></el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.city')"><el-input v-model="form.city" /></el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.state')"><el-input v-model="form.state" /></el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.country')"><el-input v-model="form.country" /></el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.outputPath')">
              <div class="path-row">
                <el-input v-model="form.outputPath" />
                <el-button :icon="Select" @click="selectOutputPath">{{ t('pages.androidKeytool.actions.select') }}</el-button>
              </div>
            </el-form-item>
            <el-form-item :label="t('pages.androidKeytool.fields.keytoolPath')">
              <div class="path-row">
                <el-input v-model="form.keytoolPath" :placeholder="t('pages.androidKeytool.keytoolPlaceholder')" />
                <el-button :icon="Select" @click="selectKeytoolPath">{{ t('pages.androidKeytool.actions.select') }}</el-button>
              </div>
            </el-form-item>
          </el-col>
        </el-row>

        <div class="actions">
          <el-button @click="generateRandomPassword">{{ t('pages.androidKeytool.actions.randomPassword') }}</el-button>
          <el-button type="primary" :loading="generating" :icon="MagicStick" @click="onGenerate">{{ t('pages.androidKeytool.actions.generate') }}</el-button>
        </div>
      </el-form>
    </el-card>

    <el-card v-if="resultMessage" shadow="never">
      <pre class="result">{{ resultMessage }}</pre>
    </el-card>

    <el-empty v-if="!nativeBridgeAvailable" :description="t('pages.androidKeytool.bridgeUnavailableHint')" />
  </div>
</template>

<style scoped lang="scss">
.keytool-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: auto;
}

.path-row {
  display: flex;
  gap: 8px;
  width: 100%;
}

.path-row .el-input {
  flex: 1;
}

.actions {
  display: flex;
  justify-content: flex-end;
  gap: 12px;
  margin-top: 8px;
}

.result {
  margin: 0;
  white-space: pre-wrap;
  font-family: inherit;
  font-size: var(--yd-font-xs);
}
</style>
