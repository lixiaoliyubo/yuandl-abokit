/**
 * jwtVerify 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 🔴 **utils 层用 `translate()`**：`utils/jwt.ts` 不是组件，拿不到响应式 locale，
 *    所以错误 / 原因文案用 `translate('pages.jwtVerify.errors.*')` 生成快照
 *    （与 `utils/csvJson.ts` / `utils/httpHeaders.ts` 同一套路）。
 *    视图里那些需要随语言刷新的地方（声明检查表）由视图自己重算。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  // ---- 顶部输入 ----
  tokenLabel: "Token",
  tokenPlaceholder: "粘贴 JWT（可带 Bearer 前缀）",
  segmentCount: "{count} 段",
  keyLabel: "密钥 / 公钥",
  keyPlaceholderHmac: "对称密钥（HS256 至少 32 字节、HS384 48、HS512 64）",
  keyPlaceholderAsym: "PEM 公钥（-----BEGIN PUBLIC KEY-----）或 JWK / JWKS JSON",

  // ---- 页签 ----
  tabVerify: "验签",
  tabSign: "签发 / 加密",

  // ---- 验签操作区 ----
  algLabel: "算法",
  algPlaceholder: "用头部 alg",
  clockSkewLabel: "允许时钟偏移",
  secondsUnit: "秒",
  paste: "粘贴",
  buildDemo: "生成演示",
  clear: "清空",
  openIssuer: "签发器",
  verify: "验证签名",
  expectedIss: "期望 iss",
  expectedAud: "期望 aud",
  leaveBlankToSkip: "留空则不校验",

  // ---- 结论条 ----
  verdictOk: "通过",
  verdictPartial: "部分通过",
  verdictFail: "不通过",
  verdictIdle: "待验证",
  modeSymmetric: "对称",
  modeAsymmetric: "非对称",
  copyPayload: "复制载荷",
  overallIdle: "等待输入 token",
  overallValid: "签名有效，声明正常",
  overallParsed: "内容已解出；填入密钥或公钥后可验证签名",
  overallClaimIssue: "签名通过，但声明有问题：{names}",

  // ---- 头部 / 载荷面板 ----
  headerTitle: "头部 Header",
  payloadTitle: "载荷 Payload",
  payloadNote: "声明检查不考虑签名",

  // ---- 头部要点 ----
  factKid: "密钥编号 —— 验签时要按它选公钥",
  factTyp: "令牌类型",
  factAlgNone: "⚠️ 未签名！生产环境应拒绝",
  factEmbeddedKey: "⚠️ 头部自带密钥 —— 历史上有伪造攻击，不要无条件信任",
  factEmbeddedKeyValue: "内嵌密钥",

  // ---- 声明检查表 ----
  claimsTitle: "声明检查",
  claimsNote: "时间按本机时区显示",
  colClaim: "声明",
  colStatus: "状态",
  colValue: "值",
  colMessage: "说明",
  statusOk: "正常",
  statusWarn: "注意",
  statusFail: "异常",
  statusAbsent: "缺失",

  // ---- 空状态 ----
  emptyDescription: "粘贴 token 后，头部/载荷与声明检查会立即显示；验签需要密钥或公钥",
  emptyHint: "对称（HS*）用密钥；非对称（RS* / PS* / ES*）用 PEM 公钥或 JWKS 里的单个 JWK。只解内容不验签时，密钥留空即可。",

  // ---- 签发操作区 ----
  signAlgLabel: "签名算法",
  keyLengthHint: "密钥需 ≥ {required} 字节，当前 {current} 字节",
  pullPayload: "取当前 token 负载",
  createToken: "创建 Token",
  shortKeyTitle: "密钥长度不足",
  shortKeyDesc: "{alg} 要求密钥至少 {required} 字节，当前 {current} 字节，签名会直接失败。",
  signPayloadTitle: "负载 Payload（签名时 nbf / exp / iat 会自动补上，exp = 当前 + 1 小时）",
  mustBeJsonObject: "必须是 JSON 对象",
  resultTitle: "生成结果",
  copyToken: "复制令牌",
  resultEmpty: "点「创建 Token」后，结果会写回上方输入框并显示在这里",

  // ---- 提示消息 ----
  needToken: "请先粘贴 token",
  needKey: "请填入密钥（HS）或公钥（PEM / JWK）",
  keySourceHmac: "对称密钥（ASCII）",
  signValid: "签名有效",
  verifyFailed: "验签失败：{msg}",
  payloadTaken: "已取当前 token 的负载",
  tokenUnparsable: "当前 token 无法解析，先粘贴一个合法 token",
  needPayload: "请先填写负载（Payload）",
  needSecret: "请填写密钥",
  tokenCreated: "已生成令牌并填入上方输入框，可直接验证签名",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  readClipboardFailed: "读取剪贴板失败：{msg}",
  demoGenerated: "已生成一对 RSA 公钥 + 一个 HS256 演示 token；验签请把算法改成 HS256 并换对称密钥",
  generateFailed: "生成失败：{msg}",
  payloadLabel: "载荷",
  tokenLabelForCopy: "令牌",

  // ---- 错误与原因（utils/jwt.ts 通过 translate() 使用）----
  errors: {
    tokenEmpty: "令牌为空",
    tokenSegments: "令牌应为 3 段（header.payload.signature），当前为 {count} 段",
    decodeFailed: "无法解码令牌内容：{msg}",
    unsupportedAlg: "不支持的签名算法 {alg}（本页只支持 HS256 / HS384 / HS512）",
    keyTooShort: "密钥长度不足：{alg} 需要至少 {required} 字节，当前 {current} 字节",
    noSignature: "令牌没有签名段",
    signatureMismatch: "签名不匹配",
    verifyFailed: "验签失败：{msg}",
    missingExp: "缺少过期时间声明（exp）",
    expired: "令牌已过期（exp = {exp}）",
    notYetValid: "令牌尚未生效（nbf = {nbf}）",
    asymmetricRequired: "当前算法 {alg} 需要非对称密钥，本页只支持对称密钥（HS256 / HS384 / HS512）",
    asymmetricKeyLength: "当前算法 {alg} 需要至少 {required} 位的密钥",
    payloadNotObject: "负载必须是一个 JSON 对象",
    payloadInvalidJson: "负载不是合法 JSON：{msg}",
    invalidPem: "不是合法的 PEM（缺少 -----BEGIN ... ----- 头尾）",
    notAsymmetricAlg: "算法 {alg} 不是非对称算法（支持 {supported}）",
    unsupportedJwk: "不支持的 JWK 类型 {kty}（需要 RSA 的 n/e 或 EC 的 x/y/crv）",
    publicKeyImportFailed: "公钥导入失败：{msg}",
    asymSignatureMismatch: "签名不匹配（公钥与私钥不是一对，或内容被改过）",
    asymVerifyFailed: "验签异常：{msg}",
  },

  // ---- 密钥来源描述 ----
  keySources: {
    jwkRsa: "JWK（RSA，kid={kid}）",
    jwkEc: "JWK（EC {crv}）",
    pem: "PEM {label}",
  },

  // ---- 声明检查说明（utils/jwt.ts 通过 translate() 使用）----
  claimMessages: {
    expired: "已过期 {delta}",
    expiresIn: "还有 {delta} 才过期",
    noExpiry: "没有过期时间（永不过期，生产环境不建议）",
    notYetValid: "尚未生效，还要等 {delta}",
    effective: "已生效",
    issuedInFuture: "签发时间在未来 {delta}",
    issuedAgo: "签发于 {delta} 前",
    matchesExpected: "与期望一致",
    expectIssuer: "期望 {value}",
    issuer: "签发者",
    expectAudience: "期望包含 {value}",
    audience: "受众",
    subject: "主体（通常是用户 id）",
  },

  // ---- 时长（utils/jwt.ts 通过 translate() 使用）----
  durations: {
    seconds: "{count} 秒",
    minutes: "{count} 分钟",
    hours: "{count} 小时",
    days: "{count} 天",
  },
  demoAccount: '演示账号',
} as const

const en: PageMessages<typeof zh> = {

  tokenLabel: "Token",
  tokenPlaceholder: "Paste a JWT (a Bearer prefix is allowed)",
  segmentCount: "{count} segments",
  keyLabel: "Secret / public key",
  keyPlaceholderHmac: "Symmetric secret (HS256 needs at least 32 bytes, HS384 48, HS512 64)",
  keyPlaceholderAsym: "PEM public key (-----BEGIN PUBLIC KEY-----) or JWK / JWKS JSON",

  tabVerify: "Verify",
  tabSign: "Sign",

  algLabel: "Algorithm",
  algPlaceholder: "Use the header alg",
  clockSkewLabel: "Allowed clock skew",
  secondsUnit: "seconds",
  paste: "Paste",
  buildDemo: "Build demo",
  clear: "Clear",
  openIssuer: "Issuer",
  verify: "Verify signature",
  expectedIss: "Expected iss",
  expectedAud: "Expected aud",
  leaveBlankToSkip: "Leave blank to skip",

  verdictOk: "Passed",
  verdictPartial: "Partly passed",
  verdictFail: "Failed",
  verdictIdle: "Not verified yet",
  modeSymmetric: "Symmetric",
  modeAsymmetric: "Asymmetric",
  copyPayload: "Copy payload",
  overallIdle: "Waiting for a token",
  overallValid: "Signature is valid and the claims look fine",
  overallParsed: "Contents decoded — add a secret or public key to verify the signature",
  overallClaimIssue: "The signature is valid, but these claims are not: {names}",

  headerTitle: "Header",
  payloadTitle: "Payload",
  payloadNote: "Claim checks ignore the signature",

  factKid: "Key ID — pick the public key by it when verifying",
  factTyp: "Token type",
  factAlgNone: "⚠️ Not signed! Production should reject it",
  factEmbeddedKey: "⚠️ The header carries its own key — there have been forgery attacks, do not trust it blindly",
  factEmbeddedKeyValue: "Embedded key",

  claimsTitle: "Claim checks",
  claimsNote: "Times are shown in the local time zone",
  colClaim: "Claim",
  colStatus: "Status",
  colValue: "Value",
  colMessage: "Notes",
  statusOk: "OK",
  statusWarn: "Warning",
  statusFail: "Problem",
  statusAbsent: "Missing",

  emptyDescription: "Paste a token and the header, payload and claim checks appear immediately; verifying the signature needs a secret or public key",
  emptyHint: "Symmetric (HS*) uses a secret; asymmetric (RS* / PS* / ES*) uses a PEM public key or a single JWK from a JWKS. To decode the contents without verifying, leave the key blank.",

  signAlgLabel: "Signing algorithm",
  keyLengthHint: "The secret needs ≥ {required} bytes, currently {current} bytes",
  pullPayload: "Take the payload of the current token",
  createToken: "Create token",
  shortKeyTitle: "The secret is too short",
  shortKeyDesc: "{alg} requires at least {required} bytes, currently {current} bytes — signing will fail outright.",
  signPayloadTitle: "Payload (nbf / exp / iat are filled in automatically while signing, exp = now + 1 hour)",
  mustBeJsonObject: "Must be a JSON object",
  resultTitle: "Result",
  copyToken: "Copy token",
  resultEmpty: "After clicking \"Create token\" the result is written back into the input above and shown here",

  needToken: "Paste a token first",
  needKey: "Enter a secret (HS) or a public key (PEM / JWK)",
  keySourceHmac: "Symmetric secret (ASCII)",
  signValid: "The signature is valid",
  verifyFailed: "Verification failed: {msg}",
  payloadTaken: "Took the payload of the current token",
  tokenUnparsable: "The current token cannot be parsed — paste a valid token first",
  needPayload: "Fill in the payload first",
  needSecret: "Fill in the secret",
  tokenCreated: "The token has been generated and written into the input above — you can verify it right away",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  readClipboardFailed: "Failed to read the clipboard: {msg}",
  demoGenerated: "Generated an RSA public key pair and an HS256 demo token; to verify it, switch the algorithm to HS256 and use a symmetric secret",
  generateFailed: "Generation failed: {msg}",
  payloadLabel: "Payload",
  tokenLabelForCopy: "Token",

  errors: {
    tokenEmpty: "The token is empty",
    tokenSegments: "A token must have 3 segments (header.payload.signature), this one has {count}",
    decodeFailed: "Cannot decode the token contents: {msg}",
    unsupportedAlg: "Unsupported signing algorithm {alg} (this page supports HS256 / HS384 / HS512 only)",
    keyTooShort: "The secret is too short: {alg} needs at least {required} bytes, currently {current} bytes",
    noSignature: "The token has no signature segment",
    signatureMismatch: "The signature does not match",
    verifyFailed: "Verification failed: {msg}",
    missingExp: "The expiry claim (exp) is missing",
    expired: "The token has expired (exp = {exp})",
    notYetValid: "The token is not valid yet (nbf = {nbf})",
    asymmetricRequired: "The algorithm {alg} needs an asymmetric key, but this page supports symmetric secrets only (HS256 / HS384 / HS512)",
    asymmetricKeyLength: "The algorithm {alg} needs a secret of at least {required} bits",
    payloadNotObject: "The payload must be a JSON object",
    payloadInvalidJson: "The payload is not valid JSON: {msg}",
    invalidPem: "Not a valid PEM (the -----BEGIN ... ----- header and footer are missing)",
    notAsymmetricAlg: "The algorithm {alg} is not an asymmetric algorithm (supported: {supported})",
    unsupportedJwk: "Unsupported JWK type {kty} (RSA needs n/e, EC needs x/y/crv)",
    publicKeyImportFailed: "Failed to import the public key: {msg}",
    asymSignatureMismatch: "The signature does not match (the public key and private key are not a pair, or the content was changed)",
    asymVerifyFailed: "Verification raised an exception: {msg}",
  },

  keySources: {
    jwkRsa: "JWK (RSA, kid={kid})",
    jwkEc: "JWK (EC {crv})",
    pem: "PEM {label}",
  },

  claimMessages: {
    expired: "Expired {delta} ago",
    expiresIn: "Expires in {delta}",
    noExpiry: "No expiry time (never expires — not recommended in production)",
    notYetValid: "Not valid yet — wait another {delta}",
    effective: "Already in effect",
    issuedInFuture: "Issued {delta} in the future",
    issuedAgo: "Issued {delta} ago",
    matchesExpected: "Matches the expectation",
    expectIssuer: "Expected {value}",
    issuer: "Issuer",
    expectAudience: "Expected to contain {value}",
    audience: "Audience",
    subject: "Subject (usually the user id)",
  },

  durations: {
    seconds: "{count} seconds",
    minutes: "{count} minutes",
    hours: "{count} hours",
    days: "{count} days",
  },
  demoAccount: 'demo account',
}

export default { zh, en }
