<!--
  工具：SSH/SFTP 客户端（菜单：网络与调试）
  路由：/debugging/ssh
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、@/api/bridge
-->

﻿<script setup lang="ts">
/**
 * SSH / SFTP 客户端
 * - 终端：SSH.NET ShellStream + xterm.js，500ms 轮询宿主拉取增量输出
 * - 文件：SFTP 浏览/上传/下载/新建目录/删除（惰性打开独立 sftp 通道）
 * - 主机指纹：首次未知需显式信任；指纹变化默认拒绝（防中间人）
 */
import {
  ref,
  reactive,
  computed,
  onMounted,
  onBeforeUnmount,
  nextTick,
  watch,
} from "vue";

import { Connection, Delete, Download, FolderOpened, Refresh, Upload } from "@element-plus/icons-vue";
import { Terminal } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";
import "@xterm/xterm/css/xterm.css";
import { ssh, hostApi } from "@/api/host";
import { HostCallError, formatHostError } from "@/api/bridge";
import RowActionMenu from "@/components/RowActionMenu.vue";
import { usePageTask } from "@/composables/usePageTask";
import type { SshConnectResult, SshRemoteEntry } from "@/types/host";
defineOptions({ name: "debugging-ssh" });

const { t } = useI18n();

/* 连接表单 */
const form = reactive({
  host: "",
  port: 22,
  user: "root",
  authMode: "password" as "password" | "key",
  password: "",
  privateKeyPath: "",
  passphrase: "",
  trustNewHost: true,
});

const connecting = ref(false);
const session = ref<SshConnectResult | null>(null);
const fingerprintPrompt = ref<{ fingerprint: string; known: boolean } | null>(
  null,
);
const activeTab = ref<"term" | "sftp">("term");

const fingerprintTitle = computed(() =>
  fingerprintPrompt.value?.known
    ? t("pages.ssh.fingerprintTitleChanged")
    : t("pages.ssh.fingerprintTitleUnknown"),
);

/* 终端 */
const termHost = ref<HTMLDivElement | null>(null);
let term: Terminal | null = null;
let fitAddon: FitAddon | null = null;
let pollTimer: number | null = null;
let polling = false;
const shellReady = ref(false);
const termTheme = {
  background: "#1e1e1e",
  foreground: "#d4d4d4",
  cursor: "#d4d4d4",
  selectionBackground: "#264f78",
  black: "#000000",
  red: "#cd3131",
  green: "#0dbc79",
  yellow: "#e5e510",
  blue: "#2472c8",
  magenta: "#bc3fbc",
  cyan: "#11a8cd",
  white: "#e5e5e5",
  brightBlack: "#666666",
  brightRed: "#f14c4c",
  brightGreen: "#23d18b",
  brightYellow: "#f5f543",
  brightBlue: "#3b8eea",
  brightMagenta: "#d670d6",
  brightCyan: "#29b8db",
  brightWhite: "#e5e5e5",
};

/**
 * 初始化 Terminal。
 * 容器在「未连接 / 已连接」之间是 v-if 切换的，断开重连会换一个新 div，
 * 所以这里以「当前容器是否就是 terminal 已挂载的父节点」为准：
 * 相同则复用（重复调用不重建），不同则销毁旧的重新挂载。
 */
function initTerminal() {
  const host = termHost.value;
  if (!host) return;
  if (term && term.element?.parentElement === host) return;
  if (term) {
    term.dispose();
    term = null;
    fitAddon = null;
  }
  initTerminalCore(host);
}

/** 在指定容器上创建 Terminal 并绑定输入。 */
function initTerminalCore(host: HTMLDivElement) {
  term = new Terminal({
    fontFamily: "Cascadia Mono, Consolas, Menlo, monospace",
    fontSize: 13,
    lineHeight: 1.25,
    cursorBlink: true,
    scrollback: 5000,
    convertEol: false,
    theme: termTheme,
  });
  fitAddon = new FitAddon();
  term.loadAddon(fitAddon);
  term.open(host);
  fitTerminal();
  term.onData((data) => {
    const s = session.value;
    if (!s || !shellReady.value) return;
    void ssh.writeShell(s.sessionId, data);
  });
  resizeObserver?.observe(host);
}

/** 适配 Terminal。 */
function fitTerminal() {
  if (!fitAddon || !term) return;
  try {
    fitAddon.fit();
  } catch {
    /* 容器尚未有尺寸时忽略 */
  }
}

let resizeObserver: ResizeObserver | null = null;

/** 打开 Shell。 */
async function openShell() {
  const s = session.value;
  if (!s || !term) return;
  fitTerminal();
  const cols = term.cols || 80;
  const rows = term.rows || 24;
  await ssh.openShell(s.sessionId, cols, rows);
  shellReady.value = true;
  startPolling();
  // 立刻拉一次，别让用户对着空屏等 500ms 才看到提示符
  void pumpOnce();
  term.focus();
}

/** 启动轮询。 */
function startPolling() {
  stopPolling();
  pollTimer = window.setInterval(pumpOnce, 500);
}

/** 停止轮询。 */
function stopPolling() {
  if (pollTimer !== null) {
    window.clearInterval(pollTimer);
    pollTimer = null;
  }
}

/** 推送 Once。 */
async function pumpOnce() {
  const s = session.value;
  if (!s || polling || !term) return;
  polling = true;
  try {
    const r = await ssh.readShell(s.sessionId);
    if (r.data) term.write(r.data);
  } catch {
    // 连接已断开：停止轮询，避免刷屏报错
    stopPolling();
    shellReady.value = false;
  } finally {
    polling = false;
  }
}

/* 连接 / 断开 */
async function doConnect(forceTrust = false) {
  if (!form.host.trim()) {
    ElMessage.warning(t("pages.ssh.msg.hostRequired"));
    return;
  }
  if (!form.user.trim()) {
    ElMessage.warning(t("pages.ssh.msg.userRequired"));
    return;
  }
  connecting.value = true;
  fingerprintPrompt.value = null;
  try {
    const r = await ssh.connect({
      host: form.host.trim(),
      port: Number(form.port) || 22,
      user: form.user.trim(),
      password: form.authMode === "password" ? form.password : "",
      privateKeyPath: form.authMode === "key" ? form.privateKeyPath : "",
      passphrase: form.authMode === "key" ? form.passphrase : "",
      trustNewHost: form.trustNewHost,
      forceTrust,
    });
    session.value = r;
    ElMessage.success(
      t("pages.ssh.msg.connected", {
        user: r.user,
        host: r.host,
        port: r.port,
      }),
    );
    await nextTick();
    initTerminal();
    await openShell();
    remotePath.value = ".";
    await loadDir(".");
  } catch (e) {
    // 宿主在指纹未知/变化时回稳定错误码 + `fingerprint` 参数，交给用户确认
    if (
      e instanceof HostCallError &&
      (e.code === "SshHostKeyUnknown" || e.code === "SshHostKeyChanged")
    ) {
      fingerprintPrompt.value = {
        fingerprint: String(e.messageParams?.fingerprint ?? ""),
        known: e.code === "SshHostKeyChanged",
      };
    } else {
      ElMessage.error(formatHostError(e));
    }
  } finally {
    connecting.value = false;
  }
}

/** 确认 Trust。 */
async function confirmTrust() {
  form.trustNewHost = true;
  await doConnect(true);
}

/**
 * 断开连接。
 * @param silent 关闭标签页时的静默断开（不再提示「已断开」）
 */
async function disconnect(silent = false) {
  const s = session.value;
  if (!s) return;
  stopPolling();
  shellReady.value = false;
  try {
    await ssh.disconnect(s.sessionId);
  } catch {
    /* 已断开 */
  }
  session.value = null;
  entries.value = [];
  remotePath.value = "";
  // 容器随 v-if 一起销毁，xterm 也一并释放；重连时 initTerminal 会在新节点上重建
  term?.dispose();
  term = null;
  fitAddon = null;
  if (!silent) ElMessage.info(t("pages.ssh.msg.disconnected"));
}

/* SFTP */
const remotePath = ref("");
const pathInput = ref("");
const entries = ref<SshRemoteEntry[]>([]);
const dirLoading = ref(false);
const dirError = ref("");

const pathSegments = computed(() => {
  const p = remotePath.value || "/";
  if (p === "/") return [{ label: "/", path: "/" }];
  const parts = p.split("/").filter(Boolean);
  const out = [{ label: "/", path: "/" }];
  let acc = "";
  for (const part of parts) {
    acc += "/" + part;
    out.push({ label: part, path: acc });
  }
  return out;
});

const sortedEntries = computed(() =>
  [...entries.value].sort((a, b) => {
    if (a.isDirectory !== b.isDirectory) return a.isDirectory ? -1 : 1;
    return a.name.localeCompare(b.name);
  }),
);

/** 加载目录。 */
async function loadDir(p: string) {
  const s = session.value;
  if (!s) return;
  dirLoading.value = true;
  dirError.value = "";
  try {
    const r = await ssh.list(s.sessionId, p);
    remotePath.value = r.path;
    pathInput.value = r.path;
    entries.value = r.entries;
  } catch (e) {
    dirError.value = formatHostError(e);
  } finally {
    dirLoading.value = false;
  }
}

/** 处理回车。 */
function enter(entry: SshRemoteEntry) {
  if (entry.isDirectory) void loadDir(entry.fullPath);
}

/**
 * 操作列下拉的命令分发。
 *
 * 🔴 下拉项的命令是字符串（`el-dropdown` 原生行为），这里统一转回页面内的动作函数。
 */
function onRowCommand(command: string, entry: SshRemoteEntry): void {
  if (command === "open") {
    enter(entry);
  } else if (command === "download") {
    void downloadFile(entry);
  } else if (command === "delete") {
    void removeEntry(entry);
  }
}

/** 返回上一级目录。 */
function goUp() {
  const p = remotePath.value || "/";
  if (p === "/") return;
  const parent = p.replace(/\/[^/]+\/?$/, "") || "/";
  void loadDir(parent);
}

/** 处理跳转。 */
function jumpTo(p: string) {
  void loadDir(p);
}

/** 下载文件。 */
async function downloadFile(entry: SshRemoteEntry) {
  const s = session.value;
  if (!s) return;
  const picked = await hostApi.file.pickFolder({
    title: t("pages.ssh.dialog.pickDownloadDir"),
  });
  if (picked.canceled || !picked.path) return;
  const local = picked.path.replace(/[\\/]+$/, "") + "\\" + entry.name;
  const done = ElMessage({
    message: t("pages.ssh.msg.downloading", { name: entry.name }),
    duration: 0,
    type: "info",
  });
  try {
    const r = await ssh.download(s.sessionId, entry.fullPath, local);
    done.close();
    ElMessage.success(
      t("pages.ssh.msg.downloaded", {
        name: entry.name,
        size: fmtBytes(r.bytes),
        elapsed: fmtMs(r.elapsedMs),
      }),
    );
  } catch (e) {
    done.close();
    ElMessage.error(
      t("pages.ssh.msg.downloadFailed", {
        msg: formatHostError(e),
      }),
    );
  }
}

/** 上传文件。 */
async function uploadFile() {
  const s = session.value;
  if (!s) return;
  const picked = await hostApi.file.pickOpen({
    title: t("pages.ssh.dialog.pickUploadFile"),
    filter: [
      t("pages.ssh.filter.allDesc"),
      t("pages.ssh.filter.allPattern"),
    ].join("|"),
    multiselect: false,
  });
  if (picked.canceled || picked.paths.length === 0) return;
  const localPath = picked.paths[0];
  const name = localPath.split(/[\\/]/).pop() || "upload.bin";
  const remote = joinRemote(remotePath.value, name);
  const done = ElMessage({
    message: t("pages.ssh.msg.uploading", { name }),
    duration: 0,
    type: "info",
  });
  try {
    const r = await ssh.upload(s.sessionId, localPath, remote);
    done.close();
    ElMessage.success(
      t("pages.ssh.msg.uploaded", {
        name,
        size: fmtBytes(r.bytes),
        elapsed: fmtMs(r.elapsedMs),
      }),
    );
    await loadDir(remotePath.value);
  } catch (e) {
    done.close();
    ElMessage.error(
      t("pages.ssh.msg.uploadFailed", {
        msg: formatHostError(e),
      }),
    );
  }
}

/** 拼接 Remote。 */
function joinRemote(base: string, name: string) {
  const b = (base || "/").replace(/\/+$/, "");
  return `${b}/${name}` || `/${name}`;
}

/** 构造目录。 */
async function makeDir() {
  const s = session.value;
  if (!s) return;
  try {
    const { value } = await ElMessageBox.prompt(
      t("pages.ssh.msg.mkdirPrompt"),
      t("pages.ssh.msg.mkdirTitle"),
      {
        inputPattern: /^[^/\\:*?"<>|]+$/,
        inputErrorMessage: t("pages.ssh.msg.mkdirInvalidName"),
      },
    );
    await ssh.mkdir(s.sessionId, joinRemote(remotePath.value, value));
    ElMessage.success(t("pages.ssh.msg.created"));
    await loadDir(remotePath.value);
  } catch (e) {
    if (e === "cancel" || e === "close") return;
    ElMessage.error(
      t("pages.ssh.msg.createFailed", {
        msg: formatHostError(e),
      }),
    );
  }
}

/** 移除条目。 */
async function removeEntry(entry: SshRemoteEntry) {
  const s = session.value;
  if (!s) return;
  const label = entry.isDirectory
    ? t("pages.ssh.msg.deleteLabelDir")
    : t("pages.ssh.msg.deleteLabelFile");
  try {
    await ElMessageBox.confirm(
      t("pages.ssh.msg.deleteConfirm", { label, path: entry.fullPath }),
      t("pages.ssh.msg.deleteConfirmTitle"),
      {
        type: "warning",
        confirmButtonText: t("pages.ssh.btnDelete"),
        confirmButtonClass: "el-button--danger",
      },
    );
  } catch {
    return;
  }
  try {
    await ssh.remove(s.sessionId, entry.fullPath, entry.isDirectory);
    ElMessage.success(t("pages.ssh.msg.deleted"));
    await loadDir(remotePath.value);
  } catch (e) {
    ElMessage.error(
      t("pages.ssh.msg.deleteFailed", {
        msg: formatHostError(e),
      }),
    );
  }
}

/* 工具函数 */
function fmtBytes(n: number) {
  if (n < 1024) return n + " B";
  const units = ["KB", "MB", "GB", "TB"];
  let v = n / 1024;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return v.toFixed(v >= 100 ? 0 : 1) + " " + units[i];
}

/** 返回格式化 Ms。 */
function fmtMs(ms: number) {
  if (ms < 1000) return ms + " ms";
  return (ms / 1000).toFixed(1) + " s";
}

/** 清空术语。 */
function clearTerm() {
  term?.clear();
}

/** 选取 Private 键。 */
async function pickPrivateKey() {
  const picked = await hostApi.file.pickOpen({
    title: t("pages.ssh.dialog.pickPrivateKey"),
    filter: [
      t("pages.ssh.filter.allDesc"),
      t("pages.ssh.filter.allPattern"),
    ].join("|"),
    multiselect: false,
  });
  if (picked.canceled || picked.paths.length === 0) return;
  form.privateKeyPath = picked.paths[0];
}

/* 生命周期 */
onMounted(() => {
  if (typeof ResizeObserver !== "undefined") {
    resizeObserver = new ResizeObserver(() => fitTerminal());
  }
});

watch(session, async (s) => {
  if (!s) return;
  await nextTick();
  initTerminal();
  fitTerminal();
});

// 从 SFTP 切回终端时容器尺寸才可用，重新 fit 并把焦点交还 xterm（否则键盘输入无效）
watch(activeTab, async (tab) => {
  if (tab !== "term") return;
  await nextTick();
  initTerminal();
  fitTerminal();
  term?.focus();
});

onBeforeUnmount(async () => {
  stopPolling();
  resizeObserver?.disconnect();
  resizeObserver = null;
  term?.dispose();
  term = null;
  try {
    await ssh.disconnectAll();
  } catch {
    /* ignore */
  }
});

/**
 * 会话已建立 → 登记为页面任务：关闭标签页前确认，并立即断开 SSH 通道
 * （宿主侧持有一条长连接 + 轮询定时器，不释放会一直占着远端会话）。
 */
usePageTask({
  id: "ssh-session",
  label: "pages.ssh.taskConnected",
  active: computed(() => session.value !== null),
  stop: () => disconnect(true),
});
</script>

<template>
  <div class="ssh-page">
    <!-- 未连接：连接表单 -->
    <el-card v-if="!session" shadow="never" class="conn-card">
      <template #header>
        <div class="card-head">
          
          <span class="hint">{{ t("pages.ssh.titleHint") }}</span>
        </div>
      </template>

      <el-form label-width="92px" label-position="left">
        <el-row :gutter="16">
          <el-col :span="16">
            <el-form-item :label="t('pages.ssh.labelHost')">
              <el-input
                v-model="form.host"
                :placeholder="t('pages.ssh.placeholderHost')"
                clearable
              />
            </el-form-item>
          </el-col>
          <el-col :span="8">
            <el-form-item :label="t('pages.ssh.labelPort')">
              <el-input-number
                v-model="form.port"
                :min="1"
                :max="65535"
                controls-position="right"
                style="width: 100%"
              />
            </el-form-item>
          </el-col>
        </el-row>
        <el-form-item :label="t('pages.ssh.labelUser')">
          <el-input
            v-model="form.user"
            :placeholder="t('pages.ssh.placeholderUser')"
            clearable
          />
        </el-form-item>
        <el-form-item :label="t('pages.ssh.labelAuthMode')">
          <el-radio-group v-model="form.authMode">
            <el-radio-button value="password">{{
              t("pages.ssh.authPassword")
            }}</el-radio-button>
            <el-radio-button value="key">{{
              t("pages.ssh.authKey")
            }}</el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item
          v-if="form.authMode === 'password'"
          :label="t('pages.ssh.authPassword')"
        >
          <el-input
            v-model="form.password"
            type="password"
            show-password
            :placeholder="t('pages.ssh.placeholderPassword')"
          />
        </el-form-item>
        <template v-else>
          <el-form-item :label="t('pages.ssh.labelPrivateKey')">
            <div class="key-row">
              <el-input
                v-model="form.privateKeyPath"
                :placeholder="t('pages.ssh.placeholderPrivateKey')"
              />
              <el-button :icon="FolderOpened" @click="pickPrivateKey">{{
                t("pages.ssh.btnBrowse")
              }}</el-button>
            </div>
          </el-form-item>
          <el-form-item :label="t('pages.ssh.labelPassphrase')">
            <el-input
              v-model="form.passphrase"
              type="password"
              show-password
              :placeholder="t('pages.ssh.placeholderPassphrase')"
            />
          </el-form-item>
        </template>
        <el-form-item :label="t('pages.ssh.labelTrustNewHost')">
          <el-checkbox v-model="form.trustNewHost">{{
            t("pages.ssh.optTrustNewHost")
          }}</el-checkbox>
        </el-form-item>
        <el-form-item label=" ">
          <el-button
            type="primary"
            :loading="connecting"
            :icon="Connection"
            @click="doConnect(false)"
            >{{ t("pages.ssh.btnConnect") }}</el-button
          >
        </el-form-item>
      </el-form>

      <el-alert
        v-if="fingerprintPrompt"
        type="warning"
        :closable="false"
        show-icon
        class="fp-alert"
      >
        <template #title>{{ fingerprintTitle }}</template>
        <div class="fp-body">
          <code class="mono">{{ fingerprintPrompt.fingerprint }}</code>
          <span v-if="fingerprintPrompt.known" class="fp-warn">{{
            t("pages.ssh.fingerprintBodyChanged")
          }}</span>
          <span v-else class="fp-warn">{{
            t("pages.ssh.fingerprintBodyUnknown")
          }}</span>
        </div>
        <div class="fp-actions">
          <el-button size="small" type="danger" @click="confirmTrust">{{
            t("pages.ssh.btnTrustAndContinue")
          }}</el-button>
          <el-button size="small" @click="fingerprintPrompt = null">{{
            t("pages.ssh.btnCancel")
          }}</el-button>
        </div>
      </el-alert>
    </el-card>

    <!-- 已连接：终端 + SFTP -->
    <div v-else class="workspace">
      <div class="status-bar">
        <div class="conn-info">
          <el-tag type="success" size="small" effect="dark"
            >{{ session.user }}@{{ session.host }}:{{ session.port }}</el-tag
          >
          <span class="ver mono">{{ session.serverVersion }}</span>
          <span class="fp mono" :title="session.fingerprint"
            >SHA256 {{ session.fingerprint }}</span
          >
        </div>
        <div class="actions">
          <el-button size="small" :icon="Delete" @click="clearTerm">{{
            t("pages.ssh.btnClear")
          }}</el-button>
          <el-button size="small" type="danger" plain :icon="Connection" @click="disconnect">{{
            t("pages.ssh.btnDisconnect")
          }}</el-button>
        </div>
      </div>

      <el-tabs v-model="activeTab" class="ws-tabs">
        <el-tab-pane :label="t('pages.ssh.tabTerm')" name="term">
          <div ref="termHost" class="term-host"></div>
        </el-tab-pane>

        <el-tab-pane :label="t('pages.ssh.tabSftp')" name="sftp">
          <div class="sftp-pane">
            <div class="sftp-toolbar">
              <el-button
                size="small"
                :disabled="remotePath === '/'"
                @click="goUp"
                >{{ t("pages.ssh.btnUp") }}</el-button
              >
              <el-button size="small" :icon="Refresh" @click="loadDir(remotePath)">{{
                t("pages.ssh.btnRefresh")
              }}</el-button>
              <el-button
                size="small"
                type="primary"
                plain
                :icon="Upload"
                @click="uploadFile"
                >{{ t("pages.ssh.btnUpload") }}</el-button
              >
              <el-button size="small" @click="makeDir">{{
                t("pages.ssh.btnMkdir")
              }}</el-button>
              <el-input
                v-model="pathInput"
                class="path-input mono"
                placeholder="/path/to/dir"
                @keyup.enter="jumpTo(pathInput)"
              />
            </div>

            <el-breadcrumb separator="/" class="crumbs">
              <el-breadcrumb-item v-for="seg in pathSegments" :key="seg.path">
                <a class="crumb-link" @click="jumpTo(seg.path)">{{
                  seg.label
                }}</a>
              </el-breadcrumb-item>
            </el-breadcrumb>

            <el-alert
              v-if="dirError"
              type="error"
              :title="dirError"
              :closable="false"
              show-icon
              class="dir-err"
            />

            <el-table
              v-loading="dirLoading"
              :data="sortedEntries"
              size="small"
              height="100%"
              class="entry-table entry-table--fill"
              @row-dblclick="enter"
            >
              <el-table-column :label="t('pages.ssh.colName')" min-width="240">
                <template #default="{ row }">
                  <span class="entry-name" :class="{ dir: row.isDirectory }">
                    <el-icon class="entry-icon">
                      <Folder v-if="row.isDirectory" />
                      <Document v-else />
                    </el-icon>
                    {{ row.name }}
                    <el-tag
                      v-if="row.isSymlink"
                      size="small"
                      effect="plain"
                      class="link-tag"
                      >{{ t("pages.ssh.tagSymlink") }}</el-tag
                    >
                  </span>
                </template>
              </el-table-column>
              <el-table-column
                :label="t('pages.ssh.colSize')"
                width="96"
                align="right"
              >
                <template #default="{ row }">
                  <span class="mono dim-text">{{
                    row.isDirectory ? "—" : row.sizeText
                  }}</span>
                </template>
              </el-table-column>
              <el-table-column
                :label="t('pages.ssh.colPermissions')"
                width="104"
              >
                <template #default="{ row }">
                  <span class="mono dim-text">{{ row.permissions }}</span>
                </template>
              </el-table-column>
              <el-table-column
                prop="modified"
                :label="t('pages.ssh.colModified')"
                width="150"
              />
              <el-table-column
                :label="t('pages.ssh.colActions')"
                width="110"
                align="center"
                fixed="right"
              >
                <template #default="{ row }">
                  <RowActionMenu
                    :items="[
                      row.isDirectory
                        ? { command: 'open', label: t('pages.ssh.btnOpen'), icon: FolderOpened }
                        : { command: 'download', label: t('pages.ssh.btnDownload'), icon: Download },
                      { command: 'delete', label: t('pages.ssh.btnDelete'), icon: Delete, danger: true, divided: true },
                    ]"
                    @command="(c: string) => onRowCommand(c, row)"
                  />
                </template>
              </el-table-column>
              <template #empty>
                <el-empty
                  :description="t('pages.ssh.emptyDir')"
                  :image-size="60"
                />
              </template>
            </el-table>

            <div class="sftp-tip">{{ t("pages.ssh.sftpTip") }}</div>
          </div>
        </el-tab-pane>
      </el-tabs>
    </div>
  </div>
</template>

<style scoped lang="scss">
.ssh-page {
  height: 100%;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
}
.card-head {
  display: flex;
  align-items: baseline;
  gap: 12px;
}
.card-head .title {
  font-size: var(--ydl-font-base);
  font-weight: 600;
  color: var(--el-text-color-primary);
}
.card-head .hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}
.conn-card {
  /*
   * 🔴 自适应而不是写死 720：用户反馈「conn-card 大小没有自定义窗口，不自适应」。
   *
   * 原来只有 `max-width: 720px`：窗口拉窄到 720 以下时，卡片里 `label-width: 92px`
   * 的左标签 + 输入框被硬挤，主机/端口两栏（16/8）在 600px 左右就开始堆叠错位；
   * 窗口拉宽到 1600 时卡片又只有 720，两侧大片空白，跟终端页铺满的视觉不统一。
   *
   * 改成「随窗口流式 + 上下限夹住」：
   *   - width:100% 让它在窄窗口里跟着缩（不再溢出）；
   *   - max-width 放宽到 1040，宽屏下表单不会一条直线拉到读不下去；
   *   - clamp 上下留 12px 边距（小窗口贴边时不至于顶到边框）。
   */
  width: 100%;
  max-width: 1040px;
  box-sizing: border-box;

  :deep(.el-form-item) {
    margin-bottom: 16px;
  }
}

/* 窗口很窄时（< 620px）左标签缩到 70px，否则输入框只剩几十像素 */
@media (max-width: 620px) {
  .conn-card :deep(.el-form-item__label) {
    width: 70px !important;
  }
}
.key-row {
  display: flex;
  gap: 8px;
  width: 100%;
}
.fp-alert {
  margin-top: 8px;
}
.fp-body {
  margin-top: 6px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.fp-warn {
  font-size: var(--ydl-font-xs);
  color: var(--el-color-warning);
}
.fp-actions {
  margin-top: 10px;
  display: flex;
  gap: 8px;
}
.mono {
  font-family: "Cascadia Mono", Consolas, Menlo, monospace;
}

.workspace {
  height: 100%;
  display: flex;
  flex-direction: column;
  min-height: 0;
}
.status-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 8px 12px;
  background: var(--el-fill-color-light);
  border-radius: 6px;
  margin-bottom: 8px;
  gap: 12px;
}
.conn-info {
  display: flex;
  align-items: center;
  gap: 12px;
  min-width: 0;
}
.conn-info .ver {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}
.conn-info .fp {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.ws-tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}
.ws-tabs :deep(.el-tabs__content) {
  flex: 1;
  min-height: 0;
}
.ws-tabs :deep(.el-tab-pane) {
  height: 100%;
}
.term-host {
  /*
   * 🔴 自适应铺满：原来 height: calc(100vh - 200px) 是写死的估算，
   *    窗口高度变化（小窗/大屏/标签头高度变化）时要么留白要么溢出。
   *    改成 flex 撑满：父级 .ssh-page / .workspace / .ws-tabs 都是纵向 flex 链，
   *    终端块 flex:1 + min-height:0 即可精确填满剩余空间。
   */
  flex: 1;
  min-height: 240px;
  background: #1e1e1e;
  border-radius: 6px;
  padding: 8px;
  box-sizing: border-box;
  overflow: hidden;
}
.term-host :deep(.xterm) {
  height: 100%;
}

.sftp-pane {
  /* 自适应铺满：与终端 Tab 相同的 flex 链，内部文件表撑满剩余高度 */
  display: flex;
  flex-direction: column;
  gap: 8px;
  height: 100%;
  min-height: 0;
}
.sftp-toolbar {
  display: flex;
  gap: 8px;
  align-items: center;
}
.path-input {
  flex: 1;
  max-width: 420px;
}
/* 文件表撑满 SFTP 面板剩余高度（不再写死 100vh 估算） */
.entry-table--fill {
  flex: 1;
  min-height: 0;
}
.crumbs {
  font-size: var(--ydl-font-xs);
}
.crumb-link {
  cursor: pointer;
  color: var(--el-color-primary);
}
.dir-err {
  margin-bottom: 4px;
}
.entry-name {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}
.entry-name.dir {
  color: var(--el-color-primary);
  font-weight: 500;
}
.entry-icon {
  color: var(--el-text-color-secondary);
}
.entry-name.dir .entry-icon {
  color: var(--el-color-warning);
}
.link-tag {
  margin-left: 4px;
}
.dim-text {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}
.sftp-tip {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}
</style>

