# 远程 TiDB 权威基线（只读探测）

> 生成时间：2026-10-10 20:58:52

> 目标：`gateway01.ap-southeast-1.prod.aws.tidbcloud.com:4000`　`Database=test`　server `8.0.11-TiDB-v8.5.3-serverless`。**本文件不记录账号与口令。**

> 只读保障：TiDB 未实现 SET SESSION TRANSACTION READ ONLY（1235 noop）→ 以语句白名单保证只读；实际执行的语句全部以 `SELECT`/`SHOW`/`DESC` 开头，由脚本内 `q()` 白名单逐条把关。


## 1. 表清单与行数

| # | 表名 | 行数 |
| --- | --- | --- |
| 1 | `BarCode_Info` | 0 |
| 2 | `BookmarkCategory_Info` | 60 |
| 3 | `Bookmark_Info` | 597 |
| 4 | `ChatMessage_Info` | 6 |
| 5 | `ChatSession_Info` | 1 |
| 6 | `CheckedItem` | 131 |
| 7 | `ClipboardHistory_Info` | 140 |
| 8 | `Color_Info` | 1 |
| 9 | `DatabaseSync_Info` | 1 |
| 10 | `DotNet_Version` | 14 |
| 11 | `HeaderParamsModel` | 0 |
| 12 | `Keyboard_Info` | 2 |
| 13 | `Mock_Acttion` | 0 |
| 14 | `Music_Config` | 0 |
| 15 | `Music_Info` | 5 |
| 16 | `NavigationCard` | 16 |
| 17 | `PortProxy` | 0 |
| 18 | `RdpConnectionGroup_Info` | 1 |
| 19 | `RdpConnection_Info` | 4 |
| 20 | `RequestGroup_info` | 3 |
| 21 | `Request_info` | 1 |
| 22 | `keywords_info` | 0 |
| 23 | `video_info` | 0 |
| 24 | `video_keywords` | 0 |
| 25 | `video_names` | 0 |

## 2. 逐表 DDL（`SHOW CREATE TABLE`）

### `BarCode_Info`

```sql
CREATE TABLE `BarCode_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Content` text NOT NULL,
  `PicUrl` text DEFAULT NULL,
  `CodeType` int NOT NULL,
  `Width` int NOT NULL,
  `Height` int NOT NULL,
  `Margin` int NOT NULL,
  `Foreground` varchar(255) NOT NULL,
  `Background` varchar(255) NOT NULL,
  `ErrorLevel` varchar(255) DEFAULT NULL,
  `LogoSource` text DEFAULT NULL,
  `ImgSource` varchar(255) DEFAULT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  `BarcodeType` varchar(50) NOT NULL DEFAULT 'CODE_128' COMMENT '条码格式名（BarcodeFormat）',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `BookmarkCategory_Info`

```sql
CREATE TABLE `BookmarkCategory_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Name` varchar(50) NOT NULL,
  `Sort` int NOT NULL,
  `ParentId` int NOT NULL,
  `CreateTime` datetime NOT NULL,
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=90001
```

### `Bookmark_Info`

```sql
CREATE TABLE `Bookmark_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Name` varchar(500) NOT NULL,
  `Url` varchar(500) NOT NULL,
  `CategoryId` int NOT NULL,
  `Sort` int NOT NULL,
  `Remark` varchar(500) DEFAULT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=90001
```

### `ChatMessage_Info`

```sql
CREATE TABLE `ChatMessage_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SessionId` varchar(50) NOT NULL,
  `Role` varchar(20) NOT NULL,
  `Content` varchar(4000) NOT NULL,
  `Sort` int NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=60001
```

### `ChatSession_Info`

```sql
CREATE TABLE `ChatSession_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Name` varchar(50) NOT NULL,
  `SessionId` varchar(50) NOT NULL,
  `Provider` varchar(250) NOT NULL,
  `Model` varchar(250) NOT NULL,
  `Content` varchar(2000) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=60001
```

### `CheckedItem`

```sql
CREATE TABLE `CheckedItem` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Content` varchar(255) NOT NULL,
  `IsChecked` tinyint(1) NOT NULL,
  `Value` varchar(500) NOT NULL,
  `FilterType` int NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=30001
```

### `ClipboardHistory_Info`

```sql
CREATE TABLE `ClipboardHistory_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ContentType` varchar(20) NOT NULL COMMENT '内容类型',
  `Content` text DEFAULT NULL COMMENT '文本内容',
  `ImageData` text DEFAULT NULL COMMENT '图片Base64数据',
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=330001
```

### `Color_Info`

```sql
CREATE TABLE `Color_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ColorCode` varchar(255) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=60001
```

### `DatabaseSync_Info`

```sql
CREATE TABLE `DatabaseSync_Info` (
  `Id` int NOT NULL AUTO_INCREMENT COMMENT '主键 ID',
  `Name` varchar(200) COLLATE utf8mb4_unicode_ci NOT NULL COMMENT '任务名称',
  `Description` varchar(500) COLLATE utf8mb4_unicode_ci DEFAULT NULL COMMENT '任务描述',
  `SourceDatabaseConfig` text COLLATE utf8mb4_unicode_ci DEFAULT NULL COMMENT '源数据库配置（JSON 格式存储）',
  `TargetDatabaseConfig` text COLLATE utf8mb4_unicode_ci DEFAULT NULL COMMENT '目标数据库配置（JSON 格式存储）',
  `SyncMode` varchar(50) COLLATE utf8mb4_unicode_ci NOT NULL COMMENT '同步模式：Once/Continuous/Scheduled',
  `SyncContent` varchar(50) COLLATE utf8mb4_unicode_ci NOT NULL COMMENT '同步内容：SchemaOnly/DataOnly/SchemaAndData',
  `Tables` text COLLATE utf8mb4_unicode_ci DEFAULT NULL COMMENT '包含的表列表（JSON 格式存储）',
  `ExcludeTables` text COLLATE utf8mb4_unicode_ci DEFAULT NULL COMMENT '排除的表列表（JSON 格式存储）',
  `BatchSize` int NOT NULL DEFAULT '1000' COMMENT '批量大小',
  `IntervalMinutes` int NOT NULL DEFAULT '60' COMMENT '间隔分钟数（用于定时同步）',
  `IsEnabled` tinyint(1) NOT NULL DEFAULT '1' COMMENT '是否启用',
  `LastSyncTime` datetime DEFAULT NULL COMMENT '最后同步时间',
  `StartTime` time DEFAULT NULL COMMENT '计划开始时间',
  `EndTime` time DEFAULT NULL COMMENT '计划结束时间',
  `CreateTime` datetime NOT NULL DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
  `ModifyTime` datetime DEFAULT NULL COMMENT '修改时间',
  `CreateBy` varchar(50) COLLATE utf8mb4_unicode_ci DEFAULT NULL,
  `ModifyBy` varchar(50) COLLATE utf8mb4_unicode_ci DEFAULT NULL,
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */,
  KEY `IX_DatabaseSync_Info_Name` (`Name`),
  KEY `IX_DatabaseSync_Info_IsEnabled` (`IsEnabled`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci AUTO_INCREMENT=150001 COMMENT='数据库同步任务信息表'
```

### `DotNet_Version`

```sql
CREATE TABLE `DotNet_Version` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `IsInstalled` tinyint(1) NOT NULL,
  `Version` double NOT NULL,
  `LatestRelease` varchar(255) DEFAULT NULL,
  `Directory` varchar(255) DEFAULT NULL,
  `DownLoad` varchar(4000) NOT NULL,
  `StartDate` varchar(255) DEFAULT NULL,
  `EndDate` varchar(255) DEFAULT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=240001
```

### `HeaderParamsModel`

```sql
CREATE TABLE `HeaderParamsModel` (
  `Key` varchar(255) NOT NULL,
  `IsCheck` tinyint(1) NOT NULL,
  `Value` varchar(255) NOT NULL,
  `ValueType` int NOT NULL,
  `Description` varchar(255) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `Keyboard_Info`

```sql
CREATE TABLE `Keyboard_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Value` varchar(255) NOT NULL,
  `defaultValue` varchar(255) NOT NULL,
  `PageTitle` varchar(255) NOT NULL,
  `PageType` varchar(255) NOT NULL,
  `ActionType` varchar(255) NOT NULL,
  `isSystem` tinyint(1) NOT NULL,
  `Status` tinyint(1) NOT NULL,
  `KeyType` int NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=30001
```

### `Mock_Acttion`

```sql
CREATE TABLE `Mock_Acttion` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `ActionName` varchar(255) NOT NULL,
  `CurrentScript` varchar(255) NOT NULL,
  `StartTime` int NOT NULL,
  `Count` int NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `Music_Config`

```sql
CREATE TABLE `Music_Config` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Volume` double NOT NULL,
  `ThemeColor` varchar(255) NOT NULL,
  `SongPlayList` varchar(4000) NOT NULL,
  `PlayModelStat` int NOT NULL,
  `SongPlay` varchar(4000) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `Music_Info`

```sql
CREATE TABLE `Music_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SongUrl` varchar(500) DEFAULT '',
  `LocalSongUrl` varchar(500) DEFAULT '',
  `PicUrl` varchar(500) DEFAULT '',
  `LocalPicUrl` varchar(500) DEFAULT '',
  `SongName` varchar(250) NOT NULL DEFAULT '',
  `Lyric` varchar(2000) DEFAULT '',
  `Author` varchar(50) DEFAULT '',
  `SongTime` double NOT NULL,
  `FormatSongTime` varchar(50) DEFAULT '',
  `IsLike` tinyint(1) NOT NULL DEFAULT '0',
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=90001
```

### `NavigationCard`

```sql
CREATE TABLE `NavigationCard` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Name` varchar(255) NOT NULL,
  `Icon` varchar(255) NOT NULL,
  `Title` varchar(255) NOT NULL,
  `Description` varchar(255) NOT NULL,
  `Status` tinyint(1) NOT NULL,
  `IsFollow` tinyint(1) NOT NULL,
  `ToolType` int NOT NULL,
  `isSystem` tinyint(1) NOT NULL,
  `Shortcut` varchar(4000) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  `KeyboardValue` varchar(200) DEFAULT NULL,
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=300001
```

### `PortProxy`

```sql
CREATE TABLE `PortProxy` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `LocalPort` varchar(255) NOT NULL,
  `RemoteHost` varchar(255) NOT NULL,
  `RemotePort` varchar(255) NOT NULL,
  `IsEnabled` tinyint(1) NOT NULL,
  `Remark` varchar(255) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `RdpConnectionGroup_Info`

```sql
CREATE TABLE `RdpConnectionGroup_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Name` varchar(255) NOT NULL,
  `Rank` int NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=30001
```

### `RdpConnection_Info`

```sql
CREATE TABLE `RdpConnection_Info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Name` varchar(200) NOT NULL COMMENT '名称',
  `GroupId` int NOT NULL,
  `Remark` varchar(255) NOT NULL,
  `Host` varchar(255) NOT NULL,
  `Port` int NOT NULL,
  `Domain` varchar(255) NOT NULL,
  `PassWord` varchar(255) NOT NULL,
  `UserName` varchar(255) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=90001
```

### `RequestGroup_info`

```sql
CREATE TABLE `RequestGroup_info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `Name` varchar(255) NOT NULL,
  `Children` varchar(4000) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  `ParentId` int NOT NULL DEFAULT '0' COMMENT '父节点 Id；0=顶层',
  `NodeType` int NOT NULL DEFAULT '0' COMMENT '0=Folder 1=Collection 2=Workspace 3=Global',
  `Sort` int NOT NULL DEFAULT '0' COMMENT '同级排序，越小越靠前',
  `VarsJson` text DEFAULT NULL COMMENT '节点级变量（Typed：string/number/boolean）JSON',
  `AuthJson` text DEFAULT NULL COMMENT '节点级认证配置 JSON，子节点可继承',
  `EnvJson` text DEFAULT NULL COMMENT '节点级环境集合 JSON，支持 inherits 指向父环境',
  `CookieJson` text DEFAULT NULL COMMENT '集合级 Cookie 存储 JSON',
  `HistoryJson` mediumtext DEFAULT NULL COMMENT '集合级请求历史 JSON',
  `Doc` text DEFAULT NULL COMMENT '节点级 Markdown 文档',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=90001
```

### `Request_info`

```sql
CREATE TABLE `Request_info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `GroupId` int NOT NULL,
  `Name` varchar(255) NOT NULL,
  `Url` text NOT NULL,
  `Method` int NOT NULL,
  `DataFormat` int NOT NULL,
  `Headers` varchar(4000) NOT NULL,
  `Params` varchar(4000) NOT NULL,
  `FormData` varchar(4000) NOT NULL,
  `XFormData` varchar(4000) NOT NULL,
  `Raw` text NOT NULL,
  `BinaryFile` varchar(255) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  `Protocol` int NOT NULL DEFAULT '0' COMMENT '0=REST 1=GraphQL 2=SOAP 3=WebSocket 4=gRPC',
  `Sort` int NOT NULL DEFAULT '0' COMMENT '同组排序，越小越靠前',
  `AuthJson` text DEFAULT NULL COMMENT '请求级认证配置 JSON',
  `OptionsJson` text DEFAULT NULL COMMENT '引擎选项 JSON：超时/重定向/代理/SSL/客户端证书',
  `VarsJson` text DEFAULT NULL COMMENT '请求级变量 JSON（作用域最高）',
  `Doc` text DEFAULT NULL COMMENT '请求级 Markdown 文档',
  `MockJson` text DEFAULT NULL COMMENT 'Mock 响应配置 JSON',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin AUTO_INCREMENT=30001
```

### `keywords_info`

```sql
CREATE TABLE `keywords_info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `SelectedValue` tinyint(1) NOT NULL,
  `Value` varchar(255) NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `video_info`

```sql
CREATE TABLE `video_info` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `videoName` varchar(255) NOT NULL,
  `videoPath` varchar(255) NOT NULL,
  `videoFolder` varchar(255) NOT NULL,
  `videoType` varchar(255) NOT NULL,
  `Width` int NOT NULL,
  `Height` int NOT NULL,
  `videoImg` varchar(500) DEFAULT NULL COMMENT '缩略图',
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `video_keywords`

```sql
CREATE TABLE `video_keywords` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `KeywordId` int NOT NULL,
  `VideoId` int NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

### `video_names`

```sql
CREATE TABLE `video_names` (
  `Id` int NOT NULL AUTO_INCREMENT,
  `videoName` varchar(255) NOT NULL,
  `videoId` int NOT NULL,
  `CreateBy` varchar(100) DEFAULT NULL COMMENT '创建人',
  `CreateTime` datetime NOT NULL COMMENT '创建时间',
  `ModifyBy` varchar(100) DEFAULT NULL COMMENT '更新者',
  `ModifyTime` datetime DEFAULT NULL COMMENT '更新时间',
  PRIMARY KEY (`Id`) /*T![clustered_index] CLUSTERED */
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin
```

## 3. 列摘要（名称 / 类型 / 可空 / 默认 / 键）

| 表 | 列 | 类型 | NULL 允许 | 默认 | 键 |
| --- | --- | --- | --- | --- | --- |
| `BarCode_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `BarCode_Info` | `Content` | `text` | NO |  |  |
| `BarCode_Info` | `PicUrl` | `text` | YES |  |  |
| `BarCode_Info` | `CodeType` | `int` | NO |  |  |
| `BarCode_Info` | `Width` | `int` | NO |  |  |
| `BarCode_Info` | `Height` | `int` | NO |  |  |
| `BarCode_Info` | `Margin` | `int` | NO |  |  |
| `BarCode_Info` | `Foreground` | `varchar(255)` | NO |  |  |
| `BarCode_Info` | `Background` | `varchar(255)` | NO |  |  |
| `BarCode_Info` | `ErrorLevel` | `varchar(255)` | YES |  |  |
| `BarCode_Info` | `LogoSource` | `text` | YES |  |  |
| `BarCode_Info` | `ImgSource` | `varchar(255)` | YES |  |  |
| `BarCode_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `BarCode_Info` | `CreateTime` | `datetime` | NO |  |  |
| `BarCode_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `BarCode_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `BarCode_Info` | `BarcodeType` | `varchar(50)` | NO | CODE_128 |  |
| `BookmarkCategory_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `BookmarkCategory_Info` | `Name` | `varchar(50)` | NO |  |  |
| `BookmarkCategory_Info` | `Sort` | `int` | NO |  |  |
| `BookmarkCategory_Info` | `ParentId` | `int` | NO |  |  |
| `BookmarkCategory_Info` | `CreateTime` | `datetime` | NO |  |  |
| `Bookmark_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `Bookmark_Info` | `Name` | `varchar(500)` | NO |  |  |
| `Bookmark_Info` | `Url` | `varchar(500)` | NO |  |  |
| `Bookmark_Info` | `CategoryId` | `int` | NO |  |  |
| `Bookmark_Info` | `Sort` | `int` | NO |  |  |
| `Bookmark_Info` | `Remark` | `varchar(500)` | YES |  |  |
| `Bookmark_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `Bookmark_Info` | `CreateTime` | `datetime` | NO |  |  |
| `Bookmark_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `Bookmark_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `ChatMessage_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `ChatMessage_Info` | `SessionId` | `varchar(50)` | NO |  |  |
| `ChatMessage_Info` | `Role` | `varchar(20)` | NO |  |  |
| `ChatMessage_Info` | `Content` | `varchar(4000)` | NO |  |  |
| `ChatMessage_Info` | `Sort` | `int` | NO |  |  |
| `ChatMessage_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `ChatMessage_Info` | `CreateTime` | `datetime` | NO |  |  |
| `ChatMessage_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `ChatMessage_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `ChatSession_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `ChatSession_Info` | `Name` | `varchar(50)` | NO |  |  |
| `ChatSession_Info` | `SessionId` | `varchar(50)` | NO |  |  |
| `ChatSession_Info` | `Provider` | `varchar(250)` | NO |  |  |
| `ChatSession_Info` | `Model` | `varchar(250)` | NO |  |  |
| `ChatSession_Info` | `Content` | `varchar(2000)` | NO |  |  |
| `ChatSession_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `ChatSession_Info` | `CreateTime` | `datetime` | NO |  |  |
| `ChatSession_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `ChatSession_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `CheckedItem` | `Id` | `int` | NO |  | PRI/auto_increment |
| `CheckedItem` | `Content` | `varchar(255)` | NO |  |  |
| `CheckedItem` | `IsChecked` | `tinyint(1)` | NO |  |  |
| `CheckedItem` | `Value` | `varchar(500)` | NO |  |  |
| `CheckedItem` | `FilterType` | `int` | NO |  |  |
| `CheckedItem` | `CreateBy` | `varchar(100)` | YES |  |  |
| `CheckedItem` | `CreateTime` | `datetime` | NO |  |  |
| `CheckedItem` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `CheckedItem` | `ModifyTime` | `datetime` | YES |  |  |
| `ClipboardHistory_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `ClipboardHistory_Info` | `ContentType` | `varchar(20)` | NO |  |  |
| `ClipboardHistory_Info` | `Content` | `text` | YES |  |  |
| `ClipboardHistory_Info` | `ImageData` | `text` | YES |  |  |
| `ClipboardHistory_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `ClipboardHistory_Info` | `CreateTime` | `datetime` | NO |  |  |
| `ClipboardHistory_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `ClipboardHistory_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `Color_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `Color_Info` | `ColorCode` | `varchar(255)` | NO |  |  |
| `Color_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `Color_Info` | `CreateTime` | `datetime` | NO |  |  |
| `Color_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `Color_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `DatabaseSync_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `DatabaseSync_Info` | `Name` | `varchar(200)` | NO |  | MUL |
| `DatabaseSync_Info` | `Description` | `varchar(500)` | YES |  |  |
| `DatabaseSync_Info` | `SourceDatabaseConfig` | `text` | YES |  |  |
| `DatabaseSync_Info` | `TargetDatabaseConfig` | `text` | YES |  |  |
| `DatabaseSync_Info` | `SyncMode` | `varchar(50)` | NO |  |  |
| `DatabaseSync_Info` | `SyncContent` | `varchar(50)` | NO |  |  |
| `DatabaseSync_Info` | `Tables` | `text` | YES |  |  |
| `DatabaseSync_Info` | `ExcludeTables` | `text` | YES |  |  |
| `DatabaseSync_Info` | `BatchSize` | `int` | NO | 1000 |  |
| `DatabaseSync_Info` | `IntervalMinutes` | `int` | NO | 60 |  |
| `DatabaseSync_Info` | `IsEnabled` | `tinyint(1)` | NO | 1 | MUL |
| `DatabaseSync_Info` | `LastSyncTime` | `datetime` | YES |  |  |
| `DatabaseSync_Info` | `StartTime` | `time` | YES |  |  |
| `DatabaseSync_Info` | `EndTime` | `time` | YES |  |  |
| `DatabaseSync_Info` | `CreateTime` | `datetime` | NO | CURRENT_TIMESTAMP |  |
| `DatabaseSync_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `DatabaseSync_Info` | `CreateBy` | `varchar(50)` | YES |  |  |
| `DatabaseSync_Info` | `ModifyBy` | `varchar(50)` | YES |  |  |
| `DotNet_Version` | `Id` | `int` | NO |  | PRI/auto_increment |
| `DotNet_Version` | `IsInstalled` | `tinyint(1)` | NO |  |  |
| `DotNet_Version` | `Version` | `double` | NO |  |  |
| `DotNet_Version` | `LatestRelease` | `varchar(255)` | YES |  |  |
| `DotNet_Version` | `Directory` | `varchar(255)` | YES |  |  |
| `DotNet_Version` | `DownLoad` | `varchar(4000)` | NO |  |  |
| `DotNet_Version` | `StartDate` | `varchar(255)` | YES |  |  |
| `DotNet_Version` | `EndDate` | `varchar(255)` | YES |  |  |
| `DotNet_Version` | `CreateBy` | `varchar(100)` | YES |  |  |
| `DotNet_Version` | `CreateTime` | `datetime` | NO |  |  |
| `DotNet_Version` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `DotNet_Version` | `ModifyTime` | `datetime` | YES |  |  |
| `HeaderParamsModel` | `Key` | `varchar(255)` | NO |  |  |
| `HeaderParamsModel` | `IsCheck` | `tinyint(1)` | NO |  |  |
| `HeaderParamsModel` | `Value` | `varchar(255)` | NO |  |  |
| `HeaderParamsModel` | `ValueType` | `int` | NO |  |  |
| `HeaderParamsModel` | `Description` | `varchar(255)` | NO |  |  |
| `Keyboard_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `Keyboard_Info` | `Value` | `varchar(255)` | NO |  |  |
| `Keyboard_Info` | `defaultValue` | `varchar(255)` | NO |  |  |
| `Keyboard_Info` | `PageTitle` | `varchar(255)` | NO |  |  |
| `Keyboard_Info` | `PageType` | `varchar(255)` | NO |  |  |
| `Keyboard_Info` | `ActionType` | `varchar(255)` | NO |  |  |
| `Keyboard_Info` | `isSystem` | `tinyint(1)` | NO |  |  |
| `Keyboard_Info` | `Status` | `tinyint(1)` | NO |  |  |
| `Keyboard_Info` | `KeyType` | `int` | NO |  |  |
| `Keyboard_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `Keyboard_Info` | `CreateTime` | `datetime` | NO |  |  |
| `Keyboard_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `Keyboard_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `Mock_Acttion` | `Id` | `int` | NO |  | PRI/auto_increment |
| `Mock_Acttion` | `ActionName` | `varchar(255)` | NO |  |  |
| `Mock_Acttion` | `CurrentScript` | `varchar(255)` | NO |  |  |
| `Mock_Acttion` | `StartTime` | `int` | NO |  |  |
| `Mock_Acttion` | `Count` | `int` | NO |  |  |
| `Mock_Acttion` | `CreateBy` | `varchar(100)` | YES |  |  |
| `Mock_Acttion` | `CreateTime` | `datetime` | NO |  |  |
| `Mock_Acttion` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `Mock_Acttion` | `ModifyTime` | `datetime` | YES |  |  |
| `Music_Config` | `Id` | `int` | NO |  | PRI/auto_increment |
| `Music_Config` | `Volume` | `double` | NO |  |  |
| `Music_Config` | `ThemeColor` | `varchar(255)` | NO |  |  |
| `Music_Config` | `SongPlayList` | `varchar(4000)` | NO |  |  |
| `Music_Config` | `PlayModelStat` | `int` | NO |  |  |
| `Music_Config` | `SongPlay` | `varchar(4000)` | NO |  |  |
| `Music_Config` | `CreateBy` | `varchar(100)` | YES |  |  |
| `Music_Config` | `CreateTime` | `datetime` | NO |  |  |
| `Music_Config` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `Music_Config` | `ModifyTime` | `datetime` | YES |  |  |
| `Music_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `Music_Info` | `SongUrl` | `varchar(500)` | YES |  |  |
| `Music_Info` | `LocalSongUrl` | `varchar(500)` | YES |  |  |
| `Music_Info` | `PicUrl` | `varchar(500)` | YES |  |  |
| `Music_Info` | `LocalPicUrl` | `varchar(500)` | YES |  |  |
| `Music_Info` | `SongName` | `varchar(250)` | NO |  |  |
| `Music_Info` | `Lyric` | `varchar(2000)` | YES |  |  |
| `Music_Info` | `Author` | `varchar(50)` | YES |  |  |
| `Music_Info` | `SongTime` | `double` | NO |  |  |
| `Music_Info` | `FormatSongTime` | `varchar(50)` | YES |  |  |
| `Music_Info` | `IsLike` | `tinyint(1)` | NO | 0 |  |
| `Music_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `Music_Info` | `CreateTime` | `datetime` | NO |  |  |
| `Music_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `Music_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `NavigationCard` | `Id` | `int` | NO |  | PRI/auto_increment |
| `NavigationCard` | `Name` | `varchar(255)` | NO |  |  |
| `NavigationCard` | `Icon` | `varchar(255)` | NO |  |  |
| `NavigationCard` | `Title` | `varchar(255)` | NO |  |  |
| `NavigationCard` | `Description` | `varchar(255)` | NO |  |  |
| `NavigationCard` | `Status` | `tinyint(1)` | NO |  |  |
| `NavigationCard` | `IsFollow` | `tinyint(1)` | NO |  |  |
| `NavigationCard` | `ToolType` | `int` | NO |  |  |
| `NavigationCard` | `isSystem` | `tinyint(1)` | NO |  |  |
| `NavigationCard` | `Shortcut` | `varchar(4000)` | NO |  |  |
| `NavigationCard` | `CreateBy` | `varchar(100)` | YES |  |  |
| `NavigationCard` | `CreateTime` | `datetime` | NO |  |  |
| `NavigationCard` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `NavigationCard` | `ModifyTime` | `datetime` | YES |  |  |
| `NavigationCard` | `KeyboardValue` | `varchar(200)` | YES |  |  |
| `PortProxy` | `Id` | `int` | NO |  | PRI/auto_increment |
| `PortProxy` | `LocalPort` | `varchar(255)` | NO |  |  |
| `PortProxy` | `RemoteHost` | `varchar(255)` | NO |  |  |
| `PortProxy` | `RemotePort` | `varchar(255)` | NO |  |  |
| `PortProxy` | `IsEnabled` | `tinyint(1)` | NO |  |  |
| `PortProxy` | `Remark` | `varchar(255)` | NO |  |  |
| `PortProxy` | `CreateBy` | `varchar(100)` | YES |  |  |
| `PortProxy` | `CreateTime` | `datetime` | NO |  |  |
| `PortProxy` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `PortProxy` | `ModifyTime` | `datetime` | YES |  |  |
| `RdpConnectionGroup_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `RdpConnectionGroup_Info` | `Name` | `varchar(255)` | NO |  |  |
| `RdpConnectionGroup_Info` | `Rank` | `int` | NO |  |  |
| `RdpConnectionGroup_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `RdpConnectionGroup_Info` | `CreateTime` | `datetime` | NO |  |  |
| `RdpConnectionGroup_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `RdpConnectionGroup_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `RdpConnection_Info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `RdpConnection_Info` | `Name` | `varchar(200)` | NO |  |  |
| `RdpConnection_Info` | `GroupId` | `int` | NO |  |  |
| `RdpConnection_Info` | `Remark` | `varchar(255)` | NO |  |  |
| `RdpConnection_Info` | `Host` | `varchar(255)` | NO |  |  |
| `RdpConnection_Info` | `Port` | `int` | NO |  |  |
| `RdpConnection_Info` | `Domain` | `varchar(255)` | NO |  |  |
| `RdpConnection_Info` | `PassWord` | `varchar(255)` | NO |  |  |
| `RdpConnection_Info` | `UserName` | `varchar(255)` | NO |  |  |
| `RdpConnection_Info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `RdpConnection_Info` | `CreateTime` | `datetime` | NO |  |  |
| `RdpConnection_Info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `RdpConnection_Info` | `ModifyTime` | `datetime` | YES |  |  |
| `RequestGroup_info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `RequestGroup_info` | `Name` | `varchar(255)` | NO |  |  |
| `RequestGroup_info` | `Children` | `varchar(4000)` | NO |  |  |
| `RequestGroup_info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `RequestGroup_info` | `CreateTime` | `datetime` | NO |  |  |
| `RequestGroup_info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `RequestGroup_info` | `ModifyTime` | `datetime` | YES |  |  |
| `RequestGroup_info` | `ParentId` | `int` | NO | 0 |  |
| `RequestGroup_info` | `NodeType` | `int` | NO | 0 |  |
| `RequestGroup_info` | `Sort` | `int` | NO | 0 |  |
| `RequestGroup_info` | `VarsJson` | `text` | YES |  |  |
| `RequestGroup_info` | `AuthJson` | `text` | YES |  |  |
| `RequestGroup_info` | `EnvJson` | `text` | YES |  |  |
| `RequestGroup_info` | `CookieJson` | `text` | YES |  |  |
| `RequestGroup_info` | `HistoryJson` | `mediumtext` | YES |  |  |
| `RequestGroup_info` | `Doc` | `text` | YES |  |  |
| `Request_info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `Request_info` | `GroupId` | `int` | NO |  |  |
| `Request_info` | `Name` | `varchar(255)` | NO |  |  |
| `Request_info` | `Url` | `text` | NO |  |  |
| `Request_info` | `Method` | `int` | NO |  |  |
| `Request_info` | `DataFormat` | `int` | NO |  |  |
| `Request_info` | `Headers` | `varchar(4000)` | NO |  |  |
| `Request_info` | `Params` | `varchar(4000)` | NO |  |  |
| `Request_info` | `FormData` | `varchar(4000)` | NO |  |  |
| `Request_info` | `XFormData` | `varchar(4000)` | NO |  |  |
| `Request_info` | `Raw` | `text` | NO |  |  |
| `Request_info` | `BinaryFile` | `varchar(255)` | NO |  |  |
| `Request_info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `Request_info` | `CreateTime` | `datetime` | NO |  |  |
| `Request_info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `Request_info` | `ModifyTime` | `datetime` | YES |  |  |
| `Request_info` | `Protocol` | `int` | NO | 0 |  |
| `Request_info` | `Sort` | `int` | NO | 0 |  |
| `Request_info` | `AuthJson` | `text` | YES |  |  |
| `Request_info` | `OptionsJson` | `text` | YES |  |  |
| `Request_info` | `VarsJson` | `text` | YES |  |  |
| `Request_info` | `Doc` | `text` | YES |  |  |
| `Request_info` | `MockJson` | `text` | YES |  |  |
| `keywords_info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `keywords_info` | `SelectedValue` | `tinyint(1)` | NO |  |  |
| `keywords_info` | `Value` | `varchar(255)` | NO |  |  |
| `keywords_info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `keywords_info` | `CreateTime` | `datetime` | NO |  |  |
| `keywords_info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `keywords_info` | `ModifyTime` | `datetime` | YES |  |  |
| `video_info` | `Id` | `int` | NO |  | PRI/auto_increment |
| `video_info` | `videoName` | `varchar(255)` | NO |  |  |
| `video_info` | `videoPath` | `varchar(255)` | NO |  |  |
| `video_info` | `videoFolder` | `varchar(255)` | NO |  |  |
| `video_info` | `videoType` | `varchar(255)` | NO |  |  |
| `video_info` | `Width` | `int` | NO |  |  |
| `video_info` | `Height` | `int` | NO |  |  |
| `video_info` | `videoImg` | `varchar(500)` | YES |  |  |
| `video_info` | `CreateBy` | `varchar(100)` | YES |  |  |
| `video_info` | `CreateTime` | `datetime` | NO |  |  |
| `video_info` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `video_info` | `ModifyTime` | `datetime` | YES |  |  |
| `video_keywords` | `Id` | `int` | NO |  | PRI/auto_increment |
| `video_keywords` | `KeywordId` | `int` | NO |  |  |
| `video_keywords` | `VideoId` | `int` | NO |  |  |
| `video_keywords` | `CreateBy` | `varchar(100)` | YES |  |  |
| `video_keywords` | `CreateTime` | `datetime` | NO |  |  |
| `video_keywords` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `video_keywords` | `ModifyTime` | `datetime` | YES |  |  |
| `video_names` | `Id` | `int` | NO |  | PRI/auto_increment |
| `video_names` | `videoName` | `varchar(255)` | NO |  |  |
| `video_names` | `videoId` | `int` | NO |  |  |
| `video_names` | `CreateBy` | `varchar(100)` | YES |  |  |
| `video_names` | `CreateTime` | `datetime` | NO |  |  |
| `video_names` | `ModifyBy` | `varchar(100)` | YES |  |  |
| `video_names` | `ModifyTime` | `datetime` | YES |  |  |

