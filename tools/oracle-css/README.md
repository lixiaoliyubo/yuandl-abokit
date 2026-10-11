# CSS 格式化 / 压缩：参考预言机

## 这是什么

把旧工程 `Yuandl.Extensions/Helpers/CssPageHelper.cs`（约 100 行纯正则）**原样**编译进来，
对同一批 fixtures 跑出基准。验证入口是 `tools/test-css-format.mjs`。

该文件只依赖 `System.Text.RegularExpressions`，没有任何其它依赖，因此预言机只有
一个 `Compile Include`。

## 判据：逐字节全等

CSS 这一批要求**逐字节一致**（实测 312/312）—— 算法是确定性的正则流水线，
没有"风格自由度"，任何差异都说明移植错了。

## 用法

```bash
# 重新生成夹具与基准
node tools/fixtures/build-css-fixtures.mjs
dotnet run --project tools/oracle-css -- \
  tools/fixtures/css.fixtures.json tools/fixtures/css.reference.json

# 比对
node --experimental-strip-types tools/test-css-format.mjs
```

## 覆盖率

24 个夹具 × 13 种调用组合（`Format` 的 8 种开关组合 + `Pack` 的 4 种 + `PackAdv`）= 312 组。
夹具覆盖：多规则、注释（行内/多行/只有注释）、`@media`/`@keyframes`/嵌套、
伪类、属性选择器、大写属性名、压缩输入、合并选择器、`!important`、`url()` 与 `content` 字符串、
CSS 变量与 `calc()`、空串、纯空白、空规则、连续分号、CRLF 输入。
