/**
 * licenseList 页的词条（中文 / English 成对）。
 * `PageMessages<typeof zh>` 在编译期保证 en 与 zh 同构。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: '依赖许可证清单',
  subtitle: '扫描 node_modules（Node）或 packages.lock.json（.NET）的许可证，分组统计与风险标识',
  pickFolder: '选择项目目录',
  pickFolderDisabled: '宿主文件域不可用',
  totalLabel: '依赖总数',
  riskTitle: '风险分组统计',
  riskHigh: '高风险（GPL / AGPL）',
  riskMedium: '需关注（LGPL / MPL / CC-BY-SA）',
  riskUnknown: '未声明（需人工确认）',
  riskLow: '宽松许可证',
  colName: '包名',
  colVersion: '版本',
  colLicense: '许可证',
  colSource: '来源',
  colRisk: '风险',
  sourceManifest: 'package.json',
  sourceLicenseFile: 'LICENSE 文件',
  sourceNuspec: 'nuspec 表达式',
  sourceNuspecUrl: 'nuspec URL',
  sourceUnknown: '未找到',
  exportCsv: '导出 CSV',
  saveTitle: '保存许可证清单',
  empty: '选择包含 node_modules 或 packages.lock.json 的目录开始扫描',
  scanning: '扫描中…',
  scanFailed: '扫描失败：{msg}',
  filterPlaceholder: '按包名 / 许可证过滤',
  licenseFileValue: 'LicenseFile',
}

const en: PageMessages<typeof zh> = {
  title: 'Dependency License List',
  subtitle: 'Scan licenses from node_modules (Node) or packages.lock.json (.NET), with grouping and risk flags',
  pickFolder: 'Pick Project Folder',
  pickFolderDisabled: 'Host file bridge unavailable',
  totalLabel: 'Dependencies',
  riskTitle: 'Risk Grouping',
  riskHigh: 'High risk (GPL / AGPL)',
  riskMedium: 'Review (LGPL / MPL / CC-BY-SA)',
  riskUnknown: 'Undeclared (manual review)',
  riskLow: 'Permissive',
  colName: 'Package',
  colVersion: 'Version',
  colLicense: 'License',
  colSource: 'Source',
  colRisk: 'Risk',
  sourceManifest: 'package.json',
  sourceLicenseFile: 'LICENSE file',
  sourceNuspec: 'nuspec expression',
  sourceNuspecUrl: 'nuspec URL',
  sourceUnknown: 'Not found',
  exportCsv: 'Export CSV',
  saveTitle: 'Save License List',
  empty: 'Pick a folder containing node_modules or packages.lock.json to scan',
  scanning: 'Scanning…',
  scanFailed: 'Scan failed: {msg}',
  filterPlaceholder: 'Filter by name / license',
  licenseFileValue: 'LicenseFile',
}

export default { zh, en }
