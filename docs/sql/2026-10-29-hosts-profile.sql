-- =============================================================================
--  hosts 方案表（清单 ⑧.69 —— HostsEditor 的「方案」分组）
--
--  用途：把整份 hosts 存成命名快照，切换时一键写回 + 刷新 DNS 缓存。
--  执行时机：**必须先建表再用页面**（新工程不对生产库做 DDL）。
--  目标库：与 AppSettings 里 `DbConnect` 指向的同一个库（远程 MySQL）。
--
--  列宽与可空性必须与实体 Yuandl.Entity/Models/HostsProfile_Info.cs 保持一致：
--  实体是 NOT NULL 的列，这里也要 NOT NULL，否则运行期才会炸 1292 / 1364。
--  本地覆盖模式（SQLite）由 InitTablesIfLocal 自动建表，不需要这份脚本。
-- =============================================================================

CREATE TABLE IF NOT EXISTS `HostsProfile_Info` (
  `Id`          bigint       NOT NULL AUTO_INCREMENT COMMENT '主键',
  `Name`        varchar(100) NOT NULL                COMMENT '方案名（应用层保证同名覆盖）',
  `Content`     text         NOT NULL                COMMENT 'hosts 全文（原样保存，含 CRLF 与注释）',
  `Description` varchar(500) NOT NULL DEFAULT ''     COMMENT '备注',
  `ActiveCount` int          NOT NULL DEFAULT 0      COMMENT '保存时的生效映射条数',
  `CreateBy`    varchar(100)     NULL                COMMENT '创建人',
  `CreateTime`  datetime     NOT NULL                COMMENT '创建时间（本地挂钟，非 UTC）',
  `ModifyBy`    varchar(100)     NULL                COMMENT '更新者',
  `ModifyTime`  datetime         NULL                COMMENT '更新时间',
  PRIMARY KEY (`Id`),
  -- 同名方案只允许一条：保存走「先查后写」，索引兜住并发误插
  UNIQUE KEY `UX_HostsProfile_Name` (`Name`)
) ENGINE = InnoDB
  DEFAULT CHARSET = utf8mb4
  COLLATE = utf8mb4_general_ci
  COMMENT = 'hosts 方案（命名快照）';

-- 验证：
--   SHOW CREATE TABLE `HostsProfile_Info`;
--   SELECT `Id`, `Name`, `ActiveCount`, `ModifyTime` FROM `HostsProfile_Info` ORDER BY `ModifyTime` DESC;
