/**
 * certificate 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  pickFile: "选择一个证书文件 CER PFX PEM",
  dropHint: "或将证书文件（{exts}）拖拽到此区域",
  inputPlaceholder: "粘贴证书内容（Base64 或 PEM 格式）",
  passwordPlaceholder: "PFX 私钥密码（可选）",
  paste: "粘贴",
  copyInput: "复制输入",
  detailTitle: "证书详情",
  copy: "复制",
  outputPlaceholder: "解码后的证书详情将显示在这里",
  bridgeUnavailable: "宿主桥接不可用",
  pickTitle: "选择证书文件",
  pickFilter:
    "证书文件 (*.crt;*.cer;*.pfx;*.pem)\\|*.crt;*.cer;*.pfx;*.pem\\|所有文件 (*.*)\\|*.*",
  openFailed: "打开证书失败：{msg}",
  decodeFailed: "解码失败：{msg}",
  unsupportedType: '无法加载证书：不支持的文件类型 "{ext}"（仅支持 {exts}）',
  dropPathFailed: "无法获取拖入文件的路径，请改用「选择一个证书文件」按钮",
  loadFailed: "无法加载证书：{msg}",
  copyOk: "复制成功",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  /** 宿主解码提示（按词条键渲染） */
  errors: {
    csrUnsupported: "目前尚不支持请求的证书格式。",
    invalidPassword: "无效的密码。",
  },
} as const;

const en: PageMessages<typeof zh> = {
  pickFile: "Select a certificate file CER PFX PEM",
  dropHint: "Or drag a certificate file ({exts}) into this area",
  inputPlaceholder: "Paste certificate content (Base64 or PEM)",
  passwordPlaceholder: "PFX private key password (optional)",
  paste: "Paste",
  copyInput: "Copy input",
  detailTitle: "Certificate details",
  copy: "Copy",
  outputPlaceholder: "The decoded certificate details appear here",
  bridgeUnavailable: "Host bridge is unavailable",
  pickTitle: "Select a certificate file",
  pickFilter:
    "Certificate files (*.crt;*.cer;*.pfx;*.pem)\\|*.crt;*.cer;*.pfx;*.pem\\|All files (*.*)\\|*.*",
  openFailed: "Failed to open the certificate: {msg}",
  decodeFailed: "Decode failed: {msg}",
  unsupportedType:
    'Cannot load the certificate: unsupported file type "{ext}" (only {exts} are supported)',
  dropPathFailed:
    'Could not resolve the path of the dropped file, please use the "Select a certificate file" button instead',
  loadFailed: "Cannot load the certificate: {msg}",
  copyOk: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  errors: {
    csrUnsupported: "Certificate signing requests are not supported yet.",
    invalidPassword: "Invalid password.",
  },
};

export default { zh, en };

