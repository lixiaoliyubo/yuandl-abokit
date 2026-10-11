<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'

/**
 * Android 证书生成（keytool）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Utility/AndroidKeytoolPage`（VM 309 行）。
 * 核心是 keytool 生成 Android 签名 keystore → 走桥接
 * （`native.FindKeytoolPath` / `native.GenerateKeystore`，keytool 进程调用）。
 * 路径选择复用 `file.PickSave` / `file.PickOpen`；随机密码前端生成。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const form = ref({
  alias: 'YuandlAlias',
  keyPassword: 'Cbl123456',
  storePassword: 'Cbl123456',
  validityYears: '365',
  commonName: '源动力',
  organizationalUnit: '广东超便利科技有限公司',
  organization: '广东超便利科技有限公司',
  city: '广东',
  state: '东莞',
  country: 'CN',
  outputPath: '',
  keytoolPath: '',
})

const resultMessage = ref('')
const generating = ref(false)

function generateRandomPassword(): void {
  const chars = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
  let pwd = ''
  for (let i = 0; i < 12; i++) {
    pwd += chars[Math.floor(Math.random() * chars.length)]
  }
  form.value.keyPassword = pwd
  form.value.storePassword = pwd
}

async function selectOutputPath(): Promise<void> {
  try {
    const r = await hostApi.file.pickSave({
      title: '证书保存位置',
      filter: '安卓证书文件 (*.keystore)|*.keystore',
      fileName: 'android_certificate.keystore',
    })
    if (!r.canceled && r.path) {
      form.value.outputPath = r.path
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择路径失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function selectKeytoolPath(): Promise<void> {
  try {
    const r = await hostApi.file.pickOpen({
      title: '选择 keytool 程序',
      filter: 'Keytool 程序|keytool.exe|所有文件|*.*',
    })
    if (!r.canceled && r.paths.length > 0) {
      form.value.keytoolPath = r.paths[0]
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择路径失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onGenerate(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  generating.value = true
  resultMessage.value = ''
  try {
    const r = await hostApi.native.generateKeystore(form.value)
    if (r.exitCode === 0) {
      resultMessage.value = `证书生成成功！\n保存位置：${form.value.outputPath}`
      ElMessage.success('证书生成成功')
    } else {
      resultMessage.value = `证书生成失败：\n${r.error}`
      ElMessage.error('证书生成失败')
    }
  } catch (cause: unknown) {
    resultMessage.value = `发生错误：${cause instanceof Error ? cause.message : String(cause)}`
    ElMessage.error('生成失败')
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
    ElMessage.error(`初始化失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
})
</script>

<template>
  <div class="keytool-page">
    <el-card shadow="never">
      <el-form label-width="120px" class="form">
        <el-row :gutter="16">
          <el-col :span="12">
            <el-form-item label="别名 (Alias)"><el-input v-model="form.alias" /></el-form-item>
            <el-form-item label="密钥密码">
              <el-input v-model="form.keyPassword" show-password />
            </el-form-item>
            <el-form-item label="存储密码">
              <el-input v-model="form.storePassword" show-password />
            </el-form-item>
            <el-form-item label="有效期（天）"><el-input v-model="form.validityYears" /></el-form-item>
            <el-form-item label="通用名称 (CN)"><el-input v-model="form.commonName" /></el-form-item>
            <el-form-item label="组织单位 (OU)"><el-input v-model="form.organizationalUnit" /></el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="组织 (O)"><el-input v-model="form.organization" /></el-form-item>
            <el-form-item label="城市 (L)"><el-input v-model="form.city" /></el-form-item>
            <el-form-item label="省/州 (ST)"><el-input v-model="form.state" /></el-form-item>
            <el-form-item label="国家 (C)"><el-input v-model="form.country" /></el-form-item>
            <el-form-item label="输出路径">
              <div class="path-row">
                <el-input v-model="form.outputPath" />
                <el-button @click="selectOutputPath">选择</el-button>
              </div>
            </el-form-item>
            <el-form-item label="keytool 路径">
              <div class="path-row">
                <el-input v-model="form.keytoolPath" placeholder="keytool.exe 或 keytool" />
                <el-button @click="selectKeytoolPath">选择</el-button>
              </div>
            </el-form-item>
          </el-col>
        </el-row>

        <div class="actions">
          <el-button @click="generateRandomPassword">生成随机密码</el-button>
          <el-button type="primary" :loading="generating" @click="onGenerate">生成证书</el-button>
        </div>
      </el-form>
    </el-card>

    <el-card v-if="resultMessage" shadow="never">
      <pre class="result">{{ resultMessage }}</pre>
    </el-card>

    <el-empty v-if="!nativeBridgeAvailable" description="原生桥接不可用（需在宿主内运行）" />
  </div>
</template>

<style scoped>
.keytool-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: auto;
  padding-bottom: 12px;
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
  font-size: 13px;
}
</style>
