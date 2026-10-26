/**
 * 测试假数据生成器 —— 纯前端，无依赖
 * ----------------------------------------------------------------------------
 * 字段：中文姓名 / 手机号（真实号段）/ 邮箱 / 地址 / 公司名 / 身份证号
 * （校验位正确，仅作测试，页面显著标注）/ UUID / IPv4 / 日期。
 * 输出：JSON / CSV / SQL INSERT 三种格式。
 *
 * ⚠️ 所有数据均为随机拼合，如与真实信息雷同纯属巧合，仅限软件测试用途。
 */

import { generateUuid } from '@/utils/uuid'

export type FakeFieldType = 'name' | 'phone' | 'email' | 'address' | 'company' | 'idcard' | 'uuid' | 'ipv4' | 'date'
export type FakeOutputFormat = 'json' | 'csv' | 'sql'

export interface FakeFieldConfig {
  type: FakeFieldType
  /**
   * 导出数据里的**列名**（JSON 的 key / CSV 的表头 / SQL 的列名）。
   *
   * 🔴 这是**数据格式**，不随界面语言变 —— 下游脚本按列名解析，
   *    翻译了就对不上。所以这里固定中文。
   */
  label: string
  /** 界面上的显示文案（i18n key），走 `pages.fakeData.fields.<key>` */
  labelKey: string
  enabled: boolean
}

/**
 * 字段清单。
 *
 * 🔴 `label`（数据列名）与 `labelKey`（界面文案）**故意分开**：
 *    界面切英文后按钮标签变英文，但导出的 JSON/CSV/SQL 列名保持中文不变。
 */
export const FAKE_FIELDS: { type: FakeFieldType; label: string; labelKey: string }[] = [
  { type: 'name', label: '姓名', labelKey: 'name' },
  { type: 'phone', label: '手机号', labelKey: 'phone' },
  { type: 'email', label: '邮箱', labelKey: 'email' },
  { type: 'idcard', label: '身份证号', labelKey: 'idcard' },
  { type: 'address', label: '地址', labelKey: 'address' },
  { type: 'company', label: '公司名', labelKey: 'company' },
  { type: 'uuid', label: 'UUID', labelKey: 'uuid' },
  { type: 'ipv4', label: 'IPv4', labelKey: 'ipv4' },
  { type: 'date', label: '日期', labelKey: 'date' },
]

/* -------------------------------------------------------------------------- */
/* 基础语料                                                                    */
/* -------------------------------------------------------------------------- */

const SURNAMES = '李王张刘陈杨黄赵吴周徐孙马朱胡郭何林罗高郑梁谢宋唐许韩冯邓曹彭曾萧田董袁潘蒋蔡余杜叶程苏魏吕丁任沈姚卢姜崔钟谭陆汪范金石廖贾夏韦付方白邹孟熊秦邱江尹薛闫段雷侯龙史陶黎贺顾毛郝龚邵万钱严覃武戴莫孔向汤'.split('')
const GIVEN_1 = '伟芳娜秀英敏静丽强磊军洋勇艳杰娟涛明超霞平刚桂英华玉兰春梅晓东文博晨昊子轩雨桐思远浩然欣怡志强建国立新嘉懿睿渊'.split('')
const GIVEN_2 = '华军平强文博宇轩浩然雨泽晟睿明杰鑫鹏博文昊焱苑博鹏涛炎彬鹤轩越彬风华靖琪明诚沐卉淇涵佳琦'.split('')

const CITIES = ['北京市朝阳区', '上海市浦东新区', '广州市天河区', '深圳市南山区', '杭州市西湖区', '成都市高新区', '武汉市洪山区', '南京市鼓楼区', '西安市雁塔区', '重庆市渝北区', '长沙市岳麓区', '苏州市工业园区', '厦门市思明区', '青岛市市南区', '湖北省咸宁市咸安区']
const STREETS = ['中山路', '人民路', '解放大道', '建设大道', '科技路', '软件园路', '光谷大道', '滨江路', '望江路', '长虹街']
const COMPANIES_1 = ['华信', '云图', '智联', '天工', '启明', '恒宇', '星辰', '博创', '锐捷', '微光', '远景', '聚合', '灵动', '开源', '极限']
const COMPANIES_2 = ['科技', '信息技术', '网络科技', '软件', '数据科技', '智能科技', '互联网', '数字科技']
const COMPANIES_3 = ['有限公司', '股份有限公司']
const EMAIL_DOMAINS = ['qq.com', '163.com', '126.com', 'gmail.com', 'outlook.com', 'foxmail.com', 'example.com']
// 手机号真实号段（截选）
const PHONE_PREFIX = ['130', '131', '132', '135', '136', '137', '138', '139', '150', '151', '152', '155', '157', '158', '159', '166', '176', '177', '178', '180', '181', '182', '185', '186', '187', '188', '189', '191', '198', '199']
// 省级行政区代码（截选，用于身份证前 6 位前两位）
const IDCARD_REGION = ['110101', '310104', '440304', '440307', '330106', '510107', '420111', '320106', '610113', '500112', '430104', '420100']

/** 选取。 */
function pick<T>(arr: readonly T[]): T {
  return arr[Math.floor(Math.random() * arr.length)]
}
/** 返回随机数 Int。 */
function randInt(min: number, max: number): number {
  return min + Math.floor(Math.random() * (max - min + 1))
}

/* -------------------------------------------------------------------------- */
/* 各字段生成器                                                                */
/* -------------------------------------------------------------------------- */

type FieldGenerator = () => string | number

const GENERATORS: Record<FakeFieldType, FieldGenerator> = {
  name: () => {
    const given = Math.random() < 0.5 ? pick(GIVEN_1) : pick(GIVEN_1) + pick(GIVEN_2)
    return pick(SURNAMES) + given
  },
  phone: () => pick(PHONE_PREFIX) + String(randInt(0, 99999999)).padStart(8, '0'),
  email: () => {
    const local = `user${randInt(1000, 999999)}`
    return `${local}@${pick(EMAIL_DOMAINS)}`
  },
  address: () => `${pick(CITIES)}${pick(STREETS)}${randInt(1, 999)}号`,
  company: () => `${pick(CITIES).slice(0, 2)}市${pick(COMPANIES_1)}${pick(COMPANIES_2)}${pick(COMPANIES_3)}`,
  uuid: () => generateUuid(4, true, false),
  ipv4: () => `${randInt(1, 254)}.${randInt(0, 255)}.${randInt(0, 255)}.${randInt(1, 254)}`,
  date: () => {
    const y = randInt(2018, 2026)
    const m = randInt(1, 12)
    const d = randInt(1, 28)
    return `${y}-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}`
  },
  // 身份证：地区码 + 出生日期 + 顺序码 + 校验位（GB 11643-1999）
  idcard: () => {
    const region = pick(IDCARD_REGION)
    const year = randInt(1960, 2005)
    const month = String(randInt(1, 12)).padStart(2, '0')
    const day = String(randInt(1, 28)).padStart(2, '0')
    const seq = String(randInt(1, 998)).padStart(3, '0')
    const body = `${region}${year}${month}${day}${seq}`
    const weights = [7, 9, 10, 5, 8, 4, 2, 1, 6, 3, 7, 9, 10, 5, 8, 4, 2]
    const codes = '10X98765432'
    const sum = weights.reduce((acc, w, i) => acc + Number(body[i]) * w, 0)
    return body + codes[sum % 11]
  },
}

/** 生成 Fake 行。 */
export function generateFakeRows(fields: FakeFieldConfig[], count: number): Record<string, string>[] {
  const active = fields.filter((f) => f.enabled)
  const rows: Record<string, string>[] = []
  for (let i = 0; i < count; i++) {
    const row: Record<string, string> = {}
    for (const field of active) {
      row[field.label] = String(GENERATORS[field.type]())
    }
    rows.push(row)
  }
  return rows
}

/** 格式化 Fake 行。 */
export function formatFakeRows(
  rows: Record<string, string>[],
  format: FakeOutputFormat,
  sqlTableName = 'test_user',
): string {
  if (!rows.length) return ''
  const columns = Object.keys(rows[0])

  if (format === 'json') {
    return JSON.stringify(rows, null, 2)
  }

  if (format === 'csv') {
    /** 转义单元格。 */
    const escapeCell = (cell: string) => (/[",\n]/.test(cell) ? `"${cell.replace(/"/g, '""')}"` : cell)
    return [columns.join(','), ...rows.map((row) => columns.map((c) => escapeCell(row[c])).join(','))].join('\n')
  }

  // SQL INSERT（每行一条，列名反引号包住防关键字）
  const colList = columns.map((c) => `\`${c}\``).join(', ')
  return rows
    .map((row) => {
      const values = columns
        .map((c) => {
          const v = row[c]
          return /^-?\d+(\.\d+)?$/.test(v) && c !== '身份证号' && c !== '手机号' ? v : `'${v.replace(/'/g, "''")}'`
        })
        .join(', ')
      return `INSERT INTO \`${sqlTableName}\` (${colList}) VALUES (${values});`
    })
    .join('\n')
}
