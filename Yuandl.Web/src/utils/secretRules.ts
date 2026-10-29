/**
 * 敏感信息扫描的规则目录（前端展示用）
 * ----------------------------------------------------------------------------
 * **匹配逻辑在宿主**（`SecretScanService` 的正则表），这里只放「怎么展示」：
 * 规则 id、严重级、分组。之所以不把正则也放前端，是因为扫描要在宿主侧的
 * 流式 IO 上做（大目录、编码探测、二进制判定都在那边），前端拿到的只有
 * `ruleId` —— 两边唯一的契约就是这串 id。
 *
 * 🔴 **加规则要两边一起改**：宿主 `SecretScanService.Rules` 加规则 + 这里补展示信息。
 * 忘补也不会崩：`ruleMeta()` 对未知 id 返回兜底信息（直接显示 id），
 * 只是界面上会少一句说明。
 */

/** 规则严重级 */
export type SecretSeverity = 'high' | 'medium' | 'low'

/** 规则分组（用于界面分组与排序） */
export type SecretRuleGroup = 'cloud' | 'generic' | 'entropy'

/** 一条规则的展示信息 */
export interface SecretRuleMeta {
  /** 规则 id（宿主返回的就是它） */
  id: string
  /** 严重级 */
  severity: SecretSeverity
  /** 分组 */
  group: SecretRuleGroup
}

/** 规则目录（顺序即界面显示顺序） */
export const SECRET_RULES: SecretRuleMeta[] = [
  { id: 'awsAccessKeyId', severity: 'high', group: 'cloud' },
  { id: 'awsSecretKey', severity: 'high', group: 'cloud' },
  { id: 'aliyunAccessKey', severity: 'high', group: 'cloud' },
  { id: 'tencentSecretId', severity: 'high', group: 'cloud' },
  { id: 'googleApiKey', severity: 'high', group: 'cloud' },
  { id: 'azureAccountKey', severity: 'high', group: 'cloud' },
  { id: 'githubToken', severity: 'high', group: 'cloud' },
  { id: 'githubFineGrained', severity: 'high', group: 'cloud' },
  { id: 'gitlabToken', severity: 'high', group: 'cloud' },
  { id: 'npmToken', severity: 'high', group: 'cloud' },
  { id: 'slackToken', severity: 'high', group: 'cloud' },
  { id: 'stripeKey', severity: 'high', group: 'cloud' },
  { id: 'openAiKey', severity: 'high', group: 'cloud' },
  { id: 'sendGridKey', severity: 'high', group: 'cloud' },
  { id: 'wechatAppSecret', severity: 'high', group: 'cloud' },
  { id: 'privateKeyBlock', severity: 'high', group: 'generic' },
  { id: 'dbUrlPassword', severity: 'high', group: 'generic' },
  { id: 'connStringPassword', severity: 'high', group: 'generic' },
  { id: 'genericSecret', severity: 'medium', group: 'generic' },
  { id: 'bearerToken', severity: 'medium', group: 'generic' },
  { id: 'jwtToken', severity: 'medium', group: 'generic' },
  { id: 'highEntropy', severity: 'medium', group: 'entropy' },
]

/** 按 id 取规则信息（未知 id 返回兜底） */
export function ruleMeta(id: string): SecretRuleMeta {
  return (
    SECRET_RULES.find((rule) => rule.id === id) ?? {
      id,
      severity: 'medium',
      group: 'generic',
    }
  )
}

/** 严重级 → Element Plus 标签类型 */
export function severityTagType(severity: SecretSeverity): 'danger' | 'warning' | 'info' {
  if (severity === 'high') {
    return 'danger'
  }

  return severity === 'medium' ? 'warning' : 'info'
}
