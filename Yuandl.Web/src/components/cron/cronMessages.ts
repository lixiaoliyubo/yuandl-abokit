/**
 * Cron 页的失败话术（解析页签与构建页签共用）
 * ---------------------------------------------------------------------------
 * 🔴 工具层（`utils/cronExpression.ts`）只给**语言中立的结构**
 *    （错误码 + 参数），完整话术在这里按词条拼 —— 工具层不写死语言。
 *
 * 词条在 `src/locales/pages/cronParser.ts` 的 `cronParser` 命名空间下。
 */

import type { CronParseResult } from '@/utils/cronExpression'

/** vue-i18n 的 `t`（这里只需要「key + 具名参数」这一种调用形态） */
export type CronTranslate = (key: string, named?: Record<string, unknown>) => string

/** 解析失败 → 给用户看的一句话 */
export function cronErrorMessage(result: CronParseResult, t: CronTranslate): string {
  switch (result.errorCode) {
    case 'invalidDateFormat':
      return t('pages.cronParser.errInvalidFormat')
    case 'fieldCount': {
      const info = result.errorFields
      if (!info) return ''
      return t('pages.cronParser.errFieldCount', {
        wanted: info.wanted,
        actual: info.actual,
        mode: info.includeSeconds
          ? t('pages.cronParser.modeWithSeconds')
          : t('pages.cronParser.modeWithoutSeconds'),
      })
    }
    case 'unparsable':
      return t('pages.cronParser.errUnparsable', { msg: result.error })
    default:
      return result.error
  }
}
