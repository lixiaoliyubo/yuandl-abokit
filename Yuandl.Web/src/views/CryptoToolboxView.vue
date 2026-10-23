<script setup lang="ts">

/**
 * 加解密工具箱 —— WebCrypto：AES-GCM/CBC（PBKDF2 口令派生）、RSA-OAEP、纯哈希
 * 密钥与明文全部在渲染进程内处理，不出网不落盘
 */
import { ref } from "vue";
import { ElMessage } from "element-plus";
import { CopyDocument, Lock, Unlock } from "@element-plus/icons-vue";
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
defineOptions({ name: "utility-crypto-toolbox" });

const activeTab = ref("aes");

async function copy(text: string | undefined, label = "已复制") {
  if (!text) return;
  try {
    await navigator.clipboard.writeText(text);
    ElMessage.success(label);
  } catch {
    ElMessage.error("复制失败");
  }
}

// ---------------- AES ----------------
const aesMode = ref<AesMode>("AES-GCM");
const aesKeyBits = ref<AesKeyBits>(256);
const aesHash = ref<HashAlg>("SHA-256");
const aesIterations = ref(100000);
const aesPassword = ref("");
const aesPlain = ref("你好，源动力开发站！");
const aesCipher = ref("");
const aesSalt = ref("");
const aesIv = ref("");
const aesDecPlain = ref("");
const aesBusy = ref(false);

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

async function doAesEncrypt() {
  aesBusy.value = true;
  try {
    const r = await aesEncrypt(aesPlain.value, aesParams());
    aesCipher.value = r.cipherB64;
    aesSalt.value = r.saltB64;
    aesIv.value = r.ivB64;
    ElMessage.success("加密成功（盐与 IV 已一并输出，解密时需带回）");
  } catch (e) {
    ElMessage.error((e as Error).message);
  } finally {
    aesBusy.value = false;
  }
}

async function doAesDecrypt() {
  aesBusy.value = true;
  try {
    aesDecPlain.value = await aesDecrypt(aesCipher.value, aesParams());
    ElMessage.success("解密成功");
  } catch (e) {
    aesDecPlain.value = "";
    ElMessage.error(
      `解密失败：${(e as Error).message}（常见原因：口令不符 / 盐或 IV 不对 / 密文被改动）`,
    );
  } finally {
    aesBusy.value = false;
  }
}

// ---------------- RSA ----------------
const rsaBits = ref<RsaBits>(2048);
const rsaHash = ref<HashAlg>("SHA-256");
const rsaOutFormat = ref<OutFormat>("base64");
const rsaPub = ref("");
const rsaPriv = ref("");
const rsaPlain = ref("RSA 测试");
const rsaCipher = ref("");
const rsaDecPlain = ref("");
const rsaBusy = ref(false);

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
    ElMessage.success(`已生成 ${rsaBits.value} 位密钥对`);
  } catch (e) {
    ElMessage.error((e as Error).message);
  } finally {
    rsaBusy.value = false;
  }
}

async function doRsaEncrypt() {
  rsaBusy.value = true;
  try {
    rsaCipher.value = await rsaEncrypt(
      rsaPub.value,
      rsaPlain.value,
      rsaHash.value,
    );
    ElMessage.success("公钥加密成功");
  } catch (e) {
    ElMessage.error((e as Error).message);
  } finally {
    rsaBusy.value = false;
  }
}

async function doRsaDecrypt() {
  rsaBusy.value = true;
  try {
    rsaDecPlain.value = await rsaDecrypt(
      rsaPriv.value,
      rsaCipher.value,
      rsaHash.value,
    );
    ElMessage.success("私钥解密成功");
  } catch (e) {
    rsaDecPlain.value = "";
    ElMessage.error(`解密失败：${(e as Error).message}`);
  } finally {
    rsaBusy.value = false;
  }
}

// ---------------- 哈希 ----------------
const hashInput = ref("hello");
const hashOut = ref<Record<string, string>>({});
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
      title="全部加解密在浏览器引擎（WebCrypto）内完成：口令、密钥与明文不出网、不落盘，可安全处理敏感内容"
    />

    <el-tabs v-model="activeTab">
      <el-tab-pane label="AES 对称加密" name="aes">
        <div class="grid2">
          <div class="pane">
            <div class="field-row">
              <span class="fl">口令</span>
              <el-input
                v-model="aesPassword"
                type="password"
                show-password
                placeholder="加密口令"
                clearable
                class="mono"
              />
            </div>
            <div class="field-row">
              <span class="fl">算法</span>
              <el-radio-group v-model="aesMode">
                <el-radio-button value="AES-GCM"
                  >AES-GCM（推荐，带认证）</el-radio-button
                >
                <el-radio-button value="AES-CBC">AES-CBC</el-radio-button>
              </el-radio-group>
            </div>
            <div class="field-row">
              <span class="fl">密钥长度</span>
              <el-radio-group v-model="aesKeyBits">
                <el-radio-button :value="128">128</el-radio-button>
                <el-radio-button :value="256">256</el-radio-button>
              </el-radio-group>
              <span class="fl ml">KDF 轮次</span>
              <el-input-number
                v-model="aesIterations"
                :min="10000"
                :max="2000000"
                :step="10000"
                size="small"
              />
            </div>
            <el-input
              v-model="aesPlain"
              type="textarea"
              :rows="4"
              placeholder="明文"
              class="mono"
            />
            <el-button
              type="primary"
              :icon="Lock"
              :loading="aesBusy"
              @click="doAesEncrypt"
              >加密</el-button
            >
            <div v-if="aesCipher" class="out-block">
              <div class="out-line">
                <span class="fl">密文</span>
                <code class="mono">{{ aesCipher }}</code>
                <el-button
                  :icon="CopyDocument"
                  text
                  size="small"
                  @click="copy(aesCipher)"
                />
              </div>
              <div class="out-line">
                <span class="fl">盐 (B64)</span>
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
              <span class="fl">解密参数</span>
              <span class="dim"
                >口令/算法/KDF 沿用左侧，盐与 IV
                已自动带入；也可粘贴他人输出的盐与 IV</span
              >
            </div>
            <div class="field-row">
              <span class="fl">盐 (B64)</span>
              <el-input
                v-model="aesSalt"
                class="mono"
                clearable
                placeholder="解密必需"
              />
            </div>
            <div class="field-row">
              <span class="fl">IV (B64)</span>
              <el-input
                v-model="aesIv"
                class="mono"
                clearable
                placeholder="解密必需"
              />
            </div>
            <el-input
              v-model="aesCipher"
              type="textarea"
              :rows="4"
              placeholder="密文（Base64 或十六进制均可）"
              class="mono"
            />
            <el-button
              type="warning"
              :icon="Unlock"
              :loading="aesBusy"
              @click="doAesDecrypt"
              >解密</el-button
            >
            <el-input
              v-if="aesDecPlain"
              v-model="aesDecPlain"
              type="textarea"
              :rows="3"
              readonly
              class="mono result"
            />
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane label="RSA 非对称" name="rsa">
        <div class="field-row">
          <span class="fl">密钥位数</span>
          <el-radio-group v-model="rsaBits">
            <el-radio-button :value="1024">1024（测试）</el-radio-button>
            <el-radio-button :value="2048">2048</el-radio-button>
            <el-radio-button :value="3072">3072</el-radio-button>
            <el-radio-button :value="4096">4096</el-radio-button>
          </el-radio-group>
          <span class="fl ml">填充哈希</span>
          <el-select v-model="rsaHash" size="small" class="alg-select">
            <el-option
              v-for="h in ['SHA-1', 'SHA-256', 'SHA-384', 'SHA-512']"
              :key="h"
              :label="h"
              :value="h"
            />
          </el-select>
          <span class="fl ml">输出</span>
          <el-radio-group v-model="rsaOutFormat">
            <el-radio-button value="base64">Base64</el-radio-button>
            <el-radio-button value="hex">Hex</el-radio-button>
          </el-radio-group>
          <el-button
            type="primary"
            size="small"
            :loading="rsaBusy"
            @click="doRsaGen"
            >生成密钥对</el-button
          >
        </div>
        <div class="grid2">
          <div class="pane">
            <div class="fl">公钥 (SPKI) — 分发给别人加密用</div>
            <el-input
              v-model="rsaPub"
              type="textarea"
              :rows="5"
              class="mono"
              placeholder="生成密钥对后自动填入；也可粘贴对方公钥"
            />
            <el-input
              v-model="rsaPlain"
              type="textarea"
              :rows="2"
              placeholder="明文"
              class="mono"
            />
            <el-button
              type="primary"
              :icon="Lock"
              :loading="rsaBusy"
              :disabled="!rsaPub"
              @click="doRsaEncrypt"
              >公钥加密</el-button
            >
            <el-input
              v-if="rsaCipher"
              v-model="rsaCipher"
              type="textarea"
              :rows="3"
              class="mono result"
            />
            <el-button
              v-if="rsaCipher"
              :icon="CopyDocument"
              text
              size="small"
              @click="copy(rsaCipher)"
              >复制密文</el-button
            >
          </div>
          <div class="pane">
            <div class="fl">私钥 (PKCS#8) — 自己保存解密用，切勿外传</div>
            <el-input
              v-model="rsaPriv"
              type="textarea"
              :rows="5"
              class="mono"
              placeholder="生成密钥对后自动填入"
            />
            <el-input
              v-model="rsaCipher"
              type="textarea"
              :rows="3"
              class="mono"
              placeholder="要解密的密文（Base64）"
            />
            <el-button
              type="warning"
              :icon="Unlock"
              :loading="rsaBusy"
              :disabled="!rsaPriv || !rsaCipher"
              @click="doRsaDecrypt"
              >私钥解密</el-button
            >
            <el-input
              v-if="rsaDecPlain"
              v-model="rsaDecPlain"
              type="textarea"
              :rows="2"
              readonly
              class="mono result"
            />
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane label="哈希" name="hash">
        <div class="field-row">
          <el-input
            v-model="hashInput"
            class="mono"
            placeholder="输入文本，实时计算"
            clearable
            @input="doHash"
            @keyup.enter="doHash"
          />
          <el-button @click="doHash">计算</el-button>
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
.crypt-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
  background-color: var(--el-fill-color-blank);
  border: 1px solid var(--el-border-color-lighter);
  .safe-tip {
    border-radius: 8px;
  }
}

.grid2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 18px;
  margin-top: 14px;
}

.pane {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 14px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
}

.field-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .fl {
    color: var(--el-text-color-secondary);
    font-size: 13px;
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
  font-size: 13px;
  word-break: break-all;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.out-block {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px;
  background: var(--el-fill-color-light);
  border-radius: 6px;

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

.result :deep(textarea) {
  color: var(--el-color-success);
}
</style>

