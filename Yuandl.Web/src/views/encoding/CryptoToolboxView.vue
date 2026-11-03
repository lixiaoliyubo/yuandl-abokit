<!--
  工具：加解密工具箱（菜单：编码与加密）
  路由：/utility/crypto-toolbox
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * 加解密工具箱 —— WebCrypto：AES-GCM/CBC（PBKDF2 口令派生）、RSA-OAEP、纯哈希
 * 密钥与明文全部在渲染进程内处理，不出网不落盘
 */

import { CopyDocument, Lock, MagicStick, Unlock } from "@element-plus/icons-vue";
import {
  aesEncrypt,
  aesDecrypt,
  rsaGenerate,
  rsaEncrypt,
  rsaDecrypt,
  hashText,
  type AesMode,
  type AesKeyBits,
  type HashAlg,
  type RsaBits,
  type OutFormat,
} from "@/utils/cryptoBox";

const { t } = useI18n();
defineOptions({ name: "utility-crypto-toolbox" });

const activeTab = ref("aes");

/** 复制内容。 */
async function copy(
  text: string | undefined,
  label = t("pages.cryptoToolbox.copied"),
) {
  if (!text) return;
  try {
    await navigator.clipboard.writeText(text);
    ElMessage.success(label);
  } catch {
    ElMessage.error(t("pages.cryptoToolbox.copyFailed"));
  }
}

// AES
const aesMode = ref<AesMode>("AES-GCM");
const aesKeyBits = ref<AesKeyBits>(256);
const aesHash = ref<HashAlg>("SHA-256");
const aesIterations = ref(100000);
const aesPassword = ref("");
const aesPlain = ref(t("pages.cryptoToolbox.sampleHello"));
const aesCipher = ref("");
const aesSalt = ref("");
const aesIv = ref("");
const aesDecPlain = ref("");
const aesBusy = ref(false);

/** 返回 AES 参数。 */
function aesParams() {
  return {
    mode: aesMode.value,
    keyBits: aesKeyBits.value,
    password: aesPassword.value,
    hash: aesHash.value,
    iterations: aesIterations.value,
    saltB64: aesSalt.value || undefined,
    ivB64: aesIv.value || undefined,
  };
}

/** 执行 AES 加密。 */
async function doAesEncrypt() {
  aesBusy.value = true;
  try {
    const r = await aesEncrypt(aesPlain.value, aesParams());
    aesCipher.value = r.cipherB64;
    aesSalt.value = r.saltB64;
    aesIv.value = r.ivB64;
    ElMessage.success(t("pages.cryptoToolbox.encryptOk"));
  } catch (e) {
    ElMessage.error((e as Error).message);
  } finally {
    aesBusy.value = false;
  }
}

/** 执行 AES 解密。 */
async function doAesDecrypt() {
  aesBusy.value = true;
  try {
    aesDecPlain.value = await aesDecrypt(aesCipher.value, aesParams());
    ElMessage.success(t("pages.cryptoToolbox.decryptOk"));
  } catch (e) {
    aesDecPlain.value = "";
    ElMessage.error(
      t("pages.cryptoToolbox.decryptFailed", { p0: (e as Error).message }),
    );
  } finally {
    aesBusy.value = false;
  }
}

// RSA
const rsaBits = ref<RsaBits>(2048);
const rsaHash = ref<HashAlg>("SHA-256");
const rsaOutFormat = ref<OutFormat>("base64");
const rsaPub = ref("");
const rsaPriv = ref("");
const rsaPlain = ref(t("pages.cryptoToolbox.sampleRsa"));
const rsaCipher = ref("");
const rsaDecPlain = ref("");
const rsaBusy = ref(false);

/** 执行 RSA 生成。 */
async function doRsaGen() {
  rsaBusy.value = true;
  try {
    const r = await rsaGenerate(
      rsaBits.value,
      rsaHash.value,
      rsaOutFormat.value,
    );
    rsaPub.value = r.publicKeySpki;
    rsaPriv.value = r.privateKeyPkcs8;
    ElMessage.success(
      t("pages.cryptoToolbox.keyPairGenerated", { p0: rsaBits.value }),
    );
  } catch (e) {
    ElMessage.error((e as Error).message);
  } finally {
    rsaBusy.value = false;
  }
}

/** 执行 RSA 加密。 */
async function doRsaEncrypt() {
  rsaBusy.value = true;
  try {
    rsaCipher.value = await rsaEncrypt(
      rsaPub.value,
      rsaPlain.value,
      rsaHash.value,
    );
    ElMessage.success(t("pages.cryptoToolbox.publicKeyEncryptOk"));
  } catch (e) {
    ElMessage.error((e as Error).message);
  } finally {
    rsaBusy.value = false;
  }
}

/** 执行 RSA 解密。 */
async function doRsaDecrypt() {
  rsaBusy.value = true;
  try {
    rsaDecPlain.value = await rsaDecrypt(
      rsaPriv.value,
      rsaCipher.value,
      rsaHash.value,
    );
    ElMessage.success(t("pages.cryptoToolbox.privateKeyDecryptOk"));
  } catch (e) {
    rsaDecPlain.value = "";
    ElMessage.error(
      t("pages.cryptoToolbox.decryptFailed", { p0: (e as Error).message }),
    );
  } finally {
    rsaBusy.value = false;
  }
}

// 哈希
const hashInput = ref("hello");
const hashOut = ref<Record<string, string>>({});
/** 执行哈希。 */
async function doHash() {
  const algs: HashAlg[] = ["SHA-1", "SHA-256", "SHA-384", "SHA-512"];
  const out: Record<string, string> = {};
  for (const a of algs) out[a] = await hashText(hashInput.value, a);
  hashOut.value = out;
}
</script>

<template>
  <div class="crypt-page">
    <el-alert
      type="success"
      :closable="false"
      class="safe-tip"
      :title="t('pages.cryptoToolbox.webCryptoNotice')"
    />

    <el-tabs v-model="activeTab">
      <el-tab-pane :label="t('pages.cryptoToolbox.tabAes')" name="aes">
        <div class="grid2">
          <div class="pane">
            <div class="field-row">
              <span class="fl">{{
                t("pages.cryptoToolbox.passphraseLabel")
              }}</span>
              <el-input
                v-model="aesPassword"
                type="password"
                show-password
                :placeholder="t('pages.cryptoToolbox.encryptPassphrase')"
                clearable
                class="mono"
              />
            </div>
            <div class="field-row">
              <span class="fl">{{
                t("pages.cryptoToolbox.algorithmLabel")
              }}</span>
              <el-radio-group v-model="aesMode">
                <el-radio-button value="AES-GCM">{{
                  t("pages.cryptoToolbox.aesGcmRecommended")
                }}</el-radio-button>
                <el-radio-button value="AES-CBC">AES-CBC</el-radio-button>
              </el-radio-group>
            </div>
            <div class="field-row">
              <span class="fl">{{
                t("pages.cryptoToolbox.keyLengthLabel")
              }}</span>
              <el-radio-group v-model="aesKeyBits">
                <el-radio-button :value="128">128</el-radio-button>
                <el-radio-button :value="256">256</el-radio-button>
              </el-radio-group>
              <span class="fl ml">{{
                t("pages.cryptoToolbox.kdfRoundsLabel")
              }}</span>
              <el-input-number
                v-model="aesIterations"
                :min="10000"
                :max="2000000"
                :step="10000"
              />
            </div>
            <el-input
              v-model="aesPlain"
              type="textarea"
              :rows="4"
              :placeholder="t('pages.cryptoToolbox.plaintext')"
              class="mono"
            />
            <el-button
              type="primary"
              :icon="Lock"
              :loading="aesBusy"
              @click="doAesEncrypt"
              >{{ t("pages.cryptoToolbox.encrypt") }}</el-button
            >
            <div v-if="aesCipher" class="out-block">
              <div class="out-line">
                <span class="fl">{{
                  t("pages.cryptoToolbox.ciphertextLabel")
                }}</span>
                <code class="mono">{{ aesCipher }}</code>
                <el-button
                  :icon="CopyDocument"
                  text
                  size="small"
                  @click="copy(aesCipher)"
                />
              </div>
              <div class="out-line">
                <span class="fl">{{ t("pages.cryptoToolbox.saltLabel") }}</span>
                <code class="mono">{{ aesSalt }}</code>
                <el-button
                  :icon="CopyDocument"
                  text
                  size="small"
                  @click="copy(aesSalt)"
                />
              </div>
              <div class="out-line">
                <span class="fl">IV (B64)</span>
                <code class="mono">{{ aesIv }}</code>
                <el-button
                  :icon="CopyDocument"
                  text
                  size="small"
                  @click="copy(aesIv)"
                />
              </div>
            </div>
          </div>

          <div class="pane">
            <div class="field-row">
              <span class="fl">{{
                t("pages.cryptoToolbox.decryptParamsLabel")
              }}</span>
              <span class="dim"
                >{{ t("pages.cryptoToolbox.decryptParamsNote")
                }}{{ t("pages.cryptoToolbox.bringInNote") }}</span
              >
            </div>
            <div class="field-row">
              <span class="fl">{{ t("pages.cryptoToolbox.saltLabel") }}</span>
              <el-input
                v-model="aesSalt"
                class="mono"
                clearable
                :placeholder="t('pages.cryptoToolbox.decryptRequired')"
              />
            </div>
            <div class="field-row">
              <span class="fl">IV (B64)</span>
              <el-input
                v-model="aesIv"
                class="mono"
                clearable
                :placeholder="t('pages.cryptoToolbox.decryptRequired')"
              />
            </div>
            <el-input
              v-model="aesCipher"
              type="textarea"
              :rows="4"
              :placeholder="t('pages.cryptoToolbox.ciphertextPlaceholder')"
              class="mono"
            />
            <el-button
              type="warning"
              :icon="Unlock"
              :loading="aesBusy"
              @click="doAesDecrypt"
              >{{ t("pages.cryptoToolbox.decrypt") }}</el-button
            >
            <el-input
              v-if="aesDecPlain"
              v-model="aesDecPlain"
              type="textarea"
              readonly
              class="mono result"
            />
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.cryptoToolbox.tabRsa')" name="rsa">
        <div class="field-row">
          <span class="fl">{{ t("pages.cryptoToolbox.keyBitsLabel") }}</span>
          <el-radio-group v-model="rsaBits">
            <el-radio-button :value="1024">{{
              t("pages.cryptoToolbox.keySize1024")
            }}</el-radio-button>
            <el-radio-button :value="2048">2048</el-radio-button>
            <el-radio-button :value="3072">3072</el-radio-button>
            <el-radio-button :value="4096">4096</el-radio-button>
          </el-radio-group>
          <span class="fl ml">{{
            t("pages.cryptoToolbox.paddingHashLabel")
          }}</span>
          <el-select v-model="rsaHash" class="alg-select">
            <el-option
              v-for="h in ['SHA-1', 'SHA-256', 'SHA-384', 'SHA-512']"
              :key="h"
              :label="h"
              :value="h"
            />
          </el-select>
          <span class="fl ml">{{ t("pages.cryptoToolbox.outputLabel") }}</span>
          <el-radio-group v-model="rsaOutFormat">
            <el-radio-button value="base64">Base64</el-radio-button>
            <el-radio-button value="hex">Hex</el-radio-button>
          </el-radio-group>
          <el-button
            type="primary"
            size="small"
            :loading="rsaBusy"
            :icon="MagicStick"
            @click="doRsaGen"
            >{{ t("pages.cryptoToolbox.generateKeypair") }}</el-button
          >
        </div>
        <div class="grid2">
          <div class="pane">
            <div class="fl">{{ t("pages.cryptoToolbox.publicKeyLabel") }}</div>
            <el-input
              v-model="rsaPub"
              type="textarea"
              :rows="5"
              class="mono"
              :placeholder="t('pages.cryptoToolbox.pubKeyGenHint')"
            />
            <el-input
              v-model="rsaPlain"
              type="textarea"
              :rows="2"
              :placeholder="t('pages.cryptoToolbox.plaintext')"
              class="mono"
            />
            <el-button
              type="primary"
              :icon="Lock"
              :loading="rsaBusy"
              :disabled="!rsaPub"
              @click="doRsaEncrypt"
              >{{ t("pages.cryptoToolbox.publicKeyEncrypt") }}</el-button
            >
            <el-input
              v-if="rsaCipher"
              v-model="rsaCipher"
              type="textarea"
              class="mono result"
            />
            <el-button
              v-if="rsaCipher"
              :icon="CopyDocument"
              text
              size="small"
              @click="copy(rsaCipher)"
              >{{ t("pages.cryptoToolbox.copyCipher") }}</el-button
            >
          </div>
          <div class="pane">
            <div class="fl">{{ t("pages.cryptoToolbox.privateKeyLabel") }}</div>
            <el-input
              v-model="rsaPriv"
              type="textarea"
              :rows="5"
              class="mono"
              :placeholder="t('pages.cryptoToolbox.pubKeyGenShort')"
            />
            <el-input
              v-model="rsaCipher"
              type="textarea"
              :rows="3"
              class="mono"
              :placeholder="t('pages.cryptoToolbox.cipherToDecrypt')"
            />
            <el-button
              type="warning"
              :icon="Unlock"
              :loading="rsaBusy"
              :disabled="!rsaPriv || !rsaCipher"
              @click="doRsaDecrypt"
              >{{ t("pages.cryptoToolbox.privateKeyDecrypt") }}</el-button
            >
            <el-input
              v-if="rsaDecPlain"
              v-model="rsaDecPlain"
              type="textarea"
              readonly
              class="mono result"
            />
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.cryptoToolbox.tabHash')" name="hash">
        <div class="field-row">
          <el-input
            v-model="hashInput"
            class="mono"
            :placeholder="t('pages.cryptoToolbox.hashInputPlaceholder')"
            clearable
            @input="doHash"
            @keyup.enter="doHash"
          />
          <el-button @click="doHash">{{
            t("pages.cryptoToolbox.compute")
          }}</el-button>
        </div>
        <div v-if="Object.keys(hashOut).length" class="out-block">
          <div v-for="(v, k) in hashOut" :key="k" class="out-line">
            <span class="fl">{{ k }}</span>
            <code class="mono">{{ v }}</code>
            <el-button
              :icon="CopyDocument"
              text
              size="small"
              @click="copy(v)"
            />
          </div>
        </div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → el-tabs → el-tabs__content → el-tab-pane → .grid2 → .pane
   页面本身不滚；内容超出时由 .pane 内部滚动，输出区吃掉剩余高度。 */
.crypt-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
  height: 100%;
  min-height: 0;
  overflow: hidden;
  /* 卡片面底色用 --ydl-surface（--el-fill-color-blank 语义是表单控件底，
     暗色下会被 EP 默认值拖成不带主题色调的纯黑，见 _themes.scss html.dark 段注释） */
  background-color: var(--ydl-surface);
  border: 1px solid var(--el-border-color-lighter);
  // 页面级卡片面：与 el-card 同档圆角 12px（2026-11-02 圆角排查）
  border-radius: var(--ydl-radius-xl);
  .safe-tip {
    border-radius: 8px;
    flex-shrink: 0;
  }
}

/* 🔴 el-tabs 内容区默认无内边距，卡片/表单会贴住 tab 下划线。
   :deep() 写扁平顶层选择器 —— 嵌套写法会让作用域属性落在中间导致规则失配。 */
.crypt-page :deep(.el-tabs) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  padding: 15px;
}

/* tab 头（标签栏）不参与高度分配 */
.crypt-page :deep(.el-tabs__header) {
  flex-shrink: 0;
}

.crypt-page :deep(.el-tabs__content) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  padding: 12px 4px 0;
  overflow: hidden;
}

.crypt-page :deep(.el-tab-pane) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  padding-bottom: 4px;
}

.grid2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 18px;
  margin-top: 14px;
  flex: 1;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 14px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  min-height: 0;
  /* 内容超出时由 pane 内部滚动，页面本身不产生纵向滚动条 */
  overflow-y: auto;
}

.field-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  flex-shrink: 0;

  .fl {
    color: var(--el-text-color-secondary);
    font-size: var(--ydl-font-xs);
    flex-shrink: 0;
    min-width: 72px;
  }

  .ml {
    margin-left: 12px;
  }

  .alg-select {
    width: 120px;
  }
}

.mono {
  font-family: Consolas, "Courier New", monospace;
  font-size: var(--ydl-font-xs);
  word-break: break-all;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}

/* 输出区：吃掉剩余高度，不再按固定行数排布 */
.out-block {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px;
  background: var(--el-fill-color-light);
  border-radius: 6px;
  flex: 1;
  min-height: 0;
  overflow: auto;

  .out-line {
    display: flex;
    align-items: flex-start;
    gap: 8px;

    code {
      flex: 1;
      min-width: 0;
    }
  }
}

/* 结果 textarea：撑满 pane 剩余高度（模板里已去掉 :rows） */
.result {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.result :deep(textarea) {
  flex: 1;
  min-height: 0;
  height: 100%;
  resize: none;
  color: var(--el-color-success);
}
</style>
