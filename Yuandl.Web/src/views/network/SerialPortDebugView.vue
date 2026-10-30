<script setup lang="ts">
import {
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  reactive,
  ref,
} from "vue";
import { ElMessage } from "element-plus";
import { hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, formatHostError } from "@/api/bridge"
import {
  HostMessageNames,
  type SerialRxPayload,
  type SerialStatePayload,
} from "@/api/messages";
import { useI18n } from "vue-i18n";
import { usePageLoading } from '@/composables/usePageLoading'
import { usePageTask } from '@/composables/usePageTask'
import { Delete, DocumentChecked, FolderOpened, Promotion } from '@element-plus/icons-vue'

const { t } = useI18n();
defineOptions({ name: "debugging-serial" });

/**
 * 串口调试
 * ----------------------------------------------------------------------------
 * 布局：左列 = 串口参数 / 接收选项 / 发送选项，
 * 右列 = 接收区（跨两行）+ 发送区 + 文件发送行 + 收发计数行。
 *
 * 行为要点：
 *  1. 「周期(ms)」标签实际按**秒**执行 —— 单位与标签不符，照留；
 *  2. 「暂停显示」复选框为真功能；
 *  3. 十六进制切换会对**已有文本**就地重编码，编码器在宿主侧，故走桥接。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

interface SerialForm {
  /** 串口号 */
  port: string;
  baudRate: string;
  parity: string;
  dataBits: string;
  stopBits: string;
  /** 显示接收时间 */
  rxShowTime: boolean;
  /** 暂停显示 */
  rxHex: boolean;
  /** 十六进制显示 */
  txHex: boolean;
  /** 发送完自动清空 */
  txEndClear: boolean;
  /** 自动发送 */
  autoSending: boolean;
  /** 自动发送周期（标签写作 ms，实际按秒执行） */
  autoTxTime: string;
}

/** 页面状态：宿主回推的 + 纯前端持有的 */
const state = reactive({
  /** 串口是否已打开 */
  open: false,
  /** `{PortName},{BaudRate},{Parity},{DataBits},{StopBits}`，未打开时为空串 */
  portText: "",
  ports: [] as string[],
  rxCount: 0,
  txCount: 0,
  paused: false,

  baudRates: ["9600", "19200", "38400", "57600", "115200"],
  parities: ["NONE", "ODD", "EVEN", "MARK", "SPACE"],
  dataBitsOptions: ["5", "6", "7", "8"],
  stopBitsOptions: ["1", "2"],

  form: {
    port: "",
    baudRate: "9600",
    parity: "NONE",
    dataBits: "8",
    stopBits: "1",
    rxShowTime: false,
    rxHex: false,
    txHex: false,
    txEndClear: false,
    autoSending: false,
    autoTxTime: "500",
  } as SerialForm,
});

/** 接收区文本（镜像宿主侧缓冲） */
const rxText = ref("");
/** 发送区文本 */
const txText = ref("");
/** 发送文件路径 */
const filePath = ref("");

const rxBox = ref<HTMLTextAreaElement | null>(null);

const portCount = computed(() => state.ports.length);

/**
 * 按钮文案按**串口状态**派生，不直接用宿主下发的 `payload.buttonText` ——
 * 那是宿主写死的中文（「打开串口」/「关闭串口」），直接用会在英文态下留中文。
 * （与 SocketDebug / MqttDebug 的 `serverButtonText` 同一做法）
 */
const portButtonText = computed(() =>
  state.open
    ? t("pages.serialPortDebug.closePort")
    : t("pages.serialPortDebug.openPort"),
);

/** 自动发送定时器句柄（浏览器定时器，非宿主侧 —— 发送内容住在页面里） */
let autoTimer: number | null = null;
let unsubscribers: Array<() => void> = [];

/** 统一把宿主失败（`HostCallError`，文案为「标题：正文」）展示出来 */
function showError(cause: unknown): void {
  ElMessage.error(formatHostError(cause));
}

/**
 * 把复选框"退回"到未勾选。
 *
 * ⚠️ 必须**先接受、下一帧再退回**，不能在同一 tick 里直接置 `false`：
 * Element Plus 的复选框点击时会先把结果写进**自己的内部状态**，再通过
 * `update:modelValue` 通知父层。若父层在同一个 tick 里把值原样退回（`false → false`），
 * 组件对 `props.modelValue` 的 `watch` 观察不到变化，内部状态不会复位 ——
 * 结果是**数据已退回、界面仍显示勾选**（实测踩过）。
 */
async function revertCheckbox(assign: (value: boolean) => void): Promise<void> {
  assign(true);
  await nextTick();
  assign(false);
}

/** 停止自动发送。 */
function stopAutoSend(): void {
  if (autoTimer !== null) {
    window.clearInterval(autoTimer);
    autoTimer = null;
  }
}

/** 接收区贴底 */
async function scrollRxToEnd(): Promise<void> {
  await nextTick();
  if (rxBox.value) {
    rxBox.value.scrollTop = rxBox.value.scrollHeight;
  }
}

// ---------------------------------------------------------------------------
// 宿主事件
// ---------------------------------------------------------------------------

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    unsubscribers = [
      onHostEvent<SerialStatePayload>(HostMessageNames.SerialState, (payload) => {
        if (!payload) {
          return;
        }
        state.open = payload.open;
        state.portText = payload.portText;
        state.ports = payload.ports ?? [];
        state.rxCount = payload.rxCount;
        state.txCount = payload.txCount;
        state.paused = payload.paused;
        // 注意：**不**在这里改写 `form.port` —— 否则每次计数变化都会把用户选的串口号顶掉。
        // 只在加载与关闭串口时重置选项（见 closePort）。
      }),
      onHostEvent<SerialRxPayload>(HostMessageNames.SerialRx, (payload) => {
        if (!payload) {
          return;
        }
        rxText.value = payload.append
          ? rxText.value + payload.text
          : payload.text;
        void scrollRxToEnd();
      }),
    ];

    if (!nativeBridgeAvailable) {
      return;
    }

    try {
      const options = await hostApi.serial.getOptions();
      state.ports = options.ports;
      state.baudRates = options.baudRates;
      state.parities = options.parities;
      state.dataBitsOptions = options.dataBitsOptions;
      state.stopBitsOptions = options.stopBitsOptions;

      const current = await hostApi.serial.getState();
      state.open = current.open;
      state.portText = current.portText;
      state.ports = current.ports ?? [];
      state.rxCount = current.rxCount;
      state.txCount = current.txCount;
      state.paused = current.paused;

      // 有串口就选第 0 个，否则清空
      state.form.port = state.ports[0] ?? "";
    } catch (cause) {
      showError(cause);
    }
  } finally {
    markLoaded()
  }
});

onBeforeUnmount(() => {
  stopAutoSend();
  unsubscribers.forEach((unsubscribe) => unsubscribe());
  unsubscribers = [];

  if (nativeBridgeAvailable) {
    // 面板卸载即归还句柄
    void hostApi.serial.reset().catch(() => undefined);
  }
});

/**
 * 串口已打开 → 登记为页面任务：关闭标签页前确认，并立即关闭串口归还句柄。
 */
usePageTask({
  id: "serial-port",
  label: "pages.serialPortDebug.taskOpen",
  active: computed(() => state.open),
  stop: closePort,
});

// ---------------------------------------------------------------------------
// 开关串口
// ---------------------------------------------------------------------------

async function togglePort(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.serialPortDebug.bridgeUnavailable"));
    return;
  }

  try {
    if (!state.open) {
      await hostApi.serial.open(
        state.form.port,
        state.form.baudRate,
        state.form.parity,
        state.form.dataBits,
        state.form.stopBits,
      );
      ElMessage.success(
        t("pages.serialPortDebug.opened", { p0: state.form.port }),
      );
    } else {
      await closePort();
    }
  } catch (cause) {
    showError(cause);
  }
}

/**
 * 关闭串口（幂等、静默）。
 *
 * 🔴 串口是独占资源：不关就关页面，宿主侧句柄会一直占着，
 *    下次打开同一串口会报「拒绝访问」。
 */
async function closePort(): Promise<void> {
  if (!state.open) return;
  try {
    await hostApi.serial.close();
  } catch {
    /* 已关闭 / 宿主不可用：都不阻断关闭流程 */
  }
  stopAutoSend();
  state.form.autoSending = false;
  // 关闭后刷新串口列表并把选择重置为第 0 项（没有则清空）
  state.form.port = state.ports[0] ?? "";
}

// ---------------------------------------------------------------------------
// 发送
// ---------------------------------------------------------------------------

/** 自动发送期间锁定发送区 / 周期的编辑 */
const txLocked = computed(() => state.form.autoSending);

/** 执行发送。 */
async function doSend(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.serialPortDebug.bridgeUnavailable"));
    return;
  }

  if (txText.value.length <= 0) {
    ElMessage.error(t("pages.serialPortDebug.errEmptySend"));
    return;
  }

  try {
    await hostApi.serial.send(txText.value, state.form.txHex);
    if (state.form.txEndClear) {
      txText.value = "";
    }
  } catch (cause) {
    showError(cause);
  }
}

/** 选取文件。 */
async function pickFile(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.serialPortDebug.bridgeUnavailable"));
    return;
  }

  try {
    const picked = await hostApi.file.pickOpen({
      filter: "BinFile(*.bin)|*.bin|TextFile(*.txt)|*.txt|All Files(*.*)|*.*",
    });
    if (!picked.canceled && picked.paths.length > 0) {
      filePath.value = picked.paths[0];
    }
  } catch (cause) {
    showError(cause);
  }
}

/** 发送文件。 */
async function sendFile(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.serialPortDebug.bridgeUnavailable"));
    return;
  }

  try {
    await hostApi.serial.sendFile(filePath.value);
  } catch (cause) {
    showError(cause);
  }
}

/** 保存 Rx。 */
async function saveRx(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.serialPortDebug.bridgeUnavailable"));
    return;
  }

  try {
    const picked = await hostApi.file.pickSave({
      filter: "TextFile(*.txt)|*.txt|All Files(*.*)|*.*",
    });
    if (picked.canceled || !picked.path) {
      return;
    }

    await hostApi.serial.saveRx(picked.path);
    ElMessage.success(t("pages.serialPortDebug.savedTo", { p0: picked.path }));
  } catch (cause) {
    showError(cause);
  }
}

/** 清空 Rx。 */
async function clearRx(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    await hostApi.serial.clearRx();
  } catch (cause) {
    showError(cause);
  }
}

/** 清空 Counters。 */
async function clearCounters(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    await hostApi.serial.clearCounters();
  } catch (cause) {
    showError(cause);
  }
}

// ---------------------------------------------------------------------------
// 选项
// ---------------------------------------------------------------------------

async function onRxShowTimeChange(checked: boolean): Promise<void> {
  state.form.rxShowTime = checked;

  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    await hostApi.serial.setRxShowTime(checked);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应 Rx 十六进制改变事件。 */
async function onRxHexChange(checked: boolean): Promise<void> {
  state.form.rxHex = checked;

  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    // 宿主会对**已有显示缓冲**就地重编码，并回推整体替换
    await hostApi.serial.setRxHex(checked);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应已暂停改变事件。 */
async function onPausedChange(checked: boolean): Promise<void> {
  state.paused = checked;

  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    await hostApi.serial.setPaused(checked);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应 Tx 十六进制改变事件。 */
async function onTxHexChange(checked: boolean): Promise<void> {
  if (!nativeBridgeAvailable) {
    state.form.txHex = checked;
    return;
  }

  try {
    // 把发送区已有文本就地转成十六进制 / 转回文本（依赖 .NET 编码器，故走桥接）
    const result = await hostApi.serial.convertText(txText.value, checked);
    txText.value = result.text;
    state.form.txHex = checked;
  } catch (cause) {
    // 转换失败（如非法十六进制）时回退勾选并提示
    void revertCheckbox((value) => {
      state.form.txHex = value;
    });
    showError(cause);
  }
}

/** 响应 Tx End 清空改变事件。 */
function onTxEndClearChange(checked: boolean): void {
  state.form.txEndClear = checked;
}

/** 响应自动发送改变事件。 */
function onAutoSendChange(checked: boolean): void {
  if (!checked) {
    stopAutoSend();
    state.form.autoSending = false;
    return;
  }

  // 自动发送开关：端口未打开则拒绝并回退勾选
  if (!state.open) {
    ElMessage.error(t("pages.serialPortDebug.errPortClosed"));
    // 回退勾选
    void revertCheckbox((value) => {
      state.form.autoSending = value;
    });
    return;
  }

  const seconds = Number.parseInt(state.form.autoTxTime.trim(), 10);
  if (!Number.isFinite(seconds) || seconds <= 0) {
    // 周期非法时**不回退勾选**（与"端口未打开"分支不同）
    ElMessage.error(t("pages.serialPortDebug.errBadPeriod"));
    state.form.autoSending = true;
    return;
  }

  state.form.autoSending = true;
  // 周期单位是秒（与「周期(ms)」标签不符，照留）
  autoTimer = window.setInterval(() => {
    void doSend();
  }, seconds * 1000);
}
</script>

<template>
  <div v-loading="pageLoading" class="serial-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      :title="t('pages.serialPortDebug.bridgeUnavailableTitle')"
    />

    <div class="layout">
      <!-- 左列：参数 / 接收选项 / 发送选项 -->
      <aside class="side">
        <el-card class="config" shadow="never">
          <template #header>
            <div class="card-header">
              <span>{{ t("pages.serialPortDebug.serialParams") }}</span>
              <el-button type="primary" size="small" @click="togglePort">
                {{ portButtonText }}
              </el-button>
            </div>
          </template>

          <div class="field">
            <span class="label">{{ t("pages.serialPortDebug.portName") }}</span>
            <el-select
              v-model="state.form.port"
              class="port-select"
              :disabled="state.open"
              :placeholder="t('pages.serialPortDebug.noPortPlaceholder')"
              size="small"
            >
              <el-option
                v-for="item in state.ports"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </div>

          <div class="field">
            <span class="label">{{ t("pages.serialPortDebug.baudRate") }}</span>
            <el-select
              v-model="state.form.baudRate"
              class="port-select"
              :disabled="state.open"
              size="small"
            >
              <el-option
                v-for="item in state.baudRates"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </div>

          <div class="field">
            <span class="label">{{ t("pages.serialPortDebug.parity") }}</span>
            <el-select
              v-model="state.form.parity"
              class="port-select"
              :disabled="state.open"
              size="small"
            >
              <el-option
                v-for="item in state.parities"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </div>

          <div class="field">
            <span class="label">{{ t("pages.serialPortDebug.dataBits") }}</span>
            <el-select
              v-model="state.form.dataBits"
              class="port-select"
              :disabled="state.open"
              size="small"
            >
              <el-option
                v-for="item in state.dataBitsOptions"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </div>

          <div class="field">
            <span class="label">{{ t("pages.serialPortDebug.stopBits") }}</span>
            <el-select
              v-model="state.form.stopBits"
              class="port-select"
              :disabled="state.open"
              size="small"
            >
              <el-option
                v-for="item in state.stopBitsOptions"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </div>

          <div class="status-text" :title="state.portText">
            {{
              state.portText ||
              (portCount ? "" : t("pages.serialPortDebug.noPortDetected"))
            }}
          </div>
        </el-card>

        <el-card class="config" shadow="never">
          <template #header
            ><span>{{ t("pages.serialPortDebug.receive") }}</span></template
          >
          <div class="checks">
            <el-checkbox
              :model-value="state.form.rxShowTime"
              @update:model-value="
                (v: string | number | boolean) => onRxShowTimeChange(Boolean(v))
              "
              >{{ t("pages.serialPortDebug.showRxTime") }}
            </el-checkbox>
            <el-checkbox
              :model-value="state.paused"
              @update:model-value="
                (v: string | number | boolean) => onPausedChange(Boolean(v))
              "
              >{{ t("pages.serialPortDebug.pauseDisplay") }}
            </el-checkbox>
            <el-checkbox
              :model-value="state.form.rxHex"
              @update:model-value="
                (v: string | number | boolean) => onRxHexChange(Boolean(v))
              "
              >{{ t("pages.serialPortDebug.hexDisplay") }}
            </el-checkbox>
          </div>
          <div class="row">
            <el-button size="small" :icon="DocumentChecked" @click="saveRx">{{
              t("pages.serialPortDebug.saveData")
            }}</el-button>
            <el-button size="small" :icon="Delete" @click="clearRx">{{
              t("pages.serialPortDebug.clearData")
            }}</el-button>
          </div>
        </el-card>

        <el-card class="config" shadow="never">
          <template #header
            ><span>{{ t("pages.serialPortDebug.send") }}</span></template
          >
          <div class="checks">
            <el-checkbox
              :model-value="state.form.txHex"
              @update:model-value="
                (v: string | number | boolean) => onTxHexChange(Boolean(v))
              "
              >{{ t("pages.serialPortDebug.hexSend") }}
            </el-checkbox>
            <el-checkbox
              :model-value="state.form.txEndClear"
              @update:model-value="
                (v: string | number | boolean) => onTxEndClearChange(Boolean(v))
              "
              >{{ t("pages.serialPortDebug.clearAfterSend") }}
            </el-checkbox>
            <el-checkbox
              :model-value="state.form.autoSending"
              @update:model-value="
                (v: string | number | boolean) => onAutoSendChange(Boolean(v))
              "
              >{{ t("pages.serialPortDebug.autoSend") }}
            </el-checkbox>
          </div>
          <div class="field">
            <span class="label">{{ t("pages.serialPortDebug.periodMs") }}</span>
            <el-input
              v-model="state.form.autoTxTime"
              class="period-input"
              size="small"
              :disabled="state.form.autoSending"
            />
          </div>
          <p class="tip">{{ t("pages.serialPortDebug.legacySecondsNote") }}</p>
        </el-card>
      </aside>

      <!-- 右列：接收区 + 发送区 -->
      <section class="main">
        <textarea
          ref="rxBox"
          v-model="rxText"
          class="rx-box"
          readonly
          spellcheck="false"
          :placeholder="t('pages.serialPortDebug.rxPlaceholder')"
        />

        <div class="tx-area">
          <textarea
            v-model="txText"
            class="tx-box"
            spellcheck="false"
            :placeholder="t('pages.serialPortDebug.txPlaceholder')"
            :disabled="txLocked"
          />

          <div class="tx-actions">
            <el-button type="primary" :disabled="txLocked" :icon="Promotion" @click="doSend">{{
              t("pages.serialPortDebug.manualSend")
            }}</el-button>
            <el-button type="danger" :icon="Delete" @click="txText = ''">{{
              t("pages.serialPortDebug.clearSend")
            }}</el-button>
          </div>
        </div>

        <div class="file-row">
          <el-button size="small" :icon="FolderOpened" @click="pickFile">{{
            t("pages.serialPortDebug.selectFile")
          }}</el-button>
          <el-input
            v-model="filePath"
            class="file-path"
            :placeholder="t('pages.serialPortDebug.filePathPlaceholder')"
          />
          <el-button type="primary" size="small" :icon="Promotion" @click="sendFile">{{
            t("pages.serialPortDebug.sendFile")
          }}</el-button>
        </div>

        <div class="counter-row">
          <span class="label">{{ t("pages.serialPortDebug.rxLabel") }}</span>
          <el-input
            :model-value="String(state.rxCount)"
            class="counter"
            readonly
          />
          <span class="label">{{ t("pages.serialPortDebug.txLabel") }}</span>
          <el-input
            :model-value="String(state.txCount)"
            class="counter"
            readonly
          />
          <el-button type="danger" size="small" :icon="Delete" @click="clearCounters">{{
            t("pages.serialPortDebug.clearCounter")
          }}</el-button>
        </div>
      </section>
    </div>
  </div>
</template>

<style scoped lang="scss">
.serial-page {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.bridge-warning {
  flex: none;
}

.layout {
  display: flex;
  flex: 1;
  gap: 10px;
  min-height: 0;
}

.side {
  display: flex;
  flex: none;
  flex-direction: column;
  gap: 10px;
  width: 258px;
  overflow-y: auto;
}

.config :deep(.el-card__body) {
  padding: 12px 14px;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.field {
  display: flex;
  align-items: center;
  gap: 8px;
}

.field + .field {
  margin-top: 8px;
}

.label {
  flex: none;
  width: 52px;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.port-select {
  flex: 1;
  min-width: 0;
}

.period-input {
  flex: 1;
  min-width: 0;
}

.checks {
  display: flex;
  flex-direction: column;
  gap: 2px;
  margin-bottom: 8px;
}

.row {
  display: flex;
  gap: 8px;
}

.tip {
  margin: 6px 0 0;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  line-height: 1.4;
}

.status-text {
  margin-top: 8px;
  overflow: hidden;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  white-space: nowrap;
  text-overflow: ellipsis;
}

.main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
  min-height: 0;
}

.rx-box,
.tx-box {
  box-sizing: border-box;
  width: 100%;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background: var(--el-fill-color-blank);
  color: var(--el-text-color-primary);
  font-family: Consolas, "Cascadia Mono", monospace;
  font-size: var(--yd-font-xs);
  line-height: 1.55;
  resize: none;
}

.rx-box {
  flex: 1;
  min-height: 160px;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.rx-box:focus,
.tx-box:focus {
  border-color: var(--el-color-primary);
  outline: none;
}

.tx-area {
  display: flex;
  flex: none;
  gap: 10px;
  height: 168px;
}

.tx-box {
  flex: 1;
  min-width: 0;
}

.tx-actions {
  display: flex;
  flex: none;
  flex-direction: column;
  gap: 8px;
  width: 104px;
}

.tx-actions :deep(.el-button) {
  width: 100%;
  margin-left: 0;
}

.tx-actions :deep(.el-button + .el-button) {
  margin-left: 0;
}

.file-row {
  display: flex;
  flex: none;
  align-items: center;
  gap: 8px;
}

.file-path {
  flex: 1;
  min-width: 0;
}

.counter-row {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: flex-end;
  gap: 6px;
}

.counter {
  width: 96px;
}
</style>
