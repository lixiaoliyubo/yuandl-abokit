-- =============================================================================
--  AI 提示词模板表（清单 ④.47 —— AiPromptLibrary 页）
--
--  用途：把常用的提示词存成命名模板，分类 + 标签检索，一键复制到 AI 工具页。
--  执行时机：**必须先建表再用页面**（新工程不对生产库做 DDL）。
--  目标库：与 AppSettings 里 `DbConnect` 指向的同一个库（远程 MySQL）。
--
--  列宽与可空性必须与实体 Yuandl.Entity/Models/AiPrompt_Info.cs 保持一致：
--  实体是 NOT NULL 的列这里也要 NOT NULL，否则运行期才会炸 1292 / 1364。
--  本地覆盖模式（SQLite）由 InitTablesIfLocal 自动建表，不需要这份脚本。
-- =============================================================================

CREATE TABLE IF NOT EXISTS `AiPrompt_Info` (
  `Id`           bigint       NOT NULL AUTO_INCREMENT COMMENT '主键',
  `Name`         varchar(100) NOT NULL                COMMENT '模板名（应用层保证同名覆盖）',
  `Category`     varchar(50)  NOT NULL DEFAULT ''     COMMENT '分类（自由文本，空串=未分类）',
  `Content`      text         NOT NULL                COMMENT '提示词正文（含 {{占位符}}）',
  `Description`  varchar(500) NOT NULL DEFAULT ''     COMMENT '备注：适合什么场景',
  `Tags`         varchar(200) NOT NULL DEFAULT ''     COMMENT '标签（英文逗号分隔）',
  `UseCount`     int          NOT NULL DEFAULT 0      COMMENT '使用次数',
  `LastUsedTime` datetime         NULL                COMMENT '最近使用时间（本地挂钟）',
  `CreateBy`     varchar(100)     NULL                COMMENT '创建人',
  `CreateTime`   datetime     NOT NULL                COMMENT '创建时间（本地挂钟，非 UTC）',
  `ModifyBy`     varchar(100)     NULL                COMMENT '更新者',
  `ModifyTime`   datetime         NULL                COMMENT '更新时间',
  PRIMARY KEY (`Id`),
  -- 同名模板只允许一条：保存走「先查后写」，索引兜住并发误插
  UNIQUE KEY `UX_AiPrompt_Name` (`Name`),
  KEY `IX_AiPrompt_Category` (`Category`)
) ENGINE = InnoDB
  DEFAULT CHARSET = utf8mb4
  COLLATE = utf8mb4_general_ci
  COMMENT = 'AI 提示词模板';

-- 验证：
--   SHOW CREATE TABLE `AiPrompt_Info`;
--   SELECT `Id`, `Name`, `Category`, `UseCount` FROM `AiPrompt_Info` ORDER BY `UseCount` DESC;
