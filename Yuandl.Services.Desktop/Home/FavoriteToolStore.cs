// 【模块】Yuandl.Services.Desktop/Home/FavoriteToolStore.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using SqlSugar;
using Yuandl.Services.Data;
using Yuandl.Entity.Models;

namespace Yuandl.Services.Desktop.Home;

/// <summary>
/// 首页收藏（<see cref="FavoriteToolInfo"/>）的读写，以及按热键文本反查收藏项。
/// </summary>
/// <remarks>
/// <para>
/// 承载两类职责：首页「常用工具」的读取、按 <c>KeyboardValue</c> 反查目标（供全局热键命中）。
/// </para>
/// <para>
/// <b>连接来源</b>：默认走 <see cref="AppDatabase"/>（远程 TiDB）；设置了环境变量
/// <c>YUANDL_FAVORITE_DB</c>（兼容旧的 <c>YUANDL_NAVCARD_DB</c>）时改用该路径的本地 SQLite
/// （测试 / 离线覆盖模式，绝不往生产库写数据）。
/// </para>
/// <para>
/// <b>建表策略</b>：只有本地覆盖模式或整体重定向到 SQLite 时才 <c>InitTables</c>；
/// 远程库需先执行 <c>docs/sql/2026-11-16-favorite-tool.sql</c>（新工程不对生产库做 DDL）。
/// </para>
/// </remarks>
internal sealed class FavoriteToolStore : IDisposable
{
    /// <summary>
    /// 覆盖库文件路径的环境变量名（测试 / 离线模式）。
    /// </summary>
    public const string DatabaseFileEnvVar = "YUANDL_FAVORITE_DB";

    /// <summary>
    /// 兼容旧名的覆盖库文件环境变量（<c>YUANDL_NAVCARD_DB</c>），e2e 脚本沿用旧值也能隔离。
    /// </summary>
    public const string LegacyDatabaseFileEnvVar = "YUANDL_NAVCARD_DB";

    private readonly SqlSugarScope _db;
    private readonly bool _ownsClient;
    private readonly object _gate = new();

    private FavoriteToolStore(SqlSugarScope client, string target, bool ownsClient)
    {
        _db = client;
        Target = target;
        _ownsClient = ownsClient;
    }

    /// <summary>
    /// 本地覆盖模式下的库文件绝对路径；远程模式下为 <see langword="null"/>。
    /// </summary>
    public string? DatabaseFile { get; private init; }

    /// <summary>
    /// 目标描述（脱敏，排障与 e2e 断言用）。
    /// </summary>
    public string Target { get; }

    /// <summary>
    /// 解析连接并创建收藏库。
    /// </summary>
    /// <remarks>
    /// 🔴 本方法不抛：建表 / 连库失败一律折成 <c>Error</c> 返回 —— 收藏与快捷键是**可降级**功能，
    /// 抛出去会穿过没有 try/catch 的桥接方法直达界面。
    /// </remarks>
    /// <returns>成功时 <c>Store</c> 非空；失败（数据库未配置 / 连不上 / 建表失败）时返回 <see langword="null"/> 与原因。</returns>
    public static (FavoriteToolStore? Store, string? Error) Create()
    {
        try
        {
            string? overrideFile = Environment.GetEnvironmentVariable(DatabaseFileEnvVar);
            if (string.IsNullOrWhiteSpace(overrideFile))
            {
                overrideFile = Environment.GetEnvironmentVariable(LegacyDatabaseFileEnvVar);
            }

            if (!string.IsNullOrWhiteSpace(overrideFile))
            {
                string full = Path.GetFullPath(overrideFile);
                SqlSugarScope local = AppDatabase.OpenLocalSqlite(full);
                var localStore = new FavoriteToolStore(local, $"Sqlite {full}", ownsClient: true)
                {
                    DatabaseFile = full,
                };

                try
                {
                    localStore.InitTable();
                }
                catch
                {
                    // 建表失败就别把这个半开的本地客户端漏在后台
                    localStore.Dispose();
                    throw;
                }

                return (localStore, null);
            }

            if (!AppDatabase.Shared.TryGetClient(out SqlSugarScope? client, out string? problem))
            {
                return (null, problem);
            }

            // 远程库：表由 SQL 脚本建好，**不建表**；整体重定向到本地 SQLite（e2e 隔离）时允许建表
            AppDatabase.Shared.InitTablesIfLocal(client!, typeof(FavoriteToolInfo));
            return (new FavoriteToolStore(client!, AppDatabase.Shared.Description, ownsClient: false), null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// 建表（仅本地覆盖模式调用；SqlSugar 的 <c>InitTables</c> 幂等）。
    /// </summary>
    private void InitTable()
    {
        lock (_gate)
        {
            _db.CodeFirst.InitTables(typeof(FavoriteToolInfo));
        }
    }

    /// <summary>
    /// 取全部收藏项（不筛启用位 —— 本表没有该列，有行即收藏）。
    /// </summary>
    /// <returns>按 <c>Rank</c> 升序、再按主键升序的收藏项；无数据时为空列表（非 <c>null</c>）。</returns>
    public List<FavoriteToolInfo> QueryAll()
    {
        lock (_gate)
        {
            return _db.Queryable<FavoriteToolInfo>()
                .OrderBy(x => x.Rank)
                .OrderBy(x => x.Id)
                .ToList();
        }
    }

    /// <summary>
    /// 按路由查一条收藏项。
    /// </summary>
    /// <param name="route">前端路由路径，允许前后空白；空值直接短路。</param>
    /// <returns>命中的收藏项；未收藏或 <paramref name="route"/> 为空时返回 <see langword="null"/>。</returns>
    public FavoriteToolInfo? FindByRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return null;
        }

        string key = route.Trim();
        lock (_gate)
        {
            return _db.Queryable<FavoriteToolInfo>()
                .Where(a => a.Route == key)
                .First();
        }
    }

    /// <summary>
    /// 按主键查一条收藏项。
    /// </summary>
    /// <param name="id">收藏项主键。</param>
    /// <returns>命中的收藏项；主键不存在时返回 <see langword="null"/>。</returns>
    public FavoriteToolInfo? FindById(int id)
    {
        lock (_gate)
        {
            return _db.Queryable<FavoriteToolInfo>().Where(a => a.Id == id).First();
        }
    }

    /// <summary>
    /// 按快捷键文本反查收藏项。
    /// </summary>
    /// <param name="keyboardValue">如 <c>Ctrl + D</c>，需与库中 <c>KeyboardValue</c> 完全一致。</param>
    /// <returns>命中的第一条；无匹配时返回 <see langword="null"/>（不抛异常）。</returns>
    public FavoriteToolInfo? FindByKeyboardValue(string keyboardValue)
    {
        lock (_gate)
        {
            return _db.Queryable<FavoriteToolInfo>()
                .Where(a => a.KeyboardValue == keyboardValue)
                .OrderBy(a => a.Id)
                .First();
        }
    }

    /// <summary>
    /// 该快捷键文本是否已被**别的**收藏项占用。
    /// </summary>
    /// <param name="keyboardValue">拟占用的快捷键文本，如 <c>Ctrl + Shift + G</c>。</param>
    /// <param name="excludeId">要排除的主键（编辑场景传自身 <c>Id</c>；新增场景传 <c>0</c>）。</param>
    /// <returns>已被其他收藏项占用时返回 <see langword="true"/>；否则 <c>false</c>。</returns>
    public bool IsKeyboardValueTaken(string keyboardValue, int excludeId)
    {
        lock (_gate)
        {
            return _db.Queryable<FavoriteToolInfo>()
                .Where(a => a.KeyboardValue == keyboardValue && a.Id != excludeId)
                .Any();
        }
    }

    /// <summary>
    /// 收藏一个路由（已存在则原样返回既有主键），新行排在末尾。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>Id</c> 是 <c>IsIdentity</c> —— 插入必须走 <c>ExecuteReturnIdentity</c> 回读真实主键。
    /// </remarks>
    /// <param name="route">前端路由路径（收藏键）。</param>
    /// <returns>该收藏项的真实主键；已存在时返回既有主键，<paramref name="route"/> 为空时返回 <c>0</c>。</returns>
    public int AddFavorite(string route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return 0;
        }

        string key = route.Trim();
        lock (_gate)
        {
            FavoriteToolInfo? existing = _db.Queryable<FavoriteToolInfo>()
                .Where(a => a.Route == key)
                .First();

            if (existing is not null)
            {
                return existing.Id;
            }

            // 新行排末尾：取当前最大 Rank + 1（空表从 10 起，留出手工插队的余地）
            FavoriteToolInfo? last = _db.Queryable<FavoriteToolInfo>()
                .OrderBy(a => a.Rank, OrderByType.Desc)
                .OrderBy(a => a.Id, OrderByType.Desc)
                .First();

            var model = new FavoriteToolInfo
            {
                Route = key,
                Rank = (last?.Rank ?? 0) + 10,
                Shortcut = "{}",
                // 🔴 新收藏不带全局热键
                KeyboardValue = null,
            };

            return _db.Insertable(model).ExecuteReturnIdentity();
        }
    }

    /// <summary>
    /// 取消收藏（按路由删除），返回是否真的删掉了行。
    /// </summary>
    /// <param name="route">前端路由路径，允许前后空白；空值直接返回 <c>false</c>。</param>
    /// <returns>实际删除的行数大于 0 时为 <c>true</c>。</returns>
    public bool RemoveFavorite(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return false;
        }

        string key = route.Trim();
        lock (_gate)
        {
            return _db.Deleteable<FavoriteToolInfo>()
                .Where(a => a.Route == key)
                .ExecuteCommand() > 0;
        }
    }

    /// <summary>
    /// 只更新快捷键三列（<c>Shortcut</c> / <c>KeyboardValue</c> / <c>ModifyTime</c>）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须显式列列名，不能用 <c>Updateable(entity)</c> 一把梭 —— 那会把未提交的列以
    /// CLR 默认值落库。
    /// </remarks>
    /// <param name="id">目标收藏项主键。</param>
    /// <param name="shortcutJson">快捷键配置 JSON（无快捷键时传 <c>"{}"</c>）。</param>
    /// <param name="keyboardValue">全局热键文本；<see langword="null"/> 表示清除热键。</param>
    /// <returns>受影响行数大于 0 时为 <c>true</c>；主键不存在时为 <c>false</c>。</returns>
    public bool UpdateShortcut(int id, string shortcutJson, string? keyboardValue)
    {
        lock (_gate)
        {
            return _db.Updateable<FavoriteToolInfo>()
                .SetColumns(a => a.Shortcut == shortcutJson)
                .SetColumns(a => a.KeyboardValue == keyboardValue)
                .SetColumns(a => a.ModifyTime == DateTime.Now)
                .Where(a => a.Id == id)
                .ExecuteCommand() > 0;
        }
    }

    /// <summary>
    /// 释放客户端（共享客户端不在此处释放，它随应用存活）。
    /// </summary>
    public void Dispose()
    {
        if (_ownsClient)
        {
            _db.Dispose();
        }
    }
}
