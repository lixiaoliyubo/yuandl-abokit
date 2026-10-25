# i18n 迁移进度

> 最后更新：2026-10-25 22:17　|　由 `node tools/gen-progress.mjs` 生成，勿手工编辑

## 总览

| 指标 | 数值 |
| --- | --- |
| 页面总数 | 138 |
| 已迁移 | 72（52.2%）|
| 待迁移 | 66 |
| 已建词条命名空间 | 75 |

## 剩余页面清单

> 残留处数来自最近一次全量巡检（`tools/verify-i18n-migration.txt`）。
> 数值小 = 翻译量少，先做可以快速收尾。

| # | 页面 | 路由 | 残留处数 |
| --- | --- | --- | --- |
| 1 | `AdbView.vue` | `/utility/adb` | — |
| 2 | `ApiClientView.vue` | `/debugging/api-client` | — |
| 3 | `BookmarkView.vue` | `/management/bookmark` | — |
| 4 | `CryptoToolboxView.vue` | `/utility/crypto-toolbox` | — |
| 5 | `CsvJsonView.vue` | `/converters/csv-json` | — |
| 6 | `DatabaseSyncView.vue` | `/debugging/database-sync` | — |
| 7 | `DateCalcView.vue` | `/utility/date-calc` | — |
| 8 | `DbBrowseView.vue` | `/debugging/db-browse` | — |
| 9 | `DirectoryDiffView.vue` | `/management/directory-diff` | — |
| 10 | `DiskUsageView.vue` | `/management/disk-usage` | — |
| 11 | `DuplicateFilesView.vue` | `/management/duplicate-files` | — |
| 12 | `EnvVarsView.vue` | `/management/env-vars` | — |
| 13 | `ExifView.vue` | `/mediaing/exif` | — |
| 14 | `FFConverterView.vue` | `/converters/ffmpeg` | — |
| 15 | `FileSearchView.vue` | `/management/file-search` | — |
| 16 | `FontZoomView.vue` | `/utility/font-zoom` | — |
| 17 | `GifRecorderView.vue` | `/mediaing/gif` | — |
| 18 | `HashGeneratorView.vue` | `/utility/hash` | — |
| 19 | `HostBridgeView.vue` | `/bridge` | — |
| 20 | `HttpHeadersView.vue` | `/dataformat/http-headers` | — |
| 21 | `HttpMessageView.vue` | `/debugging/http-message` | — |
| 22 | `IdPhotoView.vue` | `/mediaing/id-photo` | — |
| 23 | `ImageCompressView.vue` | `/mediaing/image-compress` | — |
| 24 | `ImageConvertView.vue` | `/mediaing/image-convert` | — |
| 25 | `ImageMaskView.vue` | `/mediaing/image-mask` | — |
| 26 | `JsonFormatView.vue` | `/dataformat/json` | — |
| 27 | `JsonSchemaView.vue` | `/converters/json-schema` | — |
| 28 | `JunkCleanerView.vue` | `/management/junk-cleaner` | — |
| 29 | `MarkdownEditorView.vue` | `/dataformat/markdown` | — |
| 30 | `MdTableView.vue` | `/dataformat/md-table` | — |
| 31 | `MouseKeyView.vue` | `/management/mouse-key` | — |
| 32 | `MqttDebugView.vue` | `/debugging/mqtt` | — |
| 33 | `MusicView.vue` | `/mediaing/music` | — |
| 34 | `NumberBaseView.vue` | `/converters/number-base` | — |
| 35 | `OpenApiView.vue` | `/dataformat/openapi` | — |
| 36 | `PomodoroView.vue` | `/utility/pomodoro` | — |
| 37 | `PortManagerView.vue` | `/debugging/port-manager` | — |
| 38 | `PortScanView.vue` | `/debugging/port-scan` | — |
| 39 | `PostalCodeView.vue` | `/utility/postal-code` | — |
| 40 | `ProcessView.vue` | `/management/process` | — |
| 41 | `RecorderView.vue` | `/mediaing/recorder` | — |
| 42 | `RemoteDesktopView.vue` | `/management/remote-desktop` | — |
| 43 | `SerialPortDebugView.vue` | `/debugging/serial` | — |
| 44 | `SettingsView.vue` | `/settings` | — |
| 45 | `SocketDebugView.vue` | `/debugging/socket` | — |
| 46 | `SoftManageView.vue` | `/management/soft-manage` | — |
| 47 | `SqlDialectView.vue` | `/dataformat/sql-dialect` | — |
| 48 | `SshView.vue` | `/debugging/ssh` | — |
| 49 | `StressTestView.vue` | `/debugging/stress-test` | — |
| 50 | `SvgToolView.vue` | `/mediaing/svg-tool` | — |
| 51 | `TextSortView.vue` | `/utility/text-sort` | — |
| 52 | `UrlParserView.vue` | `/utility/url-parser` | — |
| 53 | `WakeOnLanView.vue` | `/debugging/wake-on-lan` | — |
| 54 | `WhoisView.vue` | `/debugging/whois` | — |
| 55 | `WinsOptimizerView.vue` | `/management/wins-optimizer` | — |
| 56 | `WinStartupView.vue` | `/management/win-startup` | — |
| 57 | `XmlJsonView.vue` | `/converters/xml-json` | — |
| 58 | `YamlFormatView.vue` | `/converters/yaml-format` | — |
| 59 | `TextStatsView.vue` | `/string/text-stats` | 5 |
| 60 | `EncodingFixView.vue` | `/encoding/fix` | 13 |
| 61 | `EncodingDetectView.vue` | `/encoding/detect` | 17 |
| 62 | `UnifiedDiffView.vue` | `/string/patch` | 18 |
| 63 | `QRCodeView.vue` | `/encoding/qrcode` | 23 |
| 64 | `TextToSpeechView.vue` | `/string/texttospeech` | 23 |
| 65 | `JwtVerifyView.vue` | `/encoding/jwt` | 31 |
| 66 | `CharCodeView.vue` | `/encoding/char-code` | 60 |

## 已迁移页面

1. `AndroidKeytoolView.vue`　2. `Base64ImageView.vue`　3. `Base64View.vue`　4. `BaseFamilyView.vue`　5. `CalendarView.vue`　6. `CertificateView.vue`　7. `ChatView.vue`　8. `CheatSheetView.vue`　9. `ClipboardManagerView.vue`　10. `CodeShotView.vue`　11. `ColorPickerView.vue`　12. `ColorView.vue`　13. `ConnStringView.vue`　14. `CronParserView.vue`　15. `CssAnimView.vue`　16. `CssFormatView.vue`　17. `CssGradientView.vue`　18. `CssVarsView.vue`　19. `DnsQueryView.vue`　20. `FancyTextView.vue`　21. `FloatView.vue`　22. `FrontEnvDevView.vue`　23. `GitCheatView.vue`　24. `GraphqlFormatView.vue`　25. `GzipCodecView.vue`　26. `HashListView.vue`　27. `HomeView.vue`　28. `HostsEditorView.vue`　29. `HtmlCodecView.vue`　30. `HtmlSanitizeView.vue`　31. `IcoConverterView.vue`　32. `ImageSpliceView.vue`　33. `IpCalcView.vue`　34. `IpLookupView.vue`　35. `JsFormatView.vue`　36. `JsonDiffView.vue`　37. `JsonPathView.vue`　38. `JsonToCodeView.vue`　39. `JsonYamlView.vue`　40. `LinuxCheatView.vue`　41. `MimeTypeView.vue`　42. `MockServerView.vue`　43. `NineSliceView.vue`　44. `NotFoundView.vue`　45. `PasswordGeneratorView.vue`　46. `PdfToolboxView.vue`　47. `PermissionCalcView.vue`　48. `PingView.vue`　49. `PinyinConvertView.vue`　50. `PortProxyView.vue`　51. `QrBatchView.vue`　52. `RegexCodegenView.vue`　53. `RegexMatchView.vue`　54. `RegexVizView.vue`　55. `RegistryScanView.vue`　56. `ScaffoldView.vue`　57. `ScreenCutView.vue`　58. `ShortcutView.vue`　59. `SqlFormatView.vue`　60. `StringEscapeView.vue`　61. `StringUtilitiesToolView.vue`　62. `SystemToolView.vue`　63. `TextDiffView.vue`　64. `TextReplaceView.vue`　65. `TimestampToolView.vue`　66. `UnitConvertView.vue`　67. `UrlCodecView.vue`　68. `UuidGeneratorView.vue`　69. `WinServicesView.vue`　70. `WorldClockView.vue`　71. `WsDebugView.vue`　72. `XmlFormatView.vue`


---

## 常用命令

```bash
# 全量验证（141 路由，约 3 分钟）
node tools/verify-i18n-migration.mjs dist-mig

# 定向验证（只查指定路由，约 8 秒）
node tools/verify-i18n-migration.mjs dist-mig --only=/encoding,/string

# 只跑静态校验（不启动浏览器，约 1 秒）
node tools/verify-i18n-migration.mjs dist-mig --static-only

# 其它门禁
node tools/check-i18n-refs.cjs
node tools/check-i18n-special-chars.cjs
node tools/check-route-titles.cjs
node tools/check-lunar-coverage.cjs
```