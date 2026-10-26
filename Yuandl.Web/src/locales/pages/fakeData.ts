/**
 * 假数据生成器面板（`src/components/data/FakeDataPanel.vue`）的词条。
 * 中文 / English 成对。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 命名空间：`fakeData` —— 挂在 `pages.fakeData.*`（UUID 生成器页的 Tab）。
 *
 * 🔴 字段名（姓名 / 手机号 …）是**导出数据的列名**，不随界面语言变 ——
 *    下游脚本按列名解析，翻译了就对不上。所以那些留在 `utils/fakeData.ts` 里，
 *    这里只放**界面文案**（提示、标签、按钮）。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  /** 顶部提示条 */
  notice: '所有数据均为随机拼合，仅限软件测试用途；如与真实信息雷同纯属巧合',
  /** 字段勾选区标题 */
  fieldsTitle: '字段（点击勾选）',
  /** 条数输入的标签 */
  countLabel: '条数：',
  /** 输出格式的标签 */
  formatLabel: '输出格式：',
  /** SQL 表名的标签 */
  tableLabel: '表名：',
  /** 生成按钮 */
  generate: '生成',
  /** 复制按钮 */
  copy: '复制',
  /** 输出框的 placeholder */
  outputPlaceholder: '生成的假数据将显示在这里',
  /** 至少勾一个字段 */
  needField: '请至少勾选一个字段',
  /** 复制成功 */
  copied: '复制成功',
  /** 复制失败：{msg} */
  copyFailed: '复制失败：{msg}',
  /** 字段勾选标签（key = FakeFieldType） */
  fields: {
    name: '姓名',
    phone: '手机号',
    email: '邮箱',
    idcard: '身份证号',
    address: '地址',
    company: '公司名',
    uuid: 'UUID',
    ipv4: 'IPv4',
    date: '日期',
  },
} as const

const en: PageMessages<typeof zh> = {
  notice: 'All data is randomly assembled and intended for software testing only; any resemblance to real information is purely coincidental',
  fieldsTitle: 'Fields (click to toggle)',
  countLabel: 'Rows:',
  formatLabel: 'Output format:',
  tableLabel: 'Table name:',
  generate: 'Generate',
  copy: 'Copy',
  outputPlaceholder: 'The generated fake data appears here',
  needField: 'Please select at least one field',
  copied: 'Copied successfully',
  copyFailed: 'Copy failed: {msg}',
  fields: {
    name: 'Name',
    phone: 'Phone number',
    email: 'Email',
    idcard: 'ID card number',
    address: 'Address',
    company: 'Company name',
    uuid: 'UUID',
    ipv4: 'IPv4',
    date: 'Date',
  },
}

export default { zh, en }
