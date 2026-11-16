-- =============================================================================
--  远程桌面连接表加收藏列（2026-11-16）
--
--  用途：远程桌面的「收藏」从浏览器 localStorage 迁到数据库（用户确认收藏全部入库）。
--  执行时机：先执行本脚本再启动新版宿主（旧版宿主不认识该列，互不影响）。
--  目标库：与 AppSettings 里 `DbConnect` 指向的同一个库（远程 MySQL / TiDB）。
--
--  🔴 只做**最小加列**：不改类型、不删列、不动既有行。既有 4 行连接默认 Favorite = 0。
--  🔴 幂等：重复执行会因列已存在报 1060，属预期；用下面的检查语句判重。
-- =============================================================================

-- 判重（返回 1 行说明列已存在，跳过 ALTER）：
--   SHOW COLUMNS FROM `RdpConnection_Info` LIKE 'Favorite';

ALTER TABLE `RdpConnection_Info`
  ADD COLUMN `Favorite` tinyint(1) NOT NULL DEFAULT 0 COMMENT '是否收藏（0 否 / 1 是）' AFTER `PassWord`;

-- 验证：
--   SELECT `Id`, `Name`, `Host`, `Favorite` FROM `RdpConnection_Info` ORDER BY `Favorite` DESC, `Id`;
