/**
 * uuidGenerator 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
      uuidTab: "UUID 生成",
      fakeDataTab: "假数据生成",
      version1: "v1（基于时间）",
      version4: "v4（随机）",
      version7: "v7（基于 Unix 时间戳）",
      versionLabel: "UUID 版本：",
      uppercase: "大写",
      hyphens: "包含连字符",
      countLabel: "生成数量：",
      generate: "生成",
      copy: "复制",
      outputPlaceholder: "生成的 UUID 将显示在这里",
      copied: "复制成功",
      copyFailed: "复制失败：{msg}",
    } as const

const en: PageMessages<typeof zh> = {
      uuidTab: "UUID generator",
      fakeDataTab: "Fake data generator",
      version1: "v1 (time based)",
      version4: "v4 (random)",
      version7: "v7 (Unix timestamp based)",
      versionLabel: "UUID version:",
      uppercase: "Uppercase",
      hyphens: "Include hyphens",
      countLabel: "Count:",
      generate: "Generate",
      copy: "Copy",
      outputPlaceholder: "Generated UUIDs appear here",
      copied: "Copied",
      copyFailed: "Copy failed: {msg}",
    }

export default { zh, en }
