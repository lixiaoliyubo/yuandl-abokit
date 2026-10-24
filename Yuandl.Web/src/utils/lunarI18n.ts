/**
 * 农历术语翻译助手。
 *
 * 🔴 为什么要单独一层：`lunar-typescript` 只输出中文，且没有英文 API。
 *    日历页的「宜 / 忌 / 干支 / 生肖 / 五行 / 值神 / 节气 / 彭祖百忌 / 农历月日」
 *    全是这个库生成的术语：
 *      · 列表项是**拼接后**才上屏（`lunar.getDayYi().join(' ')`）
 *        → 词典级 DOM 翻译是整句匹配，必然失败；
 *      · 术语集合是**有限且固定**的（364 个），已完整枚举到 lunar-dict.ts。
 *    所以在**数据源层**逐术语翻译，再拼接 —— 这是唯一可靠的做法。
 */
import lunarDict from '@/locales/lunar-dict'
import { getLocale } from '@/locales'

const dict = new Map<string, string>(Object.entries(lunarDict))

/** 翻译单个农历术语；未收录时原样返回 */
export function translateLunarTerm(term: string): string {
  if (getLocale() !== 'en-US') return term
  return dict.get(term) ?? term
}

/** 翻译术语列表并用分隔符拼接 */
export function translateLunarList(terms: string[], separator = ' '): string {
  return terms.map(translateLunarTerm).join(separator)
}

/**
 * 翻译含空格的复合术语（如值神「占门碓 外东南」）。
 * 🔴 整串已在词典里就直接命中；否则逐段翻译（段之间用空格连接）。
 */
export function translateLunarComposite(text: string): string {
  if (getLocale() !== 'en-US') return text
  const direct = dict.get(text)
  if (direct !== undefined) return direct
  if (!text.includes(' ')) return text
  return text.split(' ').map(translateLunarTerm).join(' ')
}
