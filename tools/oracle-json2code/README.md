# JSON → 实体类代码：参考预言机

## 这是什么

把旧工程 `Yuandl.Extensions/Helpers/ConverterEntity/` 下的 7 个生成器（外加接口与工厂）
**原样**编译成一个控制台程序，对同一批 fixtures 跑出基准输出。

它的唯一用途是给前端实现 `Yuandl.Web/src/utils/jsonToCode.ts` 提供**逐字节比对基准** ——
验证入口是 `tools/test-json-to-code.mjs`。

## 为什么不复制旧源码

`Oracle.csproj` 用 `Compile Include` **直接引用旧工程目录**，而不是把 `.cs` 抄一份过来。
这样能保证"基准就是旧实现本人"，不会出现"抄错了但自己跟自己对得上"。

默认路径：

| 属性 | 默认值 |
| --- | --- |
| `OldExtensionsDir` | `E:\开发工具集\Yuandl.Extensions\Helpers\ConverterEntity` |
| `OldEntityDir` | `E:\开发工具集\Yuandl.Entity\Enums` |

旧工程换位置时用 `-p:` 覆盖。

只打桩了一个扩展方法：`Yuandl.Common.Helper.ConvertHelper.IsNullOrEmpty`（见 `Shim.cs`）。

> `InvariantGlobalization=true`：旧实现用 `char.ToUpper`，结果随当前区域变化
> （土耳其语会把 `i` 变成 `İ`）。这里锁成不变文化，与前端 JS 的 `toUpperCase`
> （同样与区域无关）保持一致。

## 用法

重新生成基准（需要旧工程在本地）：

```bash
dotnet run --project tools/oracle-json2code -- \
  tools/fixtures/json-to-code.fixtures.json \
  tools/fixtures/json-to-code.reference.json
```

跑比对：

```bash
node --experimental-strip-types tools/test-json-to-code.mjs
```

## 加夹具的流程

1. 往 `tools/fixtures/json-to-code.fixtures.json` 加一条 `{name, className, nameSpace, json}`；
2. 重跑上面的 `dotnet run` 重新生成基准；
3. 跑比对脚本看差异。

**加夹具是发现行为差异最有效的手段** —— 本次迁移靠它在写代码前就钉死了好几个反直觉的点：
成员行无注释时缩进是 8 空格、XML 里 `null` 输出 `<n></n>` 而空对象输出 `<n />`、
XML 根元素名非法时回退成紧凑单行、`+08` 偏移合法但 `+08:0` 非法……
