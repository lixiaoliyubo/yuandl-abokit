// 数字进制转换 —— 算法单测
//
// 直接加载前端实现 `Yuandl.Web/src/utils/numberBase.ts`（Node 22.6+ 的类型剥离），
// 但**期望值全部手算**（按旧工程 C# 语义逐位推演），不引用被测代码的任何输出，
// 否则就是把实现和自己比一遍，测不出偏差。
//
// 运行：
//   node --experimental-strip-types tools/test-number-base.mjs
//
// ⚠️ 类型剥离要求 .ts 只用「可擦除」语法（无 enum / 无 namespace / 无参数属性）。
//    numberBase.ts 只用了 interface + type，故可直接加载。

import {
  ADVANCED_FORMATS,
  BINARY,
  DECIMAL,
  HEXADECIMAL,
  OCTAL,
  RFC4648_BASE16,
  RFC4648_BASE32,
  RFC4648_BASE32_EXT_HEX,
  RFC4648_BASE64,
  RFC4648_BASE64_URL,
  bigintToBase,
  buildCustomFormat,
  formatNumberString,
  removeFormatting,
  stringToBase,
} from '../Yuandl.Web/src/utils/numberBase.ts'

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

function checkThrows(name, fn) {
  try {
    const value = fn()
    failures.push(`${name}\n     期望抛错，实际返回 ${JSON.stringify(value)}`)
  } catch {
    passed += 1
  }
}

/* ------------------------------------------------------------------ */
/* 1. removeFormatting                                                 */
/* ------------------------------------------------------------------ */

check('去格式化：空格 + 逗号', removeFormatting(' 1,234,567 '), '1234567')
check('去格式化：制表/换行', removeFormatting('1111\t0000\n'), '11110000')
check('去格式化：空串', removeFormatting(''), '')
check('去格式化：纯空白→空串', removeFormatting('   '), '')
check('去格式化：null', removeFormatting(null), '')

/* ------------------------------------------------------------------ */
/* 2. stringToBase —— 各进制解析                                        */
/* ------------------------------------------------------------------ */

check('十进制解析 255', stringToBase('255', DECIMAL), 255n)
check('十六进制解析 FF', stringToBase('FF', HEXADECIMAL), 255n)
check('十六进制解析小写 ff（允许格式化→大小写不敏感）', stringToBase('ff', HEXADECIMAL), 255n)
check('八进制解析 777', stringToBase('777', OCTAL), 511n)
check('二进制解析 1010', stringToBase('1010', BINARY), 10n)
check('带分组输入 "1111 1111"', stringToBase('1111 1111', BINARY), 255n)
check('带逗号十进制 "1,234,567"', stringToBase('1,234,567', DECIMAL), 1234567n)
check('前导加号 "+42"', stringToBase('+42', DECIMAL), 42n)
check('负数 "-42"', stringToBase('-42', DECIMAL), -42n)
check('空输入返回 null', stringToBase('', DECIMAL), null)
check('纯空白返回 null', stringToBase('   ', DECIMAL), null)

checkThrows('非十进制负数应报错', () => stringToBase('-1', HEXADECIMAL))
checkThrows('非法字符 G（十六进制）应报错', () => stringToBase('G', HEXADECIMAL))
checkThrows('非法字符 8（八进制）应报错', () => stringToBase('8', OCTAL))
checkThrows('非法字符 2（二进制）应报错', () => stringToBase('2', BINARY))
checkThrows(
  '十进制溢出应报错',
  () => stringToBase('99999999999999999999999999', DECIMAL),
)

/* ------------------------------------------------------------------ */
/* 3. bigintToBase —— 各进制输出（含分组格式化）                        */
/* ------------------------------------------------------------------ */

// 十六进制 groupSize=4，分隔符空格；从低位往高位每 4 位插一次
check('255 → hex（不格式化）', bigintToBase(255n, HEXADECIMAL, false), 'FF')
check('255 → hex（格式化，2 位不足一组）', bigintToBase(255n, HEXADECIMAL, true), 'FF')
check(
  '0x12345678 → hex（格式化）',
  bigintToBase(0x12345678n, HEXADECIMAL, true),
  '1234 5678',
)
check('八进制 groupSize=3，分隔符空格', bigintToBase(512n, OCTAL, true), '1 000')
check('八进制不格式化', bigintToBase(512n, OCTAL, false), '1000')

// 十进制 groupSize=3，分隔符逗号
check('1234567 → 十进制（格式化）', bigintToBase(1234567n, DECIMAL, true), '1,234,567')
check('1234567 → 十进制（不格式化）', bigintToBase(1234567n, DECIMAL, false), '1234567')
check('负数十进制保留符号', bigintToBase(-1n, DECIMAL, true), '-1')
check('负数十进制（-1234567）', bigintToBase(-1234567n, DECIMAL, true), '-1,234,567')

// 二进制：**总是**左补 0 到 4 的整数倍（与是否格式化无关）
check('5 → 二进制（格式化）补零', bigintToBase(5n, BINARY, true), '0101')
check('5 → 二进制（不格式化）同样补零', bigintToBase(5n, BINARY, false), '0101')
check('255 → 二进制（格式化）', bigintToBase(255n, BINARY, true), '1111 1111')
check('255 → 二进制（不格式化）', bigintToBase(255n, BINARY, false), '11111111')
check('0 → 二进制', bigintToBase(0n, BINARY, true), '0000')

// 非十进制负数走 64 位补码
check('-1 → hex（64 位补码）', bigintToBase(-1n, HEXADECIMAL, false), 'FFFFFFFFFFFFFFFF')
check(
  '-1 → hex（格式化，每 4 位一组）',
  bigintToBase(-1n, HEXADECIMAL, true),
  'FFFF FFFF FFFF FFFF',
)
check('-1 → 二进制（64 位补码）', bigintToBase(-1n, BINARY, false), '1'.repeat(64))

/* ------------------------------------------------------------------ */
/* 4. formatNumberString —— 输入框失焦规整                              */
/* ------------------------------------------------------------------ */

check('格式化 "1234567" → 十进制', formatNumberString('1234567', DECIMAL), '1,234,567')
check('格式化 "0x 无效串" 前的去空格', formatNumberString('1,234', DECIMAL), '1,234')
check('格式化 "101" → 二进制补零', formatNumberString('101', BINARY), '0101')
check('已格式化输入保持幂等', formatNumberString('1,234,567', DECIMAL), '1,234,567')

/* ------------------------------------------------------------------ */
/* 5. RFC-4648 与自定义字典                                            */
/* ------------------------------------------------------------------ */

// 255 = 7*32 + 31 → Base32 字典下标 7='H'、31='7' → "H7"
check('255 → RFC4648 Base32', bigintToBase(255n, RFC4648_BASE32, false), 'H7')
check('255 → RFC4648 Base32 ExtHex（下标 7="7"）',
  bigintToBase(255n, RFC4648_BASE32_EXT_HEX, false), '7V')
// 255 = 3*64 + 63 → Base64 字典下标 3='D'、63='/' → "D/"
check('255 → RFC4648 Base64', bigintToBase(255n, RFC4648_BASE64, false), 'D/')
check('255 → RFC4648 Base64Url（下标 63="_"）',
  bigintToBase(255n, RFC4648_BASE64_URL, false), 'D_')
check('255 → RFC4648 Base16', bigintToBase(255n, RFC4648_BASE16, false), 'FF')

// 往返：Base16 → Base64 → 十进制
{
  const value = stringToBase(bigintToBase(255n, RFC4648_BASE16, false), RFC4648_BASE16)
  check('往返 Base16 解析还原 255', value, 255n)
  check('往返再转十进制', bigintToBase(value, DECIMAL, false), '255')
}

// 自定义字典：基数 = 字典长度
{
  const custom = buildCustomFormat(ADVANCED_FORMATS[5], '0123')
  check('自定义字典基数 = 长度', custom.baseNumber, 4)
  check('自定义字典 10 → base4', bigintToBase(10n, custom, false), '22')
  check('自定义字典解析 "22" → 10', stringToBase('22', custom), 10n)
}
{
  // 全小写字典 → allowsFormatting=true → 输出转大写、解析大小写不敏感
  // （旧版 `NumberBaseDictionary` 的隐式转换：`dict.All(c => char.IsLower(c))`）
  const lower = buildCustomFormat(ADVANCED_FORMATS[5], 'abcdef')
  check('全小写字典基数 = 6', lower.baseNumber, 6)
  check('全小写字典 1 → "b"，输出转大写', bigintToBase(1n, lower, false), 'B')
  check('全小写字典解析 "B" → 1（大小写不敏感）', stringToBase('B', lower), 1n)
  check('全小写字典解析 "b" → 1', stringToBase('b', lower), 1n)
}
checkThrows('自定义字典长度 < 2 应报错', () => buildCustomFormat(ADVANCED_FORMATS[5], 'A'))
{
  // 旧版 builder 不把"源格式基数"带过去（基数恒等于字典长度），故短字典必须合法
  const short = buildCustomFormat(ADVANCED_FORMATS[5], '01')
  check('两位字典合法，基数 = 2', short.baseNumber, 2)
  check('两位字典 3 → base2', bigintToBase(3n, short, false), '11')
}

/* ------------------------------------------------------------------ */
/* 6. 边界：与旧版 long.MaxValue 一致                                  */
/* ------------------------------------------------------------------ */

check(
  'long.MaxValue 可解析',
  stringToBase('9223372036854775807', DECIMAL),
  9223372036854775807n,
)
check(
  'long.MaxValue 十进制输出',
  bigintToBase(9223372036854775807n, DECIMAL, false),
  '9223372036854775807',
)
checkThrows(
  'long.MaxValue + 1 应溢出',
  () => stringToBase('9223372036854775808', DECIMAL),
)
// 负数侧单独取界：允许 |long.MinValue|
check(
  'long.MinValue 可解析',
  stringToBase('-9223372036854775808', DECIMAL),
  -9223372036854775808n,
)
checkThrows(
  'long.MinValue - 1 应溢出',
  () => stringToBase('-9223372036854775809', DECIMAL),
)
checkThrows('64 位无符号溢出应报错', () => stringToBase('1'.repeat(65), BINARY))
check(
  '64 位全 1 可解析',
  stringToBase('1'.repeat(64), BINARY),
  18446744073709551615n,
)

/* ------------------------------------------------------------------ */
/* 汇总                                                                */
/* ------------------------------------------------------------------ */

if (failures.length === 0) {
  console.log(`\n✅ 数字进制转换单测全部通过（${passed} 项）\n`)
  process.exit(0)
} else {
  console.log(`\n❌ 数字进制转换单测：${passed} 项通过，${failures.length} 项失败\n`)
  for (const item of failures) {
    console.log(`  • ${item}`)
  }
  console.log('')
  process.exit(1)
}
