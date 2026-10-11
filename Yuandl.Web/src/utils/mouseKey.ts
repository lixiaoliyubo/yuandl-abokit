/**
 * 键鼠脚本的**展示层**工具（录制/回放本身全在宿主）。
 * ----------------------------------------------------------------------------
 * 宿主侧 `Services/MouseKey/MockScriptFormat.cs` 是**解析**的唯一权威
 * （回放必须由宿主做，解析跟着它走才不会有第二份格式）。
 * 这里只做两件纯展示的事：
 *   1. 把脚本行拆成「类型 / 目标 / 坐标」三段，供列表预览；
 *   2. 统计行数，供界面上显示"共 N 行"。
 *
 * 🔴 **不做反向解析**：不要在这里把键名翻成虚拟码 —— 那份表在宿主
 * `MockScriptFormat.KeyNames`，重复一份必然漂移。
 */

/** 一行脚本的展示投影。 */
export interface ScriptLinePreview {
  /** 行号（从 1 起） */
  index: number
  /** 原始文本 */
  raw: string
  /** `Mouse` / `Keyboard` / 空串（认不出的行） */
  kind: 'Mouse' | 'Keyboard' | ''
  /** 列表左侧的标签：`左键` / `Ctrl+A` / 空串 */
  label: string
  /** 列表右侧的坐标/补充说明：`(120, 340)` / 空串 */
  detail: string
}

/** 鼠标键名 → 中文。 */
const MOUSE_BUTTON_LABELS: Record<string, string> = {
  left: '左键',
  right: '右键',
  middle: '中键',
  wheel: '滚轮',
}

/**
 * 把一行脚本拆成展示投影。
 *
 * 认不出的行（用户手改坏了、或是旧版遗留格式）**原样保留**：既不丢弃也不报错 ——
 * 与宿主"跳过不抛"的宽容度保持一致，界面上看得见才改得动。
 */
export function previewScriptLine(raw: string, index: number): ScriptLinePreview {
  const trimmed = raw.trim()
  const parts = trimmed.split(',')

  if (parts.length >= 5 && parts[0].toLowerCase() === 'mouse') {
    const button = parts[1].trim()
    const label = MOUSE_BUTTON_LABELS[button.toLowerCase()] ?? button
    const isWheel = button.toLowerCase() === 'wheel'
    // 滚轮行是 `Mouse,Wheel,{delta},{x},{y}` —— 第 3 段是增量而非坐标，
    // 展示成 "(x, y) 滚 N" 才读得懂
    const detail = isWheel
      ? `(${parts[3]}, ${parts[4]}) 滚 ${parts[2]}`
      : `(${parts[3]}, ${parts[4]})`

    return { index, raw, kind: 'Mouse', label, detail }
  }

  if (parts.length >= 2 && parts[0].toLowerCase() === 'keyboard') {
    return { index, raw, kind: 'Keyboard', label: parts.slice(1).join(',').trim(), detail: '' }
  }

  return { index, raw, kind: '', label: trimmed, detail: '' }
}

/** 把整段脚本拆成展示投影（跳过空行）。 */
export function previewScript(script: string): ScriptLinePreview[] {
  const result: ScriptLinePreview[] = []
  const lines = (script ?? '').replace(/\r\n/g, '\n').split('\n')

  lines.forEach((raw, i) => {
    if (raw.trim().length === 0) {
      return
    }

    result.push(previewScriptLine(raw, i + 1))
  })

  return result
}

/** 脚本的**有效行数**（能解析出 `Mouse` / `Keyboard` 的行）。 */
export function countActionableLines(script: string): number {
  return previewScript(script).filter((line) => line.kind !== '').length
}

/**
 * 把「剩余秒」格式化成界面文案。
 *
 * 旧版是直接显示 `LoopDown` 这个裸数字（无单位）—— 这里补上单位，
 * 数字本身仍与旧版同口径（倒计时每秒减 1，进正式回放后为 0）。
 */
export function formatRemainingSeconds(seconds: number): string {
  return `${Math.max(0, seconds)} 秒`
}
