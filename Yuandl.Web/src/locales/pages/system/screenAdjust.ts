/**
 * screenAdjust 词条 —— 屏幕明暗调节页（GDI Gamma Ramp）。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: '屏幕调节',
  fullScreenWarn: '调节作用于整个屏幕（包括本应用界面与桌面）。「复位」按钮位置固定，调暗后仍可一键还原。',
  brightness: '亮度',
  contrast: '对比度',
  gamma: '伽马',
  kelvin: '色温',
  saturation: '饱和度',
  reset: '复位',
  resetDone: '已复位到原始状态',
  degraded: '显卡驱动限制了部分极端档位，已按第 {floor} 级抬底生效（数值越趋近 0 表示效果越接近设定值）',
  restoreOnStart: '宿主启动时自动恢复本次调节',
  saveConfig: '保存当前档位',
  saved: '当前档位已保存',
  savedWithRestore: '当前档位已保存，宿主启动时将自动恢复',
}

const en: PageMessages<typeof zh> = {
  title: 'Screen Adjust',
  fullScreenWarn: 'Adjustments apply to the entire screen (including this app and the desktop). The Reset button stays in place so you can always restore.',
  brightness: 'Brightness',
  contrast: 'Contrast',
  gamma: 'Gamma',
  kelvin: 'Color temp',
  saturation: 'Saturation',
  reset: 'Reset',
  resetDone: 'Restored to the original state',
  degraded: 'The graphics driver limited extreme values; level {floor} floor clamping was applied (lower number = closer to the target)',
  restoreOnStart: 'Restore this adjustment on host startup',
  saveConfig: 'Save current profile',
  saved: 'Current profile saved',
  savedWithRestore: 'Current profile saved; it will be restored on host startup',
}

export default { zh, en }
