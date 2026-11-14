/**
 * androidKeytool 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 表单里的**默认示例值**（公司名 / 城市等）是**数据**，不翻译，
 *   也不进词条表 —— 用户可直接改成自己的信息。
 * - 传给宿主文件选择框的标题与过滤器也要翻译（它们会显示在原生对话框里）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  fields: {
    alias: "别名 (Alias)",
    keyPassword: "密钥密码",
    storePassword: "存储密码",
    validity: "有效期（天）",
    commonName: "通用名称 (CN)",
    organizationalUnit: "组织单位 (OU)",
    organization: "组织 (O)",
    city: "城市 (L)",
    state: "省/州 (ST)",
    country: "国家 (C)",
    outputPath: "输出路径",
    keytoolPath: "keytool 路径",
  },
  actions: {
    select: "选择",
    randomPassword: "生成随机密码",
    generate: "生成证书",
  },
  keytoolPlaceholder: "keytool.exe 或 keytool",
  pickSaveTitle: "证书保存位置",
  pickSaveFilter: "安卓证书文件 (*.keystore)\\|*.keystore",
  pickOpenTitle: "选择 keytool 程序",
  pickOpenFilter: "Keytool 程序\\|keytool.exe\\|所有文件\\|*.*",
  bridgeUnavailable: "宿主桥接不可用",
  bridgeUnavailableHint: "原生桥接不可用（需在宿主内运行）",
  pickFailed: "选择路径失败：{msg}",
  initFailed: "初始化失败：{msg}",
  generateSuccess: "证书生成成功",
  generateFailed: "证书生成失败",
  generateError: "生成失败",
  resultSuccess: "证书生成成功！\n保存位置：{path}",
  resultFailed: "证书生成失败：\n{msg}",
  resultError: "发生错误：{msg}",
  certCommonName: '源动力技术栈',
  certOrg: '广东超便利科技有限公司',
  certCity: '广东',
  certState: '东莞',
} as const

const en: PageMessages<typeof zh> = {

  fields: {
    alias: "Alias",
    keyPassword: "Key password",
    storePassword: "Store password",
    validity: "Validity (days)",
    commonName: "Common name (CN)",
    organizationalUnit: "Organizational unit (OU)",
    organization: "Organization (O)",
    city: "City (L)",
    state: "State / province (ST)",
    country: "Country (C)",
    outputPath: "Output path",
    keytoolPath: "keytool path",
  },
  actions: {
    select: "Select",
    randomPassword: "Generate random password",
    generate: "Generate certificate",
  },
  keytoolPlaceholder: "keytool.exe or keytool",
  pickSaveTitle: "Where to save the certificate",
  pickSaveFilter: "Android certificate (*.keystore)\\|*.keystore",
  pickOpenTitle: "Select the keytool program",
  pickOpenFilter: "Keytool program\\|keytool.exe\\|All files\\|*.*",
  bridgeUnavailable: "The host bridge is unavailable",
  bridgeUnavailableHint: "The native bridge is unavailable (must run inside the host)",
  pickFailed: "Failed to pick a path: {msg}",
  initFailed: "Initialization failed: {msg}",
  generateSuccess: "Certificate generated",
  generateFailed: "Certificate generation failed",
  generateError: "Generation failed",
  resultSuccess: "Certificate generated!\nSaved to: {path}",
  resultFailed: "Certificate generation failed:\n{msg}",
  resultError: "An error occurred: {msg}",
  certCommonName: 'Yuandl',
  certOrg: 'Guangdong Chaobianli Technology Co., Ltd.',
  certCity: 'Guangdong',
  certState: 'Dongguan',
}

export default { zh, en }
