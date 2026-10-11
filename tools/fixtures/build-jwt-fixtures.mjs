/**
 * JWT 夹具生成器
 * ----------------------------------------------------------------------------
 * 用 Node 内置 `crypto` 的 HMAC 生成**真实**的 HS256/384/512 令牌，供
 * `tools/oracle-jwt` 产出基准。
 *
 * ⚠️ 两条必须记住的约束（都踩过）：
 *   ① 不要手写 base64url —— 用 `Buffer.toString('base64url')`；
 *   ② **exp 要用远期时间戳**，否则夹具会随时间"熟透"变成过期令牌，
 *      导致"应该通过"的用例集体变成"已过期"（第一次就踩了，全部 valid=false）。
 *
 * 运行：node tools/fixtures/build-jwt-fixtures.mjs
 */

import { createHmac } from 'node:crypto'
import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))

const b64u = (value) => Buffer.from(value, 'utf8').toString('base64url')

/** 造一个真实签名的 JWT（负载可给对象或**原始 JSON 字符串**） */
function sign(header, payload, secret, alg = 'HS256') {
  const payloadJson = typeof payload === 'string' ? payload : JSON.stringify(payload)
  const hash = { HS256: 'sha256', HS384: 'sha384', HS512: 'sha512' }[alg]
  const head = b64u(JSON.stringify(header))
  const body = b64u(payloadJson)
  const signingInput = `${head}.${body}`
  const signature = createHmac(hash, Buffer.from(secret, 'ascii')).update(signingInput).digest('base64url')
  return `${signingInput}.${signature}`
}

const DEFAULT_SECRET = 'your-256-bit-secret' // 19 字节 —— 旧 VM 默认值（对 HS256 太短！）
const LONG_SECRET = 'a-256-bit-secret-that-is-long-enough!!' // 37 字节，够 HS256
const HS384_SECRET = 'a'.repeat(48)
const HS512_SECRET = 'b'.repeat(64)

// ⚠️ exp/nbf 必须**小于 2^31-1（2147483647，即 2038-01-19）**：
//    `JwtPayload.Exp` 在 IdentityModel 6.x 里是 `int?`，超出 int 范围会被**静默丢弃**，
//    导致 `ValidateLifetime` 报 "The token is missing an Expiration Time"。
//    实测：exp=4102444800（2100 年）→ 判为"无过期时间"；exp=1000000000 → 正确判为已过期。
const FUTURE_EXP = 2000000000 // 2033-05-18 —— int 范围内，能长期保持"未过期"
const BEYOND_INT_EXP = 3000000000 // 2065 年 —— 超出 int 范围，会被丢弃（专门用来钉住这个边界）
const PAST_EXP = 1000000000 //   2001-09-09

const fixtures = []
const push = (item) => fixtures.push(item)

/* ---------------------------------------------------------------- 解析 / 校验 */

// 1. VM 里的默认令牌：密钥太短(19B) + 已过期 → 旧版必然判无效
push({ name: 'vm-default', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: '1234567890', family_name: 'John Doe', jti: '1516239022', nbf: 1725978507, exp: 1725982107, iat: 1725978507 }, DEFAULT_SECRET), secret: DEFAULT_SECRET, alg: 'HS256' })

// 2~4. 密钥够长 + 未过期 → 应该通过
push({ name: 'hs256-valid', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: 'hs256', exp: FUTURE_EXP, iat: PAST_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })
push({ name: 'hs384-valid', token: sign({ alg: 'HS384', typ: 'JWT' }, { sub: 'hs384', exp: FUTURE_EXP }, HS384_SECRET, 'HS384'), secret: HS384_SECRET, alg: 'HS384' })
push({ name: 'hs512-valid', token: sign({ alg: 'HS512', typ: 'JWT' }, { sub: 'hs512', exp: FUTURE_EXP }, HS512_SECRET, 'HS512'), secret: HS512_SECRET, alg: 'HS512' })

// 5. 令牌本身没问题，但填的密钥太短 → 旧版抛 IDX10720 → 判无效
push({ name: 'key-too-short', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: 'x', exp: FUTURE_EXP }, LONG_SECRET), secret: DEFAULT_SECRET, alg: 'HS256' })

// 6. 中文 / 转义敏感字符（验 Newtonsoft 的 JSON 输出转义风格）
push({ name: 'unicode-claims', token: sign({ alg: 'HS256', typ: 'JWT' }, { name: '张三', city: '北京', note: '引号"单引号\'反斜杠\\换行\n制表\t', emoji: '🎉', exp: FUTURE_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 7. 嵌套对象与数组
push({ name: 'nested-claims', token: sign({ alg: 'HS256', typ: 'JWT' }, { user: { id: 7, roles: ['admin', 'ops'] }, tags: [], meta: { nested: { deep: true } }, exp: FUTURE_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 8. 各种标量类型
push({ name: 'scalar-types', token: sign({ alg: 'HS256', typ: 'JWT' }, { int: 42, neg: -7, zero: 0, float: 1.5, boolTrue: true, boolFalse: false, nil: null, str: 'text', exp: FUTURE_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 9. 超过 2^53 的整数（JS Number 精度边界）
push({ name: 'big-integers', token: sign({ alg: 'HS256', typ: 'JWT' }, { safe: 9007199254740991, unsafe: 9007199254740993, huge: 123456789012345678901234567890, exp: FUTURE_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 9b. 极端数字格式（钉住 Newtonsoft 与 JS 在科学计数法上的差异）
push({ name: 'number-formats', token: sign({ alg: 'HS256', typ: 'JWT' }, { e15: 1e15, e16: 1e16, e21: 1e21, en4: 1e-4, en5: 1e-5, en7: 1e-7, frac: 1 / 3, maxInt: 2147483647, maxLong: 9223372036854775807, tiny: 1e-300, hugeFloat: 1.7976931348623157e308, exp: FUTURE_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 10. 已过期（签名有效，exp 在过去）
push({ name: 'expired', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: 'expired', exp: PAST_EXP, iat: 999999000 }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 11. 尚未生效（nbf 在未来，但仍在 int 范围内）
push({ name: 'not-yet-valid', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: 'future', nbf: 2000000000, exp: 2000003600 }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 11b. exp 超出 int 范围（> 2038-01-19）→ 被静默丢弃，判为"缺少过期时间"
push({ name: 'exp-beyond-2038', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: 'far', exp: BEYOND_INT_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 12. 无 exp/nbf（ValidateLifetime 对缺失 exp 放行）
push({ name: 'no-exp', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: 'no-exp-claim' }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 13. 密钥不对 → 校验失败
push({ name: 'wrong-secret', token: sign({ alg: 'HS256', typ: 'JWT' }, { sub: 'x', exp: FUTURE_EXP }, LONG_SECRET), secret: 'the-wrong-secret-but-long-enough-ok', alg: 'HS256' })

// 14. 重复声明（JwtPayload 会合并成数组）—— 负载里同名键出现两次
push({ name: 'duplicate-claims', token: sign({ alg: 'HS256', typ: 'JWT' }, `{"role":"admin","role":"user","exp":${FUTURE_EXP}}`, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

// 15. alg=none（无签名段）
push({ name: 'alg-none', token: `${b64u(JSON.stringify({ alg: 'none', typ: 'JWT' }))}.${b64u(JSON.stringify({ sub: 'none', exp: FUTURE_EXP }))}.`, secret: LONG_SECRET, alg: 'none' })

// 16. 只有两段 → 解析失败
push({ name: 'two-parts', token: 'eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4In0', secret: LONG_SECRET, alg: 'HS256' })

// 17. 段数是三段但内容不是合法 JSON
push({ name: 'garbage-payload', token: 'eyJhbGciOiJIUzI1NiJ9.bm90LWpzb24.c2ln', secret: LONG_SECRET, alg: 'HS256' })

// 18. 空串
push({ name: 'empty', token: '', secret: LONG_SECRET, alg: '' })

// 19. 带自定义 header 字段
push({ name: 'extra-header', token: sign({ alg: 'HS256', typ: 'JWT', kid: 'key-1', cty: 'JWT' }, { sub: 'hdr', exp: FUTURE_EXP }, LONG_SECRET), secret: LONG_SECRET, alg: 'HS256' })

/* ---------------------------------------------------------------------- 生成 */

push({ name: 'create-hs256', kind: 'create', payload: '{\n  "sub": "1234567890",\n  "family_name": "John Doe",\n  "jti": "1516239022",\n  "nbf": 1725978507,\n  "exp": 1725982107,\n  "iat": 1725978507\n}', secret: LONG_SECRET, alg: 'HS256' })
push({ name: 'create-hs384', kind: 'create', payload: '{ "sub": "hs384" }', secret: HS384_SECRET, alg: 'HS384' })
push({ name: 'create-hs512', kind: 'create', payload: '{ "sub": "hs512" }', secret: HS512_SECRET, alg: 'HS512' })
push({ name: 'create-default-secret', kind: 'create', payload: '{ "sub": "1234567890" }', secret: DEFAULT_SECRET, alg: 'HS256' })
push({ name: 'create-short-key', kind: 'create', payload: '{ "sub": "short" }', secret: 'abc', alg: 'HS256' })
push({ name: 'create-scalar-payload', kind: 'create', payload: '{ "n": 42, "b": true, "s": "x" }', secret: LONG_SECRET, alg: 'HS256' })
push({ name: 'create-unicode', kind: 'create', payload: '{ "name": "李四", "note": "含\\"引号\\"" }', secret: LONG_SECRET, alg: 'HS256' })

/* -------------------------------------------------------------------- 算法清单 */

push({ name: 'algorithm-list', kind: 'algorithms' })

/* -------------------------------------------------------------------- 写出 */

const names = fixtures.map((item) => item.name)
const duplicated = names.filter((name, index) => names.indexOf(name) !== index)
if (duplicated.length > 0) {
  throw new Error(`夹具名重复：${duplicated.join(', ')}`)
}

writeFileSync(join(here, 'jwt.fixtures.json'), `${JSON.stringify(fixtures, null, 2)}\n`, 'utf8')
console.log(`已写出 ${fixtures.length} 条 JWT 夹具 → fixtures/jwt.fixtures.json`)
