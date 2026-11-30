## 改动摘要

<!-- 用一两句话说明改了什么、为什么改 -->

## 关联 Issue

<!-- 例如：Closes #123 -->

## 改动类型

- [ ] 新工具页
- [ ] 缺陷修复
- [ ] 文档
- [ ] 宿主 / 系统能力
- [ ] 工程化 / 依赖升级

## 验证

<!-- 列出实际跑过的命令和结果 -->

- [ ] `npm run gate:all`
- [ ] `npm run type-check`（或 `npm run build`）
- [ ] `dotnet test src/Yuandl.DevTools.sln`（涉及 C# 时）
- [ ] UI 变更已附截图

## 检查清单

- [ ] 新增页面已完成四件套：view / locale / router / menu
- [ ] 未提交真实 `appsettings.json`、证书或令牌
- [ ] 未包含本机绝对路径等私有信息
- [ ] 依赖变更已更新 [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)
- [ ] 未改动发版流水线中的配置脱敏断言
