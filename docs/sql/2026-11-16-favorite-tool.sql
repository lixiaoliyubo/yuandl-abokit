-- =============================================================================
--  首页收藏工具表（2026-11-16 重设计）
--
--  用途：首页「常用工具」区的唯一数据源。收藏键是**前端路由**，
--        标题 / 描述 / 图标全部由前端按路由从菜单常量与词条解析，库里不存文案。
--  执行时机：**必须先建表再用首页**（新工程不对生产库做 DDL）。
--  目标库：与 AppSettings 里 `DbConnect` 指向的同一个库（远程 MySQL / TiDB）。
--
--  列宽与可空性必须与实体 Yuandl.Entity/Models/FavoriteTool_Info.cs 保持一致：
--  实体是 NOT NULL 的列这里也要 NOT NULL，否则运行期才会炸 1292 / 1364。
--  本地覆盖模式（SQLite）由 InitTablesIfLocal 自动建表，不需要这份脚本。
--
--  🔴 与旧 `NavigationCard` 的关系：收藏已迁到本表，旧表不再参与首页与全局热键。
--     旧数据由用户确认可以清空（见文件末尾的可选语句）。
-- =============================================================================

CREATE TABLE IF NOT EXISTS `FavoriteTool_Info` (
  `Id`            int          NOT NULL AUTO_INCREMENT COMMENT '主键',
  `Route`         varchar(255) NOT NULL                COMMENT '前端路由路径，如 /encoding/base64（收藏键）',
  `Rank`          int          NOT NULL DEFAULT 0      COMMENT '展示顺序，小的排前面',
  `Shortcut`      varchar(4000) NOT NULL DEFAULT '{}'  COMMENT '快捷键配置 JSON（PascalCase，空值 {}）',
  `KeyboardValue` varchar(200)     NULL                COMMENT '全局热键文本，如 Ctrl + D；NULL 表示未设',
  `CreateBy`      varchar(100)     NULL                COMMENT '创建人',
  `CreateTime`    datetime     NOT NULL                COMMENT '创建时间（本地挂钟，非 UTC）',
  `ModifyBy`      varchar(100)     NULL                COMMENT '更新者',
  `ModifyTime`    datetime         NULL                COMMENT '更新时间',
  PRIMARY KEY (`Id`),
  -- 同一路由只允许收藏一次：收藏走「先查后写」，索引兜住并发误插
  UNIQUE KEY `uk_favorite_tool_route` (`Route`),
  KEY `IX_FavoriteTool_Rank` (`Rank`)
) ENGINE = InnoDB
  DEFAULT CHARSET = utf8mb4
  COLLATE = utf8mb4_general_ci
  COMMENT = '首页收藏工具';

-- 验证：
--   SHOW CREATE TABLE `FavoriteTool_Info`;
--   SELECT `Id`, `Route`, `Rank`, `KeyboardValue` FROM `FavoriteTool_Info` ORDER BY `Rank`, `Id`;

-- -----------------------------------------------------------------------------
-- 可选（用户 2026-11-16 确认「数据可以清空」）：旧收藏表不再被读取，清空即可。
-- 执行前建议先备份：CREATE TABLE NavigationCard_bak_20261116 AS SELECT * FROM NavigationCard;
-- -----------------------------------------------------------------------------
-- DELETE FROM `NavigationCard`;
