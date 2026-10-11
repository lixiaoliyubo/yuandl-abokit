/**
 * 密码生成器
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `ViewModels/Pages/Utility/PasswordGeneratorPageViewModel.cs`（177 行）。
 *
 * 输出随机（用 `crypto.getRandomValues`，对齐旧版 `CryptoRandom`）→ 判据是结构验证：
 * 长度正确、字符都来自选中字符集、至少含每种选中字符集的一个字符。
 *
 * ⚠️ 字符集刻意缺字（避免易混淆字符）：大写缺 I/O、小写缺 l（对齐旧版常量）。
 */

export const PASSWORD_CHARSETS = {
  uppercase: 'ABCDEFGHJKLMNOPQRSTUVWXYZ',
  lowercase: 'abcdefghijkmnopqrstuvwxyz',
  digits: '0123456789',
  special: '!@#$%^&*',
} as const

export interface PasswordOptions {
  uppercase: boolean
  lowercase: boolean
  numbers: boolean
  special: boolean
  length: number
  count: number
}

/** [0, max) 的密码学安全随机整数（max<=0 时返回 0） */
function randomInt(max: number): number {
  if (max <= 0) return 0
  const arr = new Uint32Array(1)
  crypto.getRandomValues(arr)
  return arr[0] % max
}

/** 生成一批密码（对齐旧版 OnGenerateButton） */
export function generatePasswords(options: PasswordOptions): string[] {
  const selected: string[] = []
  if (options.uppercase) selected.push(PASSWORD_CHARSETS.uppercase)
  if (options.lowercase) selected.push(PASSWORD_CHARSETS.lowercase)
  if (options.numbers) selected.push(PASSWORD_CHARSETS.digits)
  if (options.special) selected.push(PASSWORD_CHARSETS.special)
  if (selected.length === 0) return []

  const result: string[] = []
  for (let i = 0; i < options.count; i++) {
    const chars: string[] = []

    // 每种选中字符集先插 1 个随机字符（随机位置，对齐 List.Insert(rand.Next(0, Count))）
    for (const set of selected) {
      const ch = set[randomInt(set.length)]
      chars.splice(randomInt(chars.length), 0, ch)
    }

    // 填充剩余位置到目标长度
    for (let j = chars.length; j < options.length; j++) {
      const set = selected[randomInt(selected.length)]
      const ch = set[randomInt(set.length)]
      chars.splice(randomInt(chars.length), 0, ch)
    }

    result.push(chars.join(''))
  }
  return result
}
