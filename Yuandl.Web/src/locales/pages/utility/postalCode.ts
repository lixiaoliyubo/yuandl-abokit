/**
 * postalCode 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  query: '查询',
  clear: '清空',
  localTable: '本地码表',
  offlineNote: '条 · 无需联网',
  reverseLookup: '邮编反查',
  first2: '前 2 位',
  province: '省 / 直辖市',
  city: '城市',
  district: '区 / 县',
  copyCode: '复制邮编',
  noExactRecord: '本地码表未收录精确记录',
  sameAreaHint: '，以下为同邮区（同前缀）地区，可据此归判：',
  copy: '复制',
  areaQueryHits: '地区名查询 · 命中',
  hitsCount: '条',
  browseByProvince: '按省份浏览',
  encodingRule: '编码规则',
  sixDigits: '：中国邮政编码为 6 位。',
  digit1: '第 1 位：大区（华北 0、东北 1、华东 2、华中 3、华南 5、西南 6、西北 7）',
  digit2: '第 2 位：省 / 直辖市',
  digit3: '第 3 位：邮区（邮区中心局）',
  digit4: '第 4 位：县 / 市局',
  digit56: '第 5–6 位：投递局（00 通常为市中心局）',
  coverageNote: '本站码表收录地级市及以上中心局，用于日常填单与快速归判；精确到街道的投递局邮编请以中国邮政官方查询为准。',
  inputPlaceholder: '输入 6 位邮编（如 437000）或地区名（如 咸宁 / 湖北 / 海淀）',
  colCode: '邮编',
  selectProvince: '选择省份',
  sharedCode: '（该市中心局共用码）',
  needInput: '请输入邮编或地区名',
  notFound: '未在本地码表中找到该邮编，尝试缩短位数或按地区名查询',
  noMatchingArea: '没有匹配的地区',
  copied: '已复制 {p0}',
  web: '网',
  officialNote: '以中国邮政官方查询为准。',
}

const en: PageMessages<typeof zh> = {

  query: 'Query',
  clear: 'Clear',
  localTable: 'Local code table ',
  offlineNote: ' entries · no network needed',
  reverseLookup: 'Postal code reverse lookup',
  first2: 'First 2 digits ',
  province: 'Province / municipality',
  city: 'City',
  district: 'District / county',
  copyCode: 'Copy postal code',
  noExactRecord: 'The local code table has no exact record',
  sameAreaHint: '; the areas below share the same postal region (same prefix) and can be used to narrow it down:',
  copy: 'Copy',
  areaQueryHits: 'Area name query · ',
  hitsCount: ' hits',
  browseByProvince: 'Browse by province',
  encodingRule: 'Encoding rules',
  sixDigits: ': Chinese postal codes have 6 digits.',
  digit1: 'Digit 1: major region (North China 0, Northeast 1, East China 2, Central China 3, South China 5, Southwest 6, Northwest 7)',
  digit2: 'Digit 2: province / municipality',
  digit3: 'Digit 3: postal district (district center office)',
  digit4: 'Digit 4: county / city office',
  digit56: 'Digits 5–6: delivery office (00 is usually the city center office)',
  coverageNote: 'This site covers center offices at prefecture level and above, for everyday forms and quick lookups; for delivery-office level codes please use the official China Post lookup.',
  inputPlaceholder: 'Enter a 6-digit postal code (e.g. 437000) or an area name (e.g. Xianning / Hubei / Haidian)',
  colCode: 'Postal code',
  selectProvince: 'Select a province',
  sharedCode: ' (shared by this city center office)',
  needInput: 'Enter a postal code or an area name',
  notFound: 'Not found in the local code table; try a shorter code or search by area name',
  noMatchingArea: 'No matching area',
  copied: '{p0} copied',
  web: 'web',
  officialNote: 'The official China Post query takes precedence.',
}

export default { zh, en }
