# SQL 格式化：参考预言机

## 这是什么

把旧工程 `Yuandl.Extensions/Helpers/SqlFormatter/` 整棵树（21 个文件 / 5251 行，
`Core` + 10 种方言）**原样**编译进来，对同一批 fixtures 跑出基准。

验证入口是 `tools/test-sql-format.mjs`。

> 这棵树**本身就是 npm 库 `sql-formatter` 的 C# 移植** ——
> `TokenType`、`Tokenizer`、`Formatter`、`InlineBlock`、`Indentation`、`Params`
> 与上游逐一对位，10 种方言的名单也一致。前端因此直接用上游 15.x，而不是再移植一遍。

## 判据：结构等价

上游与旧分支必然在排版和关键词大小写上不同，所以判据取：

> **去掉所有空白、并折叠大小写之后，两边必须完全相同。**

这条守的是"分词与排版结构一致"—— 格式化器的正确性所在。

另有一类差异无法用这条判据涵盖：**上游会校验方言语法**（把 MySQL 的反引号拿到
PostgreSQL 方言下会直接报错），而旧版照排不误。这类"旧版接受、新版拒绝"的组合
逐条登记在 `test-sql-format.mjs` 的 `REJECTED_BY_NEW` 里，且**不许过期**。

## 依赖

需要 NuGet 上的 `SqlLanguage.cs` / `IndentationEnum.cs` / `IndentationDisplayPair.cs`
（`SqlFormatterOptions` 的 `using` 指向 `Yuandl.Entity.ExtModels`，该命名空间必须存在）。

## 用法

```bash
node tools/fixtures/build-sql-fixtures.mjs
dotnet run --project tools/oracle-sql -- \
  tools/fixtures/sql.fixtures.json tools/fixtures/sql.reference.json

node --experimental-strip-types tools/test-sql-format.mjs
```

## 覆盖率

32 个夹具 × 10 种方言 × 3 种缩进 = 960 组。夹具覆盖：`SELECT` 全子句、多表连接、
子查询、`INSERT`/`UPDATE`/`DELETE`/`CREATE TABLE`/`CREATE INDEX`、CTE、`UNION`、
`CASE WHEN`、聚合与函数、窗口函数、注释、四种占位符写法、双引号/反引号/方括号标识符、
多语句、压缩输入、嵌套括号、操作符（`<>` `!=` `<=` `::` `||`）、Unicode、CRLF、空串、纯空白。
