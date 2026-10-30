<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from "vue";
import { useRoute } from "vue-router";
import { ElMessage } from "element-plus";
import { useI18n } from "vue-i18n";
import {
  hostApi,
  isHostAvailable,
  isDomainAvailable,
  onHostEvent,
  postToHost,
} from "@/api/host";
import {
  HostMessageNames,
  type HotkeyPressedPayload,
  type RouteSyncedPayload,
} from "@/api/messages";
import { useAppStore } from "@/stores/app";
import { formatHostError } from "@/api/bridge";
import { formatTimeOnly, formatDateTimeFull } from "@/utils/dateTime";
import type { FileEntry, GlobalHotkeyInfo } from "@/types/host";
import { CircleCheck, DocumentChecked, FolderOpened, Plus, Promotion, Refresh } from '@element-plus/icons-vue';
import { copyText } from '@/api/web'
defineOptions({ name: "bridge" });

const app = useAppStore();
const route = useRoute();
const { t } = useI18n();

const hostAvailable = ref(isHostAvailable());

/** 三个桥接域的可用状态（按域注册后可独立缺失） */
const domainStatus = computed(() => [
  { name: "shell", ok: isDomainAvailable("shell") },
  { name: "file", ok: isDomainAvailable("file") },
  { name: "native", ok: isDomainAvailable("native") },
]);

/** 统一执行：成功提示 + 失败兜底，避免每个按钮都写一遍 try/catch */
async function run<T>(
  label: string,
  action: () => Promise<T>,
): Promise<T | undefined> {
  try {
    const result = await action();
    ElMessage.success(t("pages.hostBridge.actionSucceeded", { label }));
    return result;
  } catch (error: unknown) {
    // 宿主错误走三级降级（messageKey → code 词条 → 兜底），随语言切换
    const message = formatHostError(error);
    ElMessage.error(t("pages.hostBridge.actionFailed", { label, message }));
    return undefined;
  }
}

// ---------------------------------------------------------------------------
// shell 域
// ---------------------------------------------------------------------------

const pingMessage = ref("hello from vue");
const pingReply = ref("");
const pingError = ref("");
const pinging = ref(false);
const elapsedMs = ref<number | null>(null);

/** 运行 Ping。 */
async function runPing(): Promise<void> {
  pinging.value = true;
  pingReply.value = "";
  pingError.value = "";
  elapsedMs.value = null;

  const started = performance.now();
  try {
    const result = await hostApi.shell.ping(pingMessage.value);
    pingReply.value = result.reply;
    elapsedMs.value = Math.round(performance.now() - started);
    ElMessage.success(t("pages.hostBridge.pingSucceeded"));
  } catch (error: unknown) {
    pingError.value = error instanceof Error ? error.message : String(error);
    ElMessage.error(t("pages.hostBridge.pingFailed"));
  } finally {
    pinging.value = false;
    hostAvailable.value = isHostAvailable();
  }
}

/** 刷新主机信息。 */
async function refreshHostInfo(): Promise<void> {
  await app.connectHost();
}

// ---------------------------------------------------------------------------
// native 域
// ---------------------------------------------------------------------------

const externalUrl = ref("https://www.workbuddy.cn/docs/workbuddy/Overview");
/** 剪贴板示例文本：语言切换时跟着变；用户手动改过就以用户的为准 */
const clipTextDraft = ref<string | null>(null);
const clipTextToWrite = computed({
  get: () => clipTextDraft.value ?? t("pages.hostBridge.clipboardSample"),
  set: (value: string) => {
    clipTextDraft.value = value;
  },
});
const clipTextRead = ref("");
/** 打开 External。 */
async function openExternal(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.openExternal"), () =>
    hostApi.native.openExternal(externalUrl.value),
  );
  if (result) {
    ElMessage.info(t("pages.hostBridge.browserOpened", { url: result.url }));
  }
}

/** 写入剪贴板。 */
async function writeClipboard(): Promise<void> {
  await run(t("pages.hostBridge.actions.writeClipboard"), () =>
    copyText(clipTextToWrite.value),
  );
}

/** 读取剪贴板。 */
async function readClipboard(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.readClipboard"), () =>
    hostApi.native.readClipboardText(),
  );
  if (result) {
    clipTextRead.value = result.text;
  }
}

/** 处理最小化窗口。 */
function minimizeWindow(): void {
  void run(t("pages.hostBridge.actions.minimize"), () =>
    hostApi.native.windowAction("minimize"),
  );
}

/** 切换最大化窗口。 */
function toggleMaximizeWindow(): void {
  void run(t("pages.hostBridge.actions.toggleMaximize"), () =>
    hostApi.native.windowAction("toggleMaximize"),
  );
}

/** 将隐藏转换为 Tray。 */
function hideToTray(): void {
  void run(t("pages.hostBridge.actions.hideToTray"), () =>
    hostApi.native.windowAction("hideToTray"),
  );
}

/** 在当前路由上开一个新窗口 —— 验证多窗口下每窗口的桥接是否各自独立 */
async function newWindowSameRoute(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.newWindow"), () =>
    hostApi.native.newWindow(route.path),
  );
  if (result) {
    ElMessage.info(
      t("pages.hostBridge.newWindowOpened", {
        route: result.route,
        count: result.windowCount,
      }),
    );
  }
}

// ---------------------------------------------------------------------------
// file 域
// ---------------------------------------------------------------------------

const filePath = ref("");
const fileContent = ref("");
const fileEntries = ref<FileEntry[]>([]);
const fileInfoJson = ref("");

/** 系统特殊目录：键是宿主 API 的参数名，标签走词条 */
const SPECIAL_FOLDERS = [
  { key: "desktop", labelKey: "pages.hostBridge.folders.desktop" },
  { key: "documents", labelKey: "pages.hostBridge.folders.documents" },
  { key: "downloads", labelKey: "pages.hostBridge.folders.downloads" },
  { key: "temp", labelKey: "pages.hostBridge.folders.temp" },
] as const;

/** 处理填充值特殊文件夹。 */
async function fillSpecialFolder(
  folder: (typeof SPECIAL_FOLDERS)[number],
): Promise<void> {
  const label = t("pages.hostBridge.actions.getFolder", {
    name: t(folder.labelKey),
  });
  const result = await run(label, () =>
    hostApi.file.getSpecialFolder(folder.key),
  );
  if (result) {
    filePath.value = result.path;
  }
}

/** 检查是否存在。 */
async function checkExists(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.checkPath"), () =>
    hostApi.file.exists(filePath.value),
  );
  if (result) {
    ElMessage.info(
      result.exists
        ? result.isDirectory
          ? t("pages.hostBridge.pathExistsDir")
          : t("pages.hostBridge.pathExistsFile")
        : t("pages.hostBridge.pathNotExists"),
    );
  }
}

/** 读取文本。 */
async function readText(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.readFile"), () =>
    hostApi.file.readText(filePath.value),
  );
  if (result) {
    fileContent.value = result.text;
    ElMessage.info(
      t("pages.hostBridge.readTextDone", {
        encoding: result.encoding,
        length: result.length,
      }),
    );
  }
}

/** 列出目录。 */
async function listDirectory(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.listDirectory"), () =>
    hostApi.file.list(filePath.value),
  );
  if (result) {
    fileEntries.value = result.entries;
    ElMessage.info(t("pages.hostBridge.listDone", { count: result.count }));
  }
}

/** 获取信息。 */
async function getInfo(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.readDetail"), () =>
    hostApi.file.getInfo(filePath.value),
  );
  if (result) {
    fileInfoJson.value = JSON.stringify(result, null, 2);
  }
}

/**
 * 🔴 原生对话框的 filter 用 `|` 分隔，而 `|` 是 vue-i18n 的复数分隔符 ——
 *    所以词条里拆成无竖线的多条，页面用 `join('|')` 拼回 Win32 过滤器语法。
 */
const pickOpenFilter = computed(() =>
  [
    t("pages.hostBridge.pickOpenFilterText"),
    t("pages.hostBridge.pickOpenFilterTextPattern"),
    t("pages.hostBridge.pickOpenFilterAll"),
    t("pages.hostBridge.pickOpenFilterAllPattern"),
  ].join("|"),
);

const pickSaveFilter = computed(() =>
  [
    t("pages.hostBridge.pickSaveFilterText"),
    t("pages.hostBridge.pickSaveFilterTextPattern"),
    t("pages.hostBridge.pickOpenFilterAll"),
    t("pages.hostBridge.pickOpenFilterAllPattern"),
  ].join("|"),
);

/** 选取打开。 */
async function pickOpen(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.pickFile"), () =>
    hostApi.file.pickOpen({
      title: t("pages.hostBridge.pickFileTitle"),
      filter: pickOpenFilter.value,
    }),
  );
  if (result && !result.canceled && result.paths.length > 0) {
    filePath.value = result.paths[0];
  }
}

/** 选取文件夹。 */
async function pickFolder(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.pickFolder"), () =>
    hostApi.file.pickFolder({ title: t("pages.hostBridge.pickFolderTitle") }),
  );
  if (result && !result.canceled && result.path) {
    filePath.value = result.path;
  }
}

/** 选取保存。 */
async function pickSave(): Promise<void> {
  const result = await run(t("pages.hostBridge.actions.saveAs"), () =>
    hostApi.file.pickSave({
      title: t("pages.hostBridge.pickSaveTitle"),
      fileName: "yuandl-sample.txt",
      filter: pickSaveFilter.value,
    }),
  );
  if (result && !result.canceled && result.path) {
    filePath.value = result.path;
  }
}

/** 写入文本。 */
async function writeText(): Promise<void> {
  await run(t("pages.hostBridge.actions.writeFile"), () =>
    hostApi.file.writeText(filePath.value, fileContent.value),
  );
}

/** 字节数人性化 */
function formatSize(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`;
  }
  return `${(bytes / 1024 / 1024).toFixed(2)} MB`;
}

// ---------------------------------------------------------------------------
// 全局热键（宿主侧注册 → 命中时经推送通道回传）
// ---------------------------------------------------------------------------

const hotkeys = ref<GlobalHotkeyInfo[]>([]);
const hotkeyHitCount = ref(0);
const lastHotkey = ref<HotkeyPressedPayload | null>(null);
const lastHotkeyAt = ref("");

let unsubscribeHotkey: (() => void) | null = null;

/** 读取宿主已注册的热键（只读：注册在宿主侧） */
async function loadHotkeys(): Promise<void> {
  try {
    const result = await hostApi.native.getHotkeys();
    hotkeys.value = result.hotkeys;
  } catch (error: unknown) {
    console.error(t("pages.hostBridge.hotkeyLoadFailed"), error);
  }
}

// ---------------------------------------------------------------------------
// 事件回推通道
// ---------------------------------------------------------------------------

/**
 * 同一消息名注册**两个**订阅者：用来验证通道是"广播"而非"单播"——
 * 这正是阶段 1 从方法调用式同步升级为消息通道的动机之一。
 */
const subscriberACount = ref(0);
const subscriberBCount = ref(0);
const lastEventPayload = ref("");
const lastEventAt = ref("");

let unsubscribeA: (() => void) | null = null;
let unsubscribeB: (() => void) | null = null;

/** 主动上报一次路由，触发宿主回推 `route.synced` */
function reportRoute(): void {
  const sent = postToHost(HostMessageNames.RouteChanged, { path: route.path });
  if (!sent) {
    ElMessage.warning(t("pages.hostBridge.notInHost"));
  }
}

onMounted(() => {
  hostAvailable.value = isHostAvailable();
  if (hostAvailable.value) {
    void runPing();
  }

  unsubscribeA = onHostEvent<RouteSyncedPayload>(
    HostMessageNames.RouteSynced,
    (payload) => {
      subscriberACount.value++;
      lastEventPayload.value = JSON.stringify(payload);
      lastEventAt.value = formatTimeOnly(new Date());
    },
  );

  unsubscribeB = onHostEvent<RouteSyncedPayload>(
    HostMessageNames.RouteSynced,
    () => {
      subscriberBCount.value++;
    },
  );

  // 全局热键是"只有宿主才知道"的事件 —— 只能经推送通道到达前端
  if (isDomainAvailable("native")) {
    void loadHotkeys();
  }

  unsubscribeHotkey = onHostEvent<HotkeyPressedPayload>(
    HostMessageNames.HotkeyPressed,
    (payload) => {
      hotkeyHitCount.value++;
      lastHotkey.value = payload;
      lastHotkeyAt.value = formatTimeOnly(new Date());
    },
  );
});

onUnmounted(() => {
  unsubscribeA?.();
  unsubscribeB?.();
  unsubscribeHotkey?.();
});
</script>

<template>
  <div class="bridge">
    <el-alert
      v-if="!hostAvailable"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.hostBridge.noHostTitle')"
      :description="t('pages.hostBridge.noHostDescription')"
    />

    <el-card shadow="never">
      <template #header>
        <span class="card-title">{{
          t("pages.hostBridge.domainStatusTitle")
        }}</span>
      </template>
      <div class="domain-row">
        <el-tag
          v-for="domain in domainStatus"
          :key="domain.name"
          :type="domain.ok ? 'success' : 'info'"
          effect="plain"
        >
          {{ domain.name }}
          {{
            domain.ok
              ? t("pages.hostBridge.domainRegistered")
              : t("pages.hostBridge.domainUnavailable")
          }}
        </el-tag>
      </div>
      <p class="hint">
        {{ t("pages.hostBridge.domainHintBefore")
        }}<code>AddHostObjectToScript</code
        >{{ t("pages.hostBridge.domainHintAfter") }}
      </p>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">{{ t("pages.hostBridge.pingTitle") }}</span>
      </template>

      <div class="row">
        <el-input
          v-model="pingMessage"
          :placeholder="t('pages.hostBridge.pingPlaceholder')"
          :disabled="!hostAvailable"
          @keyup.enter="runPing"
        />
        <el-button
          type="primary"
          :loading="pinging"
          :disabled="!hostAvailable"
          :icon="Promotion"
          @click="runPing"
        >
          {{ t("pages.hostBridge.pingSend") }}
        </el-button>
      </div>

      <el-descriptions v-if="pingReply" :column="1" border class="result">
        <el-descriptions-item :label="t('pages.hostBridge.pingReplyLabel')">{{
          pingReply
        }}</el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.pingElapsedLabel')"
          >{{ elapsedMs }} ms</el-descriptions-item
        >
      </el-descriptions>

      <el-alert
        v-if="pingError"
        class="result"
        type="error"
        :closable="false"
        show-icon
        :title="t('pages.hostBridge.pingCallFailedTitle')"
        :description="pingError"
      />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="card-header">
          <span class="card-title">{{
            t("pages.hostBridge.hostInfoTitle")
          }}</span>
          <el-button
            size="small"
            :disabled="!hostAvailable"
            :icon="Refresh"
            @click="refreshHostInfo"
          >
            {{ t("pages.hostBridge.refresh") }}
          </el-button>
        </div>
      </template>

      <el-descriptions v-if="app.hostInfo" :column="2" border>
        <el-descriptions-item :label="t('pages.hostBridge.labelApp')">
          {{ app.hostInfo.appName }} v{{ app.hostInfo.version }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.labelMachineName')">{{
          app.hostInfo.machineName
        }}</el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.labelOs')">{{
          app.hostInfo.osVersion
        }}</el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.labelDotnet')">
          {{ app.hostInfo.dotnetVersion }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.labelWebView2')">
          {{ app.hostInfo.webView2Version }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.labelElevated')">
          <el-tag
            :type="app.hostInfo.isElevated ? 'warning' : 'info'"
            size="small"
          >
            {{
              app.hostInfo.isElevated
                ? t("pages.hostBridge.yes")
                : t("pages.hostBridge.no")
            }}
          </el-tag>
        </el-descriptions-item>
        <el-descriptions-item label="UserDataFolder" :span="2">
          <span class="mono">{{ app.hostInfo.userDataFolder }}</span>
        </el-descriptions-item>
        <el-descriptions-item
          :label="t('pages.hostBridge.labelStartedAt')"
          :span="2"
        >
          {{ formatDateTimeFull(app.hostInfo.startedAt) || app.hostInfo.startedAt }}
        </el-descriptions-item>
      </el-descriptions>

      <el-empty
        v-else
        :description="t('pages.hostBridge.noHostInfo')"
        :image-size="80"
      />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">{{ t("pages.hostBridge.nativeTitle") }}</span>
      </template>

      <el-divider content-position="left">{{
        t("pages.hostBridge.clipboardSection")
      }}</el-divider>
      <div class="row">
        <el-input
          v-model="clipTextToWrite"
          :placeholder="t('pages.hostBridge.clipboardWritePlaceholder')"
        />
        <el-button :disabled="!hostAvailable" @click="writeClipboard">{{
          t("pages.hostBridge.clipboardWrite")
        }}</el-button>
        <el-button :disabled="!hostAvailable" @click="readClipboard">{{
          t("pages.hostBridge.clipboardRead")
        }}</el-button>
      </div>
      <el-input
        v-if="clipTextRead"
        class="result"
        type="textarea"
        :rows="2"
        readonly
        :model-value="clipTextRead"
      />

      <el-divider content-position="left">{{
        t("pages.hostBridge.browserSection")
      }}</el-divider>
      <div class="row">
        <el-input v-model="externalUrl" placeholder="https://…" />
        <el-button :disabled="!hostAvailable" :icon="FolderOpened" @click="openExternal">{{
          t("pages.hostBridge.browserOpen")
        }}</el-button>
      </div>

      <el-divider content-position="left">{{
        t("pages.hostBridge.windowSection")
      }}</el-divider>
      <div class="row">
        <el-button :disabled="!hostAvailable" @click="minimizeWindow">{{
          t("pages.hostBridge.windowMinimize")
        }}</el-button>
        <el-button :disabled="!hostAvailable" @click="toggleMaximizeWindow">{{
          t("pages.hostBridge.windowToggleMaximize")
        }}</el-button>
        <el-button :disabled="!hostAvailable" @click="hideToTray">{{
          t("pages.hostBridge.windowHideToTray")
        }}</el-button>
        <el-button :disabled="!hostAvailable" :icon="Plus" @click="newWindowSameRoute">{{
          t("pages.hostBridge.windowNewWindow")
        }}</el-button>
      </div>
      <p class="hint">
        {{ t("pages.hostBridge.trayHintBefore")
        }}<strong>{{ t("pages.hostBridge.trayHintStrong") }}</strong
        >{{ t("pages.hostBridge.trayHintAfter") }}
      </p>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">{{ t("pages.hostBridge.hotkeyTitle") }}</span>
      </template>

      <p class="hint">
        {{ t("pages.hostBridge.hotkeyHintBefore")
        }}<strong>{{ t("pages.hostBridge.hotkeyHintStrong") }}</strong
        >{{ t("pages.hostBridge.hotkeyHintMiddle")
        }}<code>{{ HostMessageNames.HotkeyPressed }}</code
        >{{ t("pages.hostBridge.hotkeyHintAfter") }}
      </p>

      <div class="hotkey-row">
        <el-tag
          v-for="item in hotkeys"
          :key="item.name"
          size="large"
          effect="dark"
        >
          {{ item.display }}
        </el-tag>
        <span v-if="!hotkeys.length" class="hint">
          {{ t("pages.hostBridge.hotkeyNone") }}
        </span>
      </div>

      <el-descriptions v-if="lastHotkey" :column="2" border class="result">
        <el-descriptions-item :label="t('pages.hostBridge.hotkeyLastHitLabel')">
          <el-tag type="success" size="small">{{ lastHotkey.display }}</el-tag>
        </el-descriptions-item>
        <el-descriptions-item
          :label="t('pages.hostBridge.hotkeyPurposeLabel')"
          >{{ lastHotkey.name }}</el-descriptions-item
        >
        <el-descriptions-item :label="t('pages.hostBridge.hotkeyCountLabel')">
          {{ t("pages.hostBridge.hotkeyHitCount", { count: hotkeyHitCount }) }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.hotkeyTimeLabel')">{{
          lastHotkeyAt
        }}</el-descriptions-item>
      </el-descriptions>

      <el-alert
        v-else
        class="result"
        type="info"
        :closable="false"
        :title="t('pages.hostBridge.hotkeyNoneTitle')"
        :description="
          t('pages.hostBridge.hotkeyTryHint', {
            keys: hotkeys[0]?.display ?? 'Ctrl + Alt + Y',
          })
        "
      />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">{{ t("pages.hostBridge.fileTitle") }}</span>
      </template>

      <div class="row">
        <el-input
          v-model="filePath"
          :placeholder="t('pages.hostBridge.filePathPlaceholder')"
        />
      </div>

      <div class="row wrap">
        <el-button
          v-for="folder in SPECIAL_FOLDERS"
          :key="folder.key"
          size="small"
          :disabled="!hostAvailable"
          @click="fillSpecialFolder(folder)"
        >
          {{ t(folder.labelKey) }}
        </el-button>
        <el-button size="small" :disabled="!hostAvailable" :icon="FolderOpened" @click="pickOpen">{{
          t("pages.hostBridge.pickOpen")
        }}</el-button>
        <el-button
          size="small"
          :disabled="!hostAvailable"
          :icon="FolderOpened"
          @click="pickFolder"
          >{{ t("pages.hostBridge.pickFolder") }}</el-button
        >
        <el-button size="small" :disabled="!hostAvailable" :icon="DocumentChecked" @click="pickSave">{{
          t("pages.hostBridge.pickSave")
        }}</el-button>
      </div>

      <div class="row wrap">
        <el-button
          size="small"
          :disabled="!hostAvailable"
          :icon="CircleCheck"
          @click="checkExists"
          >{{ t("pages.hostBridge.checkExists") }}</el-button
        >
        <el-button size="small" :disabled="!hostAvailable" @click="getInfo">{{
          t("pages.hostBridge.getInfo")
        }}</el-button>
        <el-button
          size="small"
          :disabled="!hostAvailable"
          @click="listDirectory"
          >{{ t("pages.hostBridge.listDir") }}</el-button
        >
        <el-button size="small" :disabled="!hostAvailable" @click="readText">{{
          t("pages.hostBridge.readText")
        }}</el-button>
      </div>

      <el-input
        v-model="fileContent"
        class="result"
        type="textarea"
        :rows="5"
        :placeholder="t('pages.hostBridge.contentPlaceholder')"
      />
      <div class="row">
        <el-button size="small" :disabled="!hostAvailable" @click="writeText">{{
          t("pages.hostBridge.writeFile")
        }}</el-button>
      </div>

      <el-table
        v-if="fileEntries.length"
        :data="fileEntries"
        size="small"
        class="result"
        height="260"
      >
        <el-table-column
          prop="name"
          :label="t('pages.hostBridge.colName')"
          show-overflow-tooltip
        />
        <el-table-column :label="t('pages.hostBridge.colType')" width="90">
          <template #default="{ row }">
            <el-tag
              :type="row.isDirectory ? 'warning' : 'info'"
              size="small"
              effect="plain"
            >
              {{
                row.isDirectory
                  ? t("pages.hostBridge.entryDirectory")
                  : t("pages.hostBridge.entryFile")
              }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.hostBridge.colSize')" width="110">
          <template #default="{ row }">
            {{ row.isDirectory ? "—" : formatSize(row.size) }}
          </template>
        </el-table-column>
        <el-table-column
          prop="lastWriteTime"
          :label="t('pages.hostBridge.colModified')"
          width="220"
          show-overflow-tooltip
        />
      </el-table>

      <el-input
        v-if="fileInfoJson"
        class="result"
        type="textarea"
        :rows="6"
        readonly
        :model-value="fileInfoJson"
      />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">{{ t("pages.hostBridge.eventTitle") }}</span>
      </template>

      <p class="hint">
        {{ t("pages.hostBridge.eventHintBefore")
        }}<code>{{ HostMessageNames.RouteSynced }}</code
        >{{ t("pages.hostBridge.eventHintMid")
        }}<strong>{{ t("pages.hostBridge.eventHintStrong") }}</strong
        >{{ t("pages.hostBridge.eventHintAfter") }}
      </p>

      <div class="row">
        <el-button :disabled="!hostAvailable" @click="reportRoute">{{
          t("pages.hostBridge.reportRoute")
        }}</el-button>
        <el-tag type="info" effect="plain">{{
          t("pages.hostBridge.subscriberA", { count: subscriberACount })
        }}</el-tag>
        <el-tag type="info" effect="plain">{{
          t("pages.hostBridge.subscriberB", { count: subscriberBCount })
        }}</el-tag>
      </div>

      <el-descriptions
        v-if="lastEventPayload"
        :column="1"
        border
        class="result"
      >
        <el-descriptions-item :label="t('pages.hostBridge.lastEventLabel')">
          <span class="mono">{{ lastEventPayload }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.hostBridge.lastEventAtLabel')">{{
          lastEventAt
        }}</el-descriptions-item>
      </el-descriptions>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.bridge {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.card-title {
  font-weight: 600;
}

.row {
  display: flex;
  gap: 10px;
  align-items: center;

  & + .row {
    margin-top: 10px;
  }

  .el-input {
    max-width: 480px;
  }
}

.row.wrap {
  flex-wrap: wrap;
}

.domain-row {
  display: flex;
  gap: 8px;
}

.hotkey-row {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
}

.hint {
  margin: 10px 0 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.7;
}

.result {
  margin-top: 12px;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
}
</style>

