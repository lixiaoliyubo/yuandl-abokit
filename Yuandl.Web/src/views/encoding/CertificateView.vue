<script setup lang="ts">
import { formatHostError } from "@/api/bridge";
import { computed, ref, watch } from "vue";
import { ElMessage } from "element-plus";
import { useI18n } from "vue-i18n";
import { hostApi, isDomainAvailable } from "@/api/host";
import {
  extractDropFiles,
  hasDropFiles,
  resolveDroppedFilePaths,
} from "@/api/drop";
import { hasMessage } from "@/locales";
import type {
  CertificateProbeEntryDto,
  CertificateStoreEntryDto,
} from "@/types/host";
import { CopyDocument, DocumentCopy, FolderOpened, VideoPlay } from '@element-plus/icons-vue';
defineOptions({ name: "encoding-certificate" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/encoding/certificate.ts` 下。
 */
const { t } = useI18n();

/**
 * 证书解析
 * ----------------------------------------------------------------------------
 * 证书解码（X509Certificate2 + ASN.1 扩展解析）在 C# 侧（`file.DecodeCertificate` / `file.ParseCertificateFile`），
 * 前端只做参数收集与结果展示（「加密证书」边界 → 走桥接）。
 *
 * 两个入口（「打开证书文件」按钮 / 拖拽投放）走同一条 C# 路径。
 */

const fileBridgeAvailable = isDomainAvailable("file");
const nativeBridgeAvailable = isDomainAvailable("native");

/** 旧 `CertificatePageViewModel.AllowedFileExtensions`：`.cer;.crt;.pfx;.pem` */
const ALLOWED_EXTENSIONS = [".cer", ".crt", ".pfx", ".pem"];

const activeTab = ref<"parse" | "inspect">("parse");

const inputValue = ref("");
const passwordValue = ref("");
const outputValue = ref("");
const certificateFile = ref("");

/** 拖拽进入的嵌套层数（dragenter/dragleave 在子元素间穿梭会成对增减，须计数而非布尔） */
const dragDepth = ref(0);
const dragActive = computed(() => dragDepth.value > 0);

let timer: ReturnType<typeof setTimeout> | null = null;

/** 返回错误文本。 */
function errorText(cause: unknown): string {
  return formatHostError(cause);
}

/** 返回扩展名。 */
function extensionOf(fileName: string): string {
  const dot = fileName.lastIndexOf(".");
  return dot < 0 ? "" : fileName.slice(dot).toLowerCase();
}

/** 调度解码。 */
function scheduleDecode(): void {
  if (timer) clearTimeout(timer);
  timer = setTimeout(() => {
    void decode();
  }, 200);
}

/** 渲染宿主提示：优先词条键，否则用解码文本。 */
function decodedText(result: {
  decoded: string;
  messageKey?: string | null;
}): string {
  if (result.messageKey) {
    return hasMessage(result.messageKey)
      ? t(result.messageKey)
      : result.messageKey;
  }
  return result.decoded;
}

/** 解码。 */
async function decode(): Promise<void> {
  if (!inputValue.value) {
    outputValue.value = "";
    return;
  }
  try {
    const result = await hostApi.file.decodeCertificate(
      inputValue.value,
      passwordValue.value,
    );
    outputValue.value = decodedText(result);
  } catch (cause: unknown) {
    outputValue.value = t("pages.certificate.decodeFailed", {
      msg: errorText(cause),
    });
  }
}

watch([inputValue, passwordValue], scheduleDecode);

/** 读取并解码指定路径的证书（两个入口共用） */
async function loadCertificateFile(path: string): Promise<void> {
  certificateFile.value = path;
  const result = await hostApi.file.parseCertificateFile(path);
  inputValue.value = result.raw ?? "";
  outputValue.value = decodedText(result);
}

/** 响应打开文件事件。 */
async function onOpenFile(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning(t("pages.certificate.bridgeUnavailable"));
    return;
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.certificate.pickTitle"),
      filter: t("pages.certificate.pickFilter"),
    });
    if (picked.canceled || !picked.paths.length) return;
    await loadCertificateFile(picked.paths[0]);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.openFailed", { msg: errorText(cause) }),
    );
  }
}

// ---------------------------------------------------------------------------
// 拖拽投放
// ---------------------------------------------------------------------------

function onDragEnter(event: DragEvent): void {
  if (!hasDropFiles(event)) return;
  dragDepth.value += 1;
}

/** 响应拖拽超出事件。 */
function onDragOver(event: DragEvent): void {
  if (!hasDropFiles(event)) return;
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = "copy";
  }
  dragDepth.value = Math.max(dragDepth.value, 1);
}

/** 响应拖拽离开事件。 */
function onDragLeave(): void {
  // 不判 hasDropFiles：离开时 types 未必还在，判了会让计数卡住、高亮不灭
  dragDepth.value = Math.max(0, dragDepth.value - 1);
}

/** 响应丢弃事件。 */
async function onDrop(event: DragEvent): Promise<void> {
  dragDepth.value = 0;

  const files = extractDropFiles(event);
  if (!files.length) return;

  const file = files[0];
  const extension = extensionOf(file.name);
  if (!ALLOWED_EXTENSIONS.includes(extension)) {
    ElMessage.error(
      t("pages.certificate.unsupportedType", {
        ext: extension || file.name,
        supported: ALLOWED_EXTENSIONS.join(" / "),
      }),
    );
    return;
  }

  if (!fileBridgeAvailable) {
    ElMessage.warning(t("pages.certificate.bridgeUnavailable"));
    return;
  }

  const paths = await resolveDroppedFilePaths([file]);
  if (!paths.length) {
    ElMessage.error(t("pages.certificate.dropPathFailed"));
    return;
  }

  try {
    await loadCertificateFile(paths[0]);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.loadFailed", { msg: errorText(cause) }),
    );
  }
}

/** 复制内容。 */
async function copy(text: string): Promise<void> {
  if (!text) return;
  try {
    await hostApi.native.copyText(text);
    ElMessage.success(t("pages.certificate.copyOk"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.copyFailed", { msg: errorText(cause) }),
    );
  }
}

/** 粘贴内容。 */
async function paste(): Promise<void> {
  try {
    inputValue.value = (await hostApi.native.readClipboardText()).text;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.certificate.pasteFailed", { msg: errorText(cause) }),
    );
  }
}

// ---------------------------------------------------------------------------
// 到期巡检（清单 ⑧.71）
// ---------------------------------------------------------------------------

/** 巡检子模式：本机存储 / 远程域名 */
const inspectMode = ref<"store" | "domain">("store");

/** 告警阈值（剩余天数 ≤ 它标黄，< 0 标红） */
const threshold = ref(30);

/** 已勾选的存储范围（宿主只认这 4 个白名单值） */
const scopes = ref<string[]>(["CurrentUser/My", "LocalMachine/My"]);

const storeEntries = ref<CertificateStoreEntryDto[]>([]);
const scanning = ref(false);
/** 扫过一次之后才区分「空态」与「无数据」两种文案 */
const scanned = ref(false);

const domainText = ref("");
const probePort = ref(443);
const probeEntries = ref<CertificateProbeEntryDto[]>([]);
const probing = ref(false);
const probeElapsedMs = ref(0);
const probeTruncated = ref(false);
/** 巡检过一次才显示汇总（否则空表状态与汇总会互相打架） */
const probed = ref(false);

/** 需关注的证书张数（阈值内到期 + 已过期） */
const warnCount = computed(
  () => storeEntries.value.filter((item) => item.daysLeft <= threshold.value).length,
);

/** 上次扫描的汇总文案 */
const scanSummary = computed(() =>
  t("pages.certificate.scanSummary", {
    total: storeEntries.value.length,
    warn: warnCount.value,
    days: threshold.value,
  }),
);

/** 巡检成功的域名数 */
const probeOkCount = computed(
  () => probeEntries.value.filter((item) => item.ok).length,
);

/** 上次域名巡检的汇总文案 */
const probeSummary = computed(() =>
  t("pages.certificate.probeSummary", {
    ok: probeOkCount.value,
    total: probeEntries.value.length,
    ms: probeElapsedMs.value,
  }),
);

/**
 * 剩余天数的语义色：已过期 → 红，阈值内 → 黄，其余 → 绿。
 *
 * 用 Element Plus 的语义 type 而不是自选颜色：深浅主题自动协调，也不违反「禁硬编码色」。
 */
function daysTone(daysLeft: number): "danger" | "warning" | "success" {
  if (daysLeft < 0) return "danger";
  return daysLeft <= threshold.value ? "warning" : "success";
}

/** 状态列文案 */
function stateText(daysLeft: number): string {
  if (daysLeft < 0) return t("pages.certificate.stateExpired");
  if (daysLeft <= threshold.value) {
    return t("pages.certificate.stateExpiring", { days: daysLeft });
  }
  return t("pages.certificate.stateOk");
}

/**
 * ISO 时间 → `YYYY-MM-DD`。
 *
 * 🔴 手写补零而不用 `toLocaleDateString()`：后者受运行环境区域设置影响，
 * 同一份时间在中英文系统上格式不同，截图巡检会「看起来像两个功能」。
 */
function formatDate(iso: string): string {
  if (!iso) return "—";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  const pad = (n: number): string => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** 存储位置文案（宿主只给稳定标识） */
function storeLabel(location: string, store: string): string {
  const where =
    location === "LocalMachine"
      ? t("pages.certificate.locationLocalMachine")
      : t("pages.certificate.locationCurrentUser");
  const which =
    store === "Root"
      ? t("pages.certificate.scopeRoot")
      : t("pages.certificate.scopeMy");
  return `${where} · ${which}`;
}

/** 远程巡检失败原因（稳定码 → 当前语言） */
function probeErrorText(entry: CertificateProbeEntryDto): string {
  const code = entry.errorCode ?? "failed";
  const key = `pages.certificate.probeErrors.${code}`;
  return hasMessage(key) ? t(key) : t("pages.certificate.probeErrors.failed");
}

/** 指纹只显示前 16 位（完整值放 title） */
function shortThumbprint(value: string): string {
  if (!value) return "—";
  return value.length > 16 ? `${value.slice(0, 16)}…` : value;
}

/** 扫本机证书存储 */
async function scanStores(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.certificate.bridgeUnavailable"));
    return;
  }
  if (!scopes.value.length) {
    ElMessage.warning(t("pages.certificate.errNoScope"));
    return;
  }

  scanning.value = true;
  try {
    const result = await hostApi.native.certificateScanStores(scopes.value);
    storeEntries.value = result.items;
    scanned.value = true;
  } catch (cause: unknown) {
    ElMessage.error(t("pages.certificate.errScan", { msg: errorText(cause) }));
  } finally {
    scanning.value = false;
  }
}

/** 巡检域名（真实握手，宿主侧 30 条上限 / 4 路并发） */
async function probeDomains(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.certificate.bridgeUnavailable"));
    return;
  }

  const hosts = domainText.value
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0 && !line.startsWith("#"));
  if (!hosts.length) {
    ElMessage.warning(t("pages.certificate.errNoDomain"));
    return;
  }

  probing.value = true;
  try {
    const result = await hostApi.native.certificateProbeHosts(hosts, probePort.value);
    probeEntries.value = result.items;
    probeElapsedMs.value = result.elapsedMs;
    probeTruncated.value = result.truncated;
    probed.value = true;
  } catch (cause: unknown) {
    ElMessage.error(t("pages.certificate.errProbe", { msg: errorText(cause) }));
  } finally {
    probing.value = false;
  }
}
</script>

<template>
  <div class="certificate">
    <el-tabs v-model="activeTab" class="cert-tabs">
      <!-- ── 解析：原有能力（拖拽 / 粘贴 / 解码展示）────────────────────── -->
      <el-tab-pane :label="$t('pages.certificate.tabParse')" name="parse">
        <div class="pane pane-parse">
          <el-card shadow="never">
            <!-- 拖拽投放区：虚线矩形 + 整块铺满的按钮 -->
            <div
              class="drop-zone"
              :class="{ 'is-active': dragActive }"
              @dragenter.prevent="onDragEnter"
              @dragover.prevent="onDragOver"
              @dragleave="onDragLeave"
              @drop.prevent="onDrop"
            >
              <el-button class="drop-button" :icon="FolderOpened" @click="onOpenFile">{{
                $t("pages.certificate.pickFile")
              }}</el-button>
              <span class="drop-hint">
                {{
                  $t("pages.certificate.dropHint", {
                    exts: ALLOWED_EXTENSIONS.join(" / "),
                  })
                }}
              </span>
            </div>

            <div v-if="certificateFile" class="file-path" :title="certificateFile">
              {{ certificateFile }}
            </div>

            <div class="io">
              <el-input
                v-model="inputValue"
                type="textarea"
                :autosize="{ minRows: 3, maxRows: 6 }"
                :placeholder="$t('pages.certificate.inputPlaceholder')"
              />
              <el-input
                v-model="passwordValue"
                type="password"
                :placeholder="$t('pages.certificate.passwordPlaceholder')"
              />
            </div>
            <div class="actions">
              <el-button size="small" :icon="DocumentCopy" @click="paste">{{
                $t("pages.certificate.paste")
              }}</el-button>
              <el-button size="small" :icon="CopyDocument" @click="copy(inputValue)">{{
                $t("pages.certificate.copyInput")
              }}</el-button>
            </div>
          </el-card>

          <el-card shadow="never">
            <template #header>
              <div class="output-header">
                <span>{{ $t("pages.certificate.detailTitle") }}</span>
                <el-button size="small" :icon="CopyDocument" @click="copy(outputValue)">{{
                  $t("pages.certificate.copy")
                }}</el-button>
              </div>
            </template>
            <el-input
              v-model="outputValue"
              type="textarea"
              readonly
              class="output"
              :placeholder="$t('pages.certificate.outputPlaceholder')"
            />
          </el-card>
        </div>
      </el-tab-pane>

      <!-- ── 巡检：本机存储 + 域名证书的到期时间（清单 ⑧.71）────────────── -->
      <el-tab-pane :label="$t('pages.certificate.tabInspect')" name="inspect">
        <div class="pane pane-inspect">
          <el-card shadow="never" class="inspect-bar">
            <div class="bar-row">
              <el-radio-group v-model="inspectMode" size="small">
                <el-radio-button value="store">{{
                  $t("pages.certificate.modeStore")
                }}</el-radio-button>
                <el-radio-button value="domain">{{
                  $t("pages.certificate.modeDomain")
                }}</el-radio-button>
              </el-radio-group>

              <span class="bar-label">{{
                $t("pages.certificate.thresholdLabel")
              }}</span>
              <el-input-number
                v-model="threshold"
                :min="1"
                :max="3650"
                :step="1"
                size="small"
                controls-position="right"
                class="threshold-input"
              />
              <span class="bar-unit">{{
                $t("pages.certificate.thresholdUnit")
              }}</span>
              <span class="bar-hint dim">{{
                $t("pages.certificate.thresholdHint")
              }}</span>
            </div>

            <div v-if="inspectMode === 'store'" class="bar-row">
              <span class="bar-label">{{
                $t("pages.certificate.scopeLegend")
              }}</span>
              <el-checkbox-group v-model="scopes" size="small">
                <el-checkbox value="CurrentUser/My">{{
                  $t("pages.certificate.locationCurrentUser") +
                  " · " +
                  $t("pages.certificate.scopeMy")
                }}</el-checkbox>
                <el-checkbox value="LocalMachine/My">{{
                  $t("pages.certificate.locationLocalMachine") +
                  " · " +
                  $t("pages.certificate.scopeMy")
                }}</el-checkbox>
                <el-checkbox value="CurrentUser/Root">{{
                  $t("pages.certificate.locationCurrentUser") +
                  " · " +
                  $t("pages.certificate.scopeRoot")
                }}</el-checkbox>
                <el-checkbox value="LocalMachine/Root">{{
                  $t("pages.certificate.locationLocalMachine") +
                  " · " +
                  $t("pages.certificate.scopeRoot")
                }}</el-checkbox>
              </el-checkbox-group>

              <el-button
                type="primary"
                size="small"
                :loading="scanning"
                class="bar-action"
                :icon="VideoPlay"
                @click="scanStores"
              >
                {{
                  scanning
                    ? $t("pages.certificate.scanning")
                    : $t("pages.certificate.scanStores")
                }}
              </el-button>
              <span v-if="scanned" class="bar-hint dim">{{
                scanSummary
              }}</span>
            </div>

            <div v-else class="bar-row domain-row">
              <div class="domain-input">
                <span class="bar-label">{{
                  $t("pages.certificate.domainLabel")
                }}</span>
                <el-input
                  v-model="domainText"
                  type="textarea"
                  :rows="2"
                  resize="none"
                  :placeholder="$t('pages.certificate.domainPlaceholder')"
                />
              </div>
              <div class="domain-side">
                <span class="bar-label">{{
                  $t("pages.certificate.portLabel")
                }}</span>
                <el-input-number
                  v-model="probePort"
                  :min="1"
                  :max="65535"
                  :step="1"
                  size="small"
                  controls-position="right"
                  class="port-input"
                />
                <el-button
                  type="primary"
                  size="small"
                  :loading="probing"
                  @click="probeDomains"
                >
                  {{
                    probing
                      ? $t("pages.certificate.probing")
                      : $t("pages.certificate.probeDomains")
                  }}
                </el-button>
              </div>
            </div>
          </el-card>

          <el-card shadow="never" class="inspect-result">
            <!-- 本机存储结果 -->
            <template v-if="inspectMode === 'store'">
              <el-empty
                v-if="!storeEntries.length"
                :image-size="72"
                :description="$t('pages.certificate.scanEmpty')"
              />
              <el-table
                v-else
                :data="storeEntries"
                size="small"
                stripe
                height="100%"
                class="yd-zebra inspect-table"
              >
                <el-table-column
                  :label="$t('pages.certificate.colStatus')"
                  width="130"
                >
                  <template #default="{ row }">
                    <el-tag :type="daysTone(row.daysLeft)" size="small">
                      {{ stateText(row.daysLeft) }}
                    </el-tag>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colDaysLeft')"
                  width="90"
                  align="right"
                >
                  <template #default="{ row }">
                    <span :class="`days days-${daysTone(row.daysLeft)}`">{{
                      row.daysLeft
                    }}</span>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colSubject')"
                  min-width="220"
                  show-overflow-tooltip
                >
                  <template #default="{ row }">
                    <span class="mono">{{ row.subjectCn }}</span>
                    <el-tag
                      v-if="row.hasPrivateKey"
                      size="small"
                      type="info"
                      class="key-tag"
                      >{{ $t("pages.certificate.hasPrivateKey") }}</el-tag
                    >
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colIssuer')"
                  min-width="200"
                  show-overflow-tooltip
                >
                  <template #default="{ row }">
                    <span class="dim">{{ row.issuer }}</span>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colNotAfter')"
                  width="120"
                >
                  <template #default="{ row }">
                    {{ formatDate(row.notAfter) }}
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colStore')"
                  width="170"
                >
                  <template #default="{ row }">
                    <span class="dim">{{
                      storeLabel(row.location, row.store)
                    }}</span>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colThumbprint')"
                  width="160"
                >
                  <template #default="{ row }">
                    <span class="mono dim" :title="row.thumbprint">{{
                      shortThumbprint(row.thumbprint)
                    }}</span>
                  </template>
                </el-table-column>
              </el-table>
            </template>

            <!-- 域名巡检结果 -->
            <template v-else>
              <el-empty
                v-if="!probeEntries.length"
                :image-size="72"
                :description="$t('pages.certificate.probeEmpty')"
              />
              <el-table
                v-else
                :data="probeEntries"
                size="small"
                stripe
                height="100%"
                class="yd-zebra inspect-table"
              >
                <el-table-column
                  :label="$t('pages.certificate.colStatus')"
                  width="130"
                >
                  <template #default="{ row }">
                    <el-tag v-if="!row.ok" type="danger" size="small">{{
                      $t("pages.certificate.stateFailed")
                    }}</el-tag>
                    <el-tag v-else :type="daysTone(row.daysLeft)" size="small">
                      {{ stateText(row.daysLeft) }}
                    </el-tag>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colDomain')"
                  min-width="200"
                  show-overflow-tooltip
                >
                  <template #default="{ row }">
                    <span class="mono">{{ row.host }}:{{ row.port }}</span>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colDaysLeft')"
                  width="80"
                  align="right"
                >
                  <template #default="{ row }">
                    <span
                      v-if="row.ok"
                      :class="`days days-${daysTone(row.daysLeft)}`"
                      >{{ row.daysLeft }}</span
                    >
                    <span v-else class="dim">—</span>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colNotAfter')"
                  width="120"
                >
                  <template #default="{ row }">
                    {{ formatDate(row.notAfter) }}
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colIssuer')"
                  min-width="180"
                  show-overflow-tooltip
                >
                  <template #default="{ row }">
                    <span class="dim">{{ row.issuer || "—" }}</span>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colProtocol')"
                  width="100"
                >
                  <template #default="{ row }">
                    <span class="dim">{{ row.protocol || "—" }}</span>
                  </template>
                </el-table-column>
                <el-table-column
                  :label="$t('pages.certificate.colError')"
                  min-width="200"
                >
                  <template #default="{ row }">
                    <span v-if="!row.ok" :title="row.errorDetail || ''">
                      {{ probeErrorText(row) }}
                    </span>
                    <el-tooltip
                      v-else-if="row.policyErrors"
                      :content="row.policyErrors"
                      placement="top"
                    >
                      <el-tag type="warning" size="small">{{
                        $t("pages.certificate.chainInvalid")
                      }}</el-tag>
                    </el-tooltip>
                    <span v-else class="dim">—</span>
                  </template>
                </el-table-column>
              </el-table>
            </template>

            <div
              v-if="inspectMode === 'domain' && probed && probeEntries.length"
              class="probe-foot"
            >
              <span class="dim">{{ probeSummary }}</span>
              <span v-if="probeTruncated" class="dim probe-truncated">{{
                $t("pages.certificate.probeTruncated")
              }}</span>
            </div>
          </el-card>
        </div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → tabs → 内容区 → 面板 → 结果卡 → 表格。
   🔴 每层都要 min-height:0，少一层表格就会把页面顶出滚动条。 */
.certificate {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  overflow: hidden;

  > :deep(.el-tabs) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }

  > :deep(.el-tabs__header) {
    flex-shrink: 0;
    margin-bottom: 10px;
  }

  > :deep(.el-tabs__content) {
    flex: 1;
    min-height: 0;
  }
}

.pane {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

/* 解析面板：输入卡按内容自然高，输出卡吃掉剩余高度 */
.pane-parse {
  > :deep(.el-card:first-child) {
    flex-shrink: 0;
  }

  > :deep(.el-card:last-child) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }

  > :deep(.el-card:last-child .el-card__body) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }
}

/* 巡检面板：控制条固定高，结果卡吃剩余高度 */
.pane-inspect {
  .inspect-bar {
    flex-shrink: 0;

    :deep(.el-card__body) {
      padding: 12px 16px;
    }
  }

  .inspect-result {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;

    :deep(.el-card__body) {
      display: flex;
      flex-direction: column;
      flex: 1;
      min-height: 0;
      padding: 12px 16px;
    }
  }
}

.bar-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  & + .bar-row {
    margin-top: 10px;
  }
}

.bar-label {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-regular);
  white-space: nowrap;
}

.bar-unit {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

/* 提示语占剩余宽度，长英文靠省略号收（title 里有全文） */
.bar-hint {
  flex: 1 1 200px;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.bar-action {
  margin-left: auto;
}

.threshold-input {
  width: 96px;
}

.port-input {
  width: 110px;
}

.domain-row {
  align-items: flex-start;
}

.domain-input {
  display: flex;
  flex-direction: column;
  gap: 6px;
  flex: 1;
  min-width: 280px;
}

.domain-side {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-left: auto;
  padding-top: 24px;
}

/* 表格吃掉结果卡剩余高度（与 PortManager 同口径：height="100%" + flex） */
.inspect-table {
  flex: 1;
  min-height: 0;
}

.probe-foot {
  display: flex;
  align-items: center;
  gap: 12px;
  padding-top: 8px;
  flex-shrink: 0;
  font-size: var(--yd-font-xs);
}

.probe-truncated {
  color: var(--el-color-warning);
}

.days {
  font-variant-numeric: tabular-nums;
  font-weight: 600;
}

.days-danger {
  color: var(--el-color-danger);
}

.days-warning {
  color: var(--el-color-warning);
}

.days-success {
  color: var(--el-color-success);
}

.mono {
  font-family: Consolas, "Courier New", monospace;
}

.key-tag {
  margin-left: 6px;
}

.drop-zone {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  /* 🔴 不能太高：输入区是「按内容自然高度」的固定块，占多了会把输出区压扁。
     140px 会让输出区在 800px 高的窗口里只剩 ~160px。 */
  min-height: 96px;
  margin-bottom: 10px;
  border: 2px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  transition:
    border-color 0.2s,
    background-color 0.2s;
}

.drop-zone.is-active {
  border-color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}

.drop-button {
  min-width: 260px;
  height: 40px;
}

.drop-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.file-path {
  margin-bottom: 10px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.io {
  display: flex;
  gap: 10px;
}

.io > * {
  flex: 1;
  min-width: 0;
}

.actions {
  margin-top: 8px;
  display: flex;
  gap: 8px;
}

.output-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

/* 输出 textarea：撑满输出卡剩余高度（模板里已去掉 :rows） */
.output {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.output :deep(textarea) {
  flex: 1;
  min-height: 0;
  height: 100%;
  resize: none;
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}
</style>
