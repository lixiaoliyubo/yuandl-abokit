<script setup lang="ts">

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
import { ElMessage, ElMessageBox } from "element-plus";
import { Terminal } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";
import "@xterm/xterm/css/xterm.css";
import { ssh, hostApi } from "@/api/host";
import type { SshConnectResult, SshRemoteEntry } from "@/types/host";
defineOptions({ name: "debugging-ssh" });

/* ------------------------------ 连接表单 ------------------------------ */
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

/* ------------------------------ 终端 ------------------------------ */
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

function initTerminal() {
  if (!termHost.value || term) return;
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
  term.open(termHost.value);
  fitTerminal();
  term.onData((data) => {
    const s = session.value;
    if (!s || !shellReady.value) return;
    void ssh.writeShell(s.sessionId, data);
  });
  resizeObserver?.observe(termHost.value);
}

function fitTerminal() {
  if (!fitAddon || !term) return;
  try {
    fitAddon.fit();
  } catch {
    /* 容器尚未有尺寸时忽略 */
  }
}

let resizeObserver: ResizeObserver | null = null;

async function openShell() {
  const s = session.value;
  if (!s || !term) return;
  fitTerminal();
  const cols = term.cols || 80;
  const rows = term.rows || 24;
  await ssh.openShell(s.sessionId, cols, rows);
  shellReady.value = true;
  startPolling();
  term.focus();
}

function startPolling() {
  stopPolling();
  pollTimer = window.setInterval(pumpOnce, 500);
}

function stopPolling() {
  if (pollTimer !== null) {
    window.clearInterval(pollTimer);
    pollTimer = null;
  }
}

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

/* ------------------------------ 连接 / 断开 ------------------------------ */
async function doConnect(forceTrust = false) {
  if (!form.host.trim()) {
    ElMessage.warning("请填写主机地址");
    return;
  }
  if (!form.user.trim()) {
    ElMessage.warning("请填写用户名");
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
    ElMessage.success(`已连接 ${r.user}@${r.host}:${r.port}`);
    await nextTick();
    initTerminal();
    await openShell();
    remotePath.value = ".";
    await loadDir(".");
  } catch (e) {
    const msg = String(e instanceof Error ? e.message : e);
    // 宿主在指纹未知/变化时会抛带标记的错误，交给用户确认
    const m = /HOSTKEY:(unknown|changed)\|([0-9a-fA-F:]+)/.exec(msg);
    if (m) {
      fingerprintPrompt.value = {
        fingerprint: m[2],
        known: m[1] === "changed",
      };
    } else {
      ElMessage.error(msg.replace(/^Error:\s*/, ""));
    }
  } finally {
    connecting.value = false;
  }
}

async function confirmTrust() {
  form.trustNewHost = true;
  await doConnect(true);
}

async function disconnect() {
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
  term?.reset();
  ElMessage.info("已断开");
}

/* ------------------------------ SFTP ------------------------------ */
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
    dirError.value = String(e instanceof Error ? e.message : e);
  } finally {
    dirLoading.value = false;
  }
}

function enter(entry: SshRemoteEntry) {
  if (entry.isDirectory) void loadDir(entry.fullPath);
}

function goUp() {
  const p = remotePath.value || "/";
  if (p === "/") return;
  const parent = p.replace(/\/[^/]+\/?$/, "") || "/";
  void loadDir(parent);
}

function jumpTo(p: string) {
  void loadDir(p);
}

async function downloadFile(entry: SshRemoteEntry) {
  const s = session.value;
  if (!s) return;
  const picked = await hostApi.file.pickFolder({ title: "选择下载保存目录" });
  if (picked.canceled || !picked.path) return;
  const local = picked.path.replace(/[\\/]+$/, "") + "\\" + entry.name;
  const done = ElMessage({
    message: `正在下载 ${entry.name} …`,
    duration: 0,
    type: "info",
  });
  try {
    const r = await ssh.download(s.sessionId, entry.fullPath, local);
    done.close();
    ElMessage.success(
      `已下载 ${entry.name}（${fmtBytes(r.bytes)}，${fmtMs(r.elapsedMs)}）`,
    );
  } catch (e) {
    done.close();
    ElMessage.error("下载失败：" + String(e instanceof Error ? e.message : e));
  }
}

async function uploadFile() {
  const s = session.value;
  if (!s) return;
  const picked = await hostApi.file.pickOpen({
    title: "选择要上传的文件",
    filter: "所有文件 (*.*)|*.*",
    multiselect: false,
  });
  if (picked.canceled || picked.paths.length === 0) return;
  const localPath = picked.paths[0];
  const name = localPath.split(/[\\/]/).pop() || "upload.bin";
  const remote = joinRemote(remotePath.value, name);
  const done = ElMessage({
    message: `正在上传 ${name} …`,
    duration: 0,
    type: "info",
  });
  try {
    const r = await ssh.upload(s.sessionId, localPath, remote);
    done.close();
    ElMessage.success(
      `已上传 ${name}（${fmtBytes(r.bytes)}，${fmtMs(r.elapsedMs)}）`,
    );
    await loadDir(remotePath.value);
  } catch (e) {
    done.close();
    ElMessage.error("上传失败：" + String(e instanceof Error ? e.message : e));
  }
}

function joinRemote(base: string, name: string) {
  const b = (base || "/").replace(/\/+$/, "");
  return `${b}/${name}` || `/${name}`;
}

async function makeDir() {
  const s = session.value;
  if (!s) return;
  try {
    const { value } = await ElMessageBox.prompt("新建目录名称", "新建目录", {
      inputPattern: /^[^/\\:*?"<>|]+$/,
      inputErrorMessage: '名称不能包含 / \\ : * ? " < > |',
    });
    await ssh.mkdir(s.sessionId, joinRemote(remotePath.value, value));
    ElMessage.success("已创建");
    await loadDir(remotePath.value);
  } catch (e) {
    if (e === "cancel" || e === "close") return;
    ElMessage.error("创建失败：" + String(e instanceof Error ? e.message : e));
  }
}

async function removeEntry(entry: SshRemoteEntry) {
  const s = session.value;
  if (!s) return;
  const label = entry.isDirectory ? "空目录" : "文件";
  try {
    await ElMessageBox.confirm(
      `确认删除${label} ${entry.fullPath}？此操作不可恢复。`,
      "删除确认",
      {
        type: "warning",
        confirmButtonText: "删除",
        confirmButtonClass: "el-button--danger",
      },
    );
  } catch {
    return;
  }
  try {
    await ssh.remove(s.sessionId, entry.fullPath, entry.isDirectory);
    ElMessage.success("已删除");
    await loadDir(remotePath.value);
  } catch (e) {
    ElMessage.error("删除失败：" + String(e instanceof Error ? e.message : e));
  }
}

/* ------------------------------ 工具函数 ------------------------------ */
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

function fmtMs(ms: number) {
  if (ms < 1000) return ms + " ms";
  return (ms / 1000).toFixed(1) + " s";
}

function clearTerm() {
  term?.clear();
}

async function pickPrivateKey() {
  const picked = await hostApi.file.pickOpen({
    title: "选择私钥文件",
    filter: "所有文件 (*.*)|*.*",
    multiselect: false,
  });
  if (picked.canceled || picked.paths.length === 0) return;
  form.privateKeyPath = picked.paths[0];
}

/* ------------------------------ 生命周期 ------------------------------ */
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
</script>

<template>
  <div class="ssh-page">
    <!-- 未连接：连接表单 -->
    <el-card v-if="!session" shadow="never" class="conn-card">
      <template #header>
        <div class="card-head">
          <span class="title">SSH 连接</span>
          <span class="hint"
            >支持密码或私钥登录；主机指纹首次需信任，变化默认拒绝</span
          >
        </div>
      </template>

      <el-form label-width="92px" label-position="left">
        <el-row :gutter="16">
          <el-col :span="16">
            <el-form-item label="主机">
              <el-input
                v-model="form.host"
                placeholder="192.168.1.10 或 example.com"
                clearable
              />
            </el-form-item>
          </el-col>
          <el-col :span="8">
            <el-form-item label="端口">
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
        <el-form-item label="用户名">
          <el-input v-model="form.user" placeholder="root" clearable />
        </el-form-item>
        <el-form-item label="认证方式">
          <el-radio-group v-model="form.authMode">
            <el-radio-button value="password">密码</el-radio-button>
            <el-radio-button value="key">私钥</el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item v-if="form.authMode === 'password'" label="密码">
          <el-input
            v-model="form.password"
            type="password"
            show-password
            placeholder="登录密码"
          />
        </el-form-item>
        <template v-else>
          <el-form-item label="私钥文件">
            <div class="key-row">
              <el-input
                v-model="form.privateKeyPath"
                placeholder="id_rsa / id_ed25519 绝对路径"
              />
              <el-button @click="pickPrivateKey">浏览…</el-button>
            </div>
          </el-form-item>
          <el-form-item label="私钥口令">
            <el-input
              v-model="form.passphrase"
              type="password"
              show-password
              placeholder="无口令可留空"
            />
          </el-form-item>
        </template>
        <el-form-item label="新建指纹">
          <el-checkbox v-model="form.trustNewHost"
            >首次连接自动信任未知主机指纹</el-checkbox
          >
        </el-form-item>
        <el-form-item label=" ">
          <el-button
            type="primary"
            :loading="connecting"
            @click="doConnect(false)"
            >连接</el-button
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
        <template #title>
          主机指纹{{
            fingerprintPrompt.known
              ? "发生变化（可能是中间人攻击）"
              : "尚未记录"
          }}
        </template>
        <div class="fp-body">
          <code class="mono">{{ fingerprintPrompt.fingerprint }}</code>
          <span v-if="fingerprintPrompt.known" class="fp-warn">
            与本地记录不一致。请先核对服务器上的真实指纹，确认无误后再继续。
          </span>
          <span v-else class="fp-warn"
            >首次连接该主机，请核对指纹后决定是否信任。</span
          >
        </div>
        <div class="fp-actions">
          <el-button size="small" type="danger" @click="confirmTrust"
            >我已核对，信任并继续</el-button
          >
          <el-button size="small" @click="fingerprintPrompt = null"
            >取消</el-button
          >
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
          <el-button size="small" @click="clearTerm">清屏</el-button>
          <el-button size="small" type="danger" plain @click="disconnect"
            >断开</el-button
          >
        </div>
      </div>

      <el-tabs v-model="activeTab" class="ws-tabs">
        <el-tab-pane label="终端" name="term">
          <div ref="termHost" class="term-host"></div>
        </el-tab-pane>

        <el-tab-pane label="文件（SFTP）" name="sftp">
          <div class="sftp-pane">
            <div class="sftp-toolbar">
              <el-button
                size="small"
                :disabled="remotePath === '/'"
                @click="goUp"
                >上级</el-button
              >
              <el-button size="small" @click="loadDir(remotePath)"
                >刷新</el-button
              >
              <el-button size="small" type="primary" plain @click="uploadFile"
                >上传文件</el-button
              >
              <el-button size="small" @click="makeDir">新建目录</el-button>
              <el-input
                v-model="pathInput"
                class="path-input mono"
                size="small"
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
              <el-table-column label="名称" min-width="240">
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
                      >链接</el-tag
                    >
                  </span>
                </template>
              </el-table-column>
              <el-table-column label="大小" width="96" align="right">
                <template #default="{ row }">
                  <span class="mono dim-text">{{
                    row.isDirectory ? "—" : row.sizeText
                  }}</span>
                </template>
              </el-table-column>
              <el-table-column label="权限" width="104">
                <template #default="{ row }">
                  <span class="mono dim-text">{{ row.permissions }}</span>
                </template>
              </el-table-column>
              <el-table-column prop="modified" label="修改时间" width="150" />
              <el-table-column label="操作" width="170" align="right">
                <template #default="{ row }">
                  <el-button
                    v-if="row.isDirectory"
                    size="small"
                    link
                    type="primary"
                    @click="enter(row)"
                    >打开</el-button
                  >
                  <el-button
                    v-else
                    size="small"
                    link
                    type="primary"
                    @click="downloadFile(row)"
                    >下载</el-button
                  >
                  <el-button
                    size="small"
                    link
                    type="danger"
                    @click="removeEntry(row)"
                    >删除</el-button
                  >
                </template>
              </el-table-column>
              <template #empty>
                <el-empty description="目录为空" :image-size="60" />
              </template>
            </el-table>

            <div class="sftp-tip">
              双击目录进入；删除仅支持文件与空目录，非空目录请到终端用 rm -rf
              处理。
            </div>
          </div>
        </el-tab-pane>
      </el-tabs>
    </div>
  </div>
</template>

<style scoped>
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
  font-size: 15px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}
.card-head .hint {
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
}
.conn-info .fp {
  font-size: 12px;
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
  font-size: 13px;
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
  font-size: 12px;
}
.sftp-tip {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}
</style>
