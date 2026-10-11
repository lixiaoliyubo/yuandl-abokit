# JSON ↔ YAML：参考预言机

## 这是什么

把旧工程 `Yuandl.Extensions/Helpers/JsonYaml/` 下的 `YamlHelper` / `JsonHelper` / `Core/*.cs`
**原样**编译成一个控制台程序（依赖 YamlDotNet 16.1.3 + Newtonsoft.Json 13.0.3，版本与旧工程一致），
对同一批 fixtures 跑出基准，供前端实现比对。

验证入口是 `tools/test-json-yaml.mjs`。

## 与 `oracle-json2code` 的区别：这里比的是**语义**，不是字节

旧实现用 YamlDotNet，前端用 js-yaml —— 两个库在**风格**上必然不同
（`null` 写 `null` 还是留空、多行用 `|` 还是 `>`、标量加不加引号）。
所以基准比对的做法是：**把两边的输出都用同一个解析器读回来，做深度相等比对**
（顺序也算差异），并要求"语义不同的条目**恰好**落在白名单里"。

这样既能容忍风格差异，又不会漏掉真正的行为差异 —— 实测靠它抓到了旧实现的一个真 bug：
**JSON→YAML 会丢类型**。旧输出里字符串 `"123"` / `"true"` / `"null"` / `"~"` / `"100000"`
都不加引号，读回来变成了数字 / 布尔 / 空值。

## 为什么不复制旧源码

与 `oracle-json2code` 同理：`Oracle.csproj` 用 `Compile Include` **直接引用旧工程目录**，
保证"基准就是旧实现本人"。

| 属性 | 默认值 |
| --- | --- |
| `OldJsonYamlDir` | `E:\开发工具集\Yuandl.Extensions\Helpers\JsonYaml` |
| `OldEntityDir` | `E:\开发工具集\Yuandl.Entity\Enums` |

## 用法

```bash
# 重新生成基准（需要旧工程在本地 + 能访问 NuGet）
dotnet run --project tools/oracle-json-yaml -- \
  tools/fixtures/json-yaml.fixtures.json \
  tools/fixtures/json-yaml.reference.json

# 比对
node --experimental-strip-types tools/test-json-yaml.mjs
```

## 夹具怎么改

**不要**直接手改 `json-yaml.fixtures.json`。它由
`tools/fixtures/build-json-yaml-fixtures.mjs` 生成 —— 因为 YAML 输入里有大量换行，
写成 `'a:\n  b: 1'` 这种转义字符串极易出错。

> 本批第一次生成时，`person:\n  name:` 里的 `\n` 被中间层改写成了**字面 `/n`**，
> 结果三条完全合法的 YAML 被误判成"旧实现不支持嵌套映射"。
> 于是改用**模板字符串写真实换行**，并加了自检（换行是否被改写、夹具名是否重复）。

流程：

1. 改 `build-json-yaml-fixtures.mjs`；
2. `node tools/fixtures/build-json-yaml-fixtures.mjs`；
3. `dotnet run --project tools/oracle-json-yaml -- ...` 重新生成基准；
4. 跑比对脚本看差异。
