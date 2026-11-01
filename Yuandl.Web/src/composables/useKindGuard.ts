/**
 * 输入格式错配提示 —— 格式化 / 转换类页面共用的轻量守卫。
 *
 * 用法：
 * ```ts
 * const { guard } = useKindGuard()
 * // 在格式化 / 转换动作里调用，或对输入做防抖后调用
 * guard(text, 'json')
 * ```
 *
 * 规则：识别不出来（`plain`）不提示；同一「预期格式 + 检测类型」只提示一次，
 * 避免用户继续编辑时反复弹窗。**只提示不阻断** —— 启发式判断可能误判。
 */
import { KIND_LABEL_KEY, detectContentKind, isKindMismatch } from '@/utils/inputKind'

/** 格式错配守卫：返回 `guard(text, expected)` 与 `reset()`。 */
export function useKindGuard() {
  const { t } = useI18n()

  /** 已提示过的签名（预期@检测），同一种错配只提示一次 */
  const warned = ref('')

  /**
   * 检查文本与工具预期格式是否明显不符，不符则提示一次。
   * @param text 待检查内容
   * @param expected 工具预期格式（`ACCEPTED_KINDS` 的键，如 json / css / sql）
   * @returns 是否提示了错配
   */
  function guard(text: string, expected: string): boolean {
    const detected = detectContentKind(text)
    if (!isKindMismatch(detected, expected)) return false
    const signature = `${expected}@${detected}`
    if (signature === warned.value) return false
    warned.value = signature
    ElMessage.warning(
      t('pages.inputKind.warn', {
        detected: t(`pages.inputKind.${KIND_LABEL_KEY[detected]}`),
        expected: t(`pages.inputKind.${KIND_LABEL_KEY[expected as keyof typeof KIND_LABEL_KEY] ?? 'kindPlain'}`),
      }),
    )
    return true
  }

  /** 允许重新提示（例如切换了输入模式 / 语言之后） */
  function reset(): void {
    warned.value = ''
  }

  return { guard, reset }
}
