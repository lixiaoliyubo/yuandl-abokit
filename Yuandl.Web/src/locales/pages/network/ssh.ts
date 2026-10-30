/**
 * ssh 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 表单 / 表格 / 提示的界面文案在本文件；
 * - 文件对话框的 filter 拆成「描述 / 通配符」两条 —— 原生 filter 用 `|`
 *   分隔，而 `|` 又是 vue-i18n 的复数分隔符，只能拆开存、页面再拼回去；
 * - 主机地址、路径、权限串、指纹、终端输出是**数据**，不翻译。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  title: "SSH 连接",
  titleHint: "支持密码或私钥登录；主机指纹首次需信任，变化默认拒绝",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskConnected: "SSH 会话",
  labelHost: "主机",
  placeholderHost: "192.168.1.10 或 example.com",
  labelPort: "端口",
  labelUser: "用户名",
  placeholderUser: "root",
  labelAuthMode: "认证方式",
  authPassword: "密码",
  authKey: "私钥",
  placeholderPassword: "登录密码",
  labelPrivateKey: "私钥文件",
  placeholderPrivateKey: "id_rsa / id_ed25519 绝对路径",
  btnBrowse: "浏览…",
  labelPassphrase: "私钥口令",
  placeholderPassphrase: "无口令可留空",
  labelTrustNewHost: "新建指纹",
  optTrustNewHost: "首次连接自动信任未知主机指纹",
  btnConnect: "连接",
  fingerprintTitleChanged: "主机指纹发生变化（可能是中间人攻击）",
  fingerprintTitleUnknown: "主机指纹尚未记录",
  fingerprintBodyChanged:
    "与本地记录不一致。请先核对服务器上的真实指纹，确认无误后再继续。",
  fingerprintBodyUnknown: "首次连接该主机，请核对指纹后决定是否信任。",
  btnTrustAndContinue: "我已核对，信任并继续",
  btnCancel: "取消",
  btnClear: "清屏",
  btnDisconnect: "断开",
  tabTerm: "终端",
  tabSftp: "文件（SFTP）",
  btnUp: "上级",
  btnRefresh: "刷新",
  btnUpload: "上传文件",
  btnMkdir: "新建目录",
  colName: "名称",
  colSize: "大小",
  colPermissions: "权限",
  colModified: "修改时间",
  colActions: "操作",
  tagSymlink: "链接",
  btnOpen: "打开",
  btnDownload: "下载",
  btnDelete: "删除",
  emptyDir: "目录为空",
  sftpTip:
    "双击目录进入；删除仅支持文件与空目录，非空目录请到终端用 rm -rf 处理。",
  msg: {
    hostRequired: "请填写主机地址",
    userRequired: "请填写用户名",
    connected: "已连接 {user}\\@{host}:{port}",
    disconnected: "已断开",
    downloading: "正在下载 {name} …",
    downloaded: "已下载 {name}（{size}，{elapsed}）",
    downloadFailed: "下载失败：{msg}",
    uploading: "正在上传 {name} …",
    uploaded: "已上传 {name}（{size}，{elapsed}）",
    uploadFailed: "上传失败：{msg}",
    mkdirPrompt: "新建目录名称",
    mkdirTitle: "新建目录",
    mkdirInvalidName: '名称不能包含 / \\ : * ? " < > \\|',
    created: "已创建",
    createFailed: "创建失败：{msg}",
    deleteConfirm: "确认删除{label} {path}？此操作不可恢复。",
    deleteConfirmTitle: "删除确认",
    deleteLabelDir: "空目录",
    deleteLabelFile: "文件",
    deleted: "已删除",
    deleteFailed: "删除失败：{msg}",
  },
  /** 宿主失败码对应的提示（宿主只回 messageKey + 参数） */
  errors: {
    hostRequired: "请填写主机地址",
    userRequired: "请填写用户名",
    keyReadFailed: "读取私钥失败：{msg}",
    credentialRequired: "请填写密码，或选择私钥文件",
    hostKeyChanged:
      "主机指纹与上次记录不一致，可能是中间人攻击或服务器重装；确认无误后可强制连接",
    hostKeyUnknown: "首次连接该主机，请确认指纹后重新连接以信任",
    authFailed: "认证失败：{msg}",
    connectFailed: "连接失败：{msg}",
    sessionGone: "会话不存在或已断开",
    shellOpenFailed: "打开终端失败：{msg}",
    shellNotOpen: "终端未打开",
    writeFailed: "写入失败：{msg}",
    resizeUnsupported:
      "当前 SSH 库不支持会话中调整终端尺寸，请断开后以新尺寸重新连接",
    sftpUnavailable: "SFTP 不可用：{msg}（服务端可能未开启 sftp 子系统）",
    listFailed: "列目录失败：{msg}",
    downloadFailed: "下载失败：{msg}",
    uploadFailed: "上传失败：{msg}",
    deleteDirNotEmpty: "目录非空，已拒绝删除（请到终端里自行处理）",
    deleteFailed: "删除失败：{msg}",
    mkdirFailed: "创建目录失败：{msg}",
  },
  dialog: {
    pickDownloadDir: "选择下载保存目录",
    pickUploadFile: "选择要上传的文件",
    pickPrivateKey: "选择私钥文件",
  },
  filter: {
    allDesc: "所有文件 (*.*)",
    allPattern: "*.*",
  },
} as const;

const en: PageMessages<typeof zh> = {
  title: "SSH connection",
  titleHint:
    "Password or private key login; an unknown host fingerprint has to be trusted once, and a changed one is rejected by default",
  /** Task label shown in the close-confirmation dialog */
  taskConnected: "SSH session",
  labelHost: "Host",
  placeholderHost: "192.168.1.10 or example.com",
  labelPort: "Port",
  labelUser: "User name",
  placeholderUser: "root",
  labelAuthMode: "Authentication",
  authPassword: "Password",
  authKey: "Private key",
  placeholderPassword: "Login password",
  labelPrivateKey: "Private key file",
  placeholderPrivateKey: "Absolute path of id_rsa / id_ed25519",
  btnBrowse: "Browse…",
  labelPassphrase: "Key passphrase",
  placeholderPassphrase: "Leave empty when there is no passphrase",
  labelTrustNewHost: "New fingerprint",
  optTrustNewHost:
    "Trust an unknown host fingerprint automatically on the first connection",
  btnConnect: "Connect",
  fingerprintTitleChanged:
    "The host fingerprint has changed (this may be a man-in-the-middle attack)",
  fingerprintTitleUnknown: "The host fingerprint is not recorded yet",
  fingerprintBodyChanged:
    "It does not match the local record. Check the real fingerprint on the server first, and only continue once you are sure.",
  fingerprintBodyUnknown:
    "This is the first connection to that host — check the fingerprint and then decide whether to trust it.",
  btnTrustAndContinue: "I checked it, trust and continue",
  btnCancel: "Cancel",
  btnClear: "Clear",
  btnDisconnect: "Disconnect",
  tabTerm: "Terminal",
  tabSftp: "Files (SFTP)",
  btnUp: "Up",
  btnRefresh: "Refresh",
  btnUpload: "Upload a file",
  btnMkdir: "New directory",
  colName: "Name",
  colSize: "Size",
  colPermissions: "Permissions",
  colModified: "Modified",
  colActions: "Actions",
  tagSymlink: "Link",
  btnOpen: "Open",
  btnDownload: "Download",
  btnDelete: "Delete",
  emptyDir: "The directory is empty",
  sftpTip:
    "Double-click a directory to enter it; deleting only supports files and empty directories — handle non-empty directories in the terminal with rm -rf.",
  msg: {
    hostRequired: "Please fill in the host address",
    userRequired: "Please fill in the user name",
    connected: "Connected to {user}\\@{host}:{port}",
    disconnected: "Disconnected",
    downloading: "Downloading {name} …",
    downloaded: "Downloaded {name} ({size}, {elapsed})",
    downloadFailed: "Download failed: {msg}",
    uploading: "Uploading {name} …",
    uploaded: "Uploaded {name} ({size}, {elapsed})",
    uploadFailed: "Upload failed: {msg}",
    mkdirPrompt: "Name of the new directory",
    mkdirTitle: "New directory",
    mkdirInvalidName: 'The name cannot contain / \\ : * ? " < > \\|',
    created: "Created",
    createFailed: "Failed to create: {msg}",
    deleteConfirm: "Really delete the {label} {path}? This cannot be undone.",
    deleteConfirmTitle: "Confirm the deletion",
    deleteLabelDir: "empty directory",
    deleteLabelFile: "file",
    deleted: "Deleted",
    deleteFailed: "Failed to delete: {msg}",
  },
  /** 宿主失败码对应的提示（宿主只回 messageKey + 参数） */
  errors: {
    hostRequired: "Please fill in the host address",
    userRequired: "Please fill in the user name",
    keyReadFailed: "Failed to read the private key: {msg}",
    credentialRequired:
      "Please fill in the password, or choose a private key file",
    hostKeyChanged:
      "The host fingerprint differs from the local record — this could be a man-in-the-middle attack or a reinstalled server. Force the connection only after verifying it.",
    hostKeyUnknown:
      "This is the first connection to that host — confirm the fingerprint and reconnect to trust it",
    authFailed: "Authentication failed: {msg}",
    connectFailed: "Failed to connect: {msg}",
    sessionGone: "The session does not exist or has been disconnected",
    shellOpenFailed: "Failed to open the terminal: {msg}",
    shellNotOpen: "The terminal is not open",
    writeFailed: "Failed to write: {msg}",
    resizeUnsupported:
      "The current SSH library cannot resize a live terminal — disconnect and reconnect with the new size",
    sftpUnavailable:
      "SFTP is unavailable: {msg} (the server may not enable the sftp subsystem)",
    listFailed: "Failed to list the directory: {msg}",
    downloadFailed: "Failed to download: {msg}",
    uploadFailed: "Failed to upload: {msg}",
    deleteDirNotEmpty:
      "The directory is not empty and was not deleted (handle it in the terminal)",
    deleteFailed: "Failed to delete: {msg}",
    mkdirFailed: "Failed to create the directory: {msg}",
  },
  dialog: {
    pickDownloadDir: "Choose the download target directory",
    pickUploadFile: "Choose the file to upload",
    pickPrivateKey: "Choose the private key file",
  },
  filter: {
    allDesc: "All files (*.*)",
    allPattern: "*.*",
  },
};

export default { zh, en };

