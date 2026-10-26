# i18n 迁移进度

> 最后更新：2026-10-26 23:12　|　由 `node tools/gen-progress.mjs` 生成，勿手工编辑

## 总览

| 指标 | 数值 |
| --- | --- |
| 页面总数 | 138 |
| 已迁移 | 138（100.0%）|
| 待迁移 | 0 |
| 已建词条命名空间 | 150 |

## 剩余页面清单

> 残留处数来自最近一次全量巡检（`tools/verify-i18n-migration.txt`）。
> 数值小 = 翻译量少，先做可以快速收尾。

| # | 页面 | 路由 | 残留处数 |
| --- | --- | --- | --- |

## 已迁移页面

1. `AdbView.vue`　2. `AndroidKeytoolView.vue`　3. `ApiClientView.vue`　4. `Base64ImageView.vue`　5. `Base64View.vue`　6. `BaseFamilyView.vue`　7. `BookmarkView.vue`　8. `CalendarView.vue`　9. `CertificateView.vue`　10. `CharCodeView.vue`　11. `ChatView.vue`　12. `CheatSheetView.vue`　13. `ClipboardManagerView.vue`　14. `CodeShotView.vue`　15. `ColorPickerView.vue`　16. `ColorView.vue`　17. `ConnStringView.vue`　18. `CronParserView.vue`　19. `CryptoToolboxView.vue`　20. `CssAnimView.vue`　21. `CssFormatView.vue`　22. `CssGradientView.vue`　23. `CssVarsView.vue`　24. `CsvJsonView.vue`　25. `DatabaseSyncView.vue`　26. `DateCalcView.vue`　27. `DbBrowseView.vue`　28. `DirectoryDiffView.vue`　29. `DiskUsageView.vue`　30. `DnsQueryView.vue`　31. `DuplicateFilesView.vue`　32. `EncodingDetectView.vue`　33. `EncodingFixView.vue`　34. `EnvVarsView.vue`　35. `ExifView.vue`　36. `FancyTextView.vue`　37. `FFConverterView.vue`　38. `FileSearchView.vue`　39. `FloatView.vue`　40. `FontZoomView.vue`　41. `FrontEnvDevView.vue`　42. `GifRecorderView.vue`　43. `GitCheatView.vue`　44. `GraphqlFormatView.vue`　45. `GzipCodecView.vue`　46. `HashGeneratorView.vue`　47. `HashListView.vue`　48. `HomeView.vue`　49. `HostBridgeView.vue`　50. `HostsEditorView.vue`　51. `HtmlCodecView.vue`　52. `HtmlSanitizeView.vue`　53. `HttpHeadersView.vue`　54. `HttpMessageView.vue`　55. `IcoConverterView.vue`　56. `IdPhotoView.vue`　57. `ImageCompressView.vue`　58. `ImageConvertView.vue`　59. `ImageMaskView.vue`　60. `ImageSpliceView.vue`　61. `IpCalcView.vue`　62. `IpLookupView.vue`　63. `JsFormatView.vue`　64. `JsonDiffView.vue`　65. `JsonFormatView.vue`　66. `JsonPathView.vue`　67. `JsonSchemaView.vue`　68. `JsonToCodeView.vue`　69. `JsonYamlView.vue`　70. `JunkCleanerView.vue`　71. `JwtVerifyView.vue`　72. `LinuxCheatView.vue`　73. `MarkdownEditorView.vue`　74. `MdTableView.vue`　75. `MimeTypeView.vue`　76. `MockServerView.vue`　77. `MouseKeyView.vue`　78. `MqttDebugView.vue`　79. `MusicView.vue`　80. `NineSliceView.vue`　81. `NotFoundView.vue`　82. `NumberBaseView.vue`　83. `OpenApiView.vue`　84. `PasswordGeneratorView.vue`　85. `PdfToolboxView.vue`　86. `PermissionCalcView.vue`　87. `PingView.vue`　88. `PinyinConvertView.vue`　89. `PomodoroView.vue`　90. `PortManagerView.vue`　91. `PortProxyView.vue`　92. `PortScanView.vue`　93. `PostalCodeView.vue`　94. `ProcessView.vue`　95. `QrBatchView.vue`　96. `QRCodeView.vue`　97. `RecorderView.vue`　98. `RegexCodegenView.vue`　99. `RegexMatchView.vue`　100. `RegexVizView.vue`　101. `RegistryScanView.vue`　102. `RemoteDesktopView.vue`　103. `ScaffoldView.vue`　104. `ScreenCutView.vue`　105. `SerialPortDebugView.vue`　106. `SettingsView.vue`　107. `ShortcutView.vue`　108. `SocketDebugView.vue`　109. `SoftManageView.vue`　110. `SqlDialectView.vue`　111. `SqlFormatView.vue`　112. `SshView.vue`　113. `StressTestView.vue`　114. `StringEscapeView.vue`　115. `StringUtilitiesToolView.vue`　116. `SvgToolView.vue`　117. `SystemToolView.vue`　118. `TextDiffView.vue`　119. `TextReplaceView.vue`　120. `TextSortView.vue`　121. `TextStatsView.vue`　122. `TextToSpeechView.vue`　123. `TimestampToolView.vue`　124. `UnifiedDiffView.vue`　125. `UnitConvertView.vue`　126. `UrlCodecView.vue`　127. `UrlParserView.vue`　128. `UuidGeneratorView.vue`　129. `WakeOnLanView.vue`　130. `WhoisView.vue`　131. `WinServicesView.vue`　132. `WinsOptimizerView.vue`　133. `WinStartupView.vue`　134. `WorldClockView.vue`　135. `WsDebugView.vue`　136. `XmlFormatView.vue`　137. `XmlJsonView.vue`　138. `YamlFormatView.vue`


---

## 常用命令

```bash
# 全量验证（141 路由，约 3 分钟）—— 默认读 dist/
node tools/verify-i18n-migration.mjs

# 定向验证（只查指定路由，约 8 秒）
node tools/verify-i18n-migration.mjs --only=/encoding,/string

# 只跑静态校验（不启动浏览器，约 1 秒）
node tools/verify-i18n-migration.mjs --static-only

# 其它门禁
node tools/check-migrated-pages.cjs
node tools/check-i18n-refs.cjs
node tools/check-i18n-special-chars.cjs
node tools/check-catalog-integrity.mjs
node tools/check-dup-render.cjs
node tools/check-route-titles.cjs
node tools/check-lunar-coverage.cjs

# 🔴 全量词条编译验证（必须走真实 import，不能只静态查字符）
npx vite-node tools/check-catalog-compile.mjs

# 🔴 热切换巡检（中文加载 → 运行时切 en-US → 查残留）
#    冷加载查不出「快照」问题 —— 必须配它
node tools/verify-i18n-hot-switch.mjs

# 🔴 模板层硬编码中文（文本节点 / 属性值 / props 默认值）
node tools/scan-template-cn.cjs

# 🔴 组件里的硬编码中文兜底默认值（?? '中文' / || '中文'）
node tools/check-cn-defaults.cjs

# 🔴 表格操作列下拉按钮文案（RowActionMenu）
node tools/verify-row-actions.mjs

# 🔴 中英标点风格一致性（zh 全角 / en 半角）
node tools/check-punctuation-mix.cjs

# 全 src 残留中文扫描
node tools/scan-hardcoded-cn-all.mjs

# 浏览器实测（需先 vite preview 起服务）+ 中英对照截图
node tools/verify-i18n-browser.cjs
node tools/shoot-i18n.cjs
```