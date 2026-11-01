// 【模块】Yuandl.Services.Desktop/Home/NavigationCardStore.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using SqlSugar;
using Yuandl.Services.Data;
using Yuandl.Entity.Enums;
using Yuandl.Entity.Models;

namespace Yuandl.Services.Desktop.Home;

/// <summary>
/// 导航卡片（<see cref="NavigationCard"/>）的读取与快捷键落库。
/// </summary>
/// <remarks>
/// <para>
/// 本类承载两类职责：卡片墙的读取（供「概览」页渲染）、
/// 按 <c>KeyboardValue</c> 反查卡片（供全局热键按下时找目标）。
/// </para>
/// <para>
/// <b>连接来源</b>：默认走 <see cref="AppDatabase"/>（远程 TiDB，表已存在 **16 行**存量配置）。
/// 若设置了环境变量 <c>YUANDL_NAVCARD_DB</c>，则改用该路径的本地 SQLite
/// （<b>测试 / 离线覆盖模式</b>，e2e 借此隔离，绝不往用户生产库写数据）。
/// </para>
/// <para>
/// <b>建表策略</b>：只有本地覆盖模式才 <c>InitTables</c>；远程库的 <c>NavigationCard</c>
/// 表本就存在（已只读探测证实），**不对生产库做 DDL**。
/// </para>
/// </remarks>
internal sealed class NavigationCardStore : IDisposable
{
    /// <summary>
    /// 覆盖库文件路径的环境变量名（测试 / 离线模式）。
    /// </summary>
    public const string DatabaseFileEnvVar = "YUANDL_NAVCARD_DB";

    private readonly SqlSugarScope _db;
    private readonly bool _ownsClient;
    private readonly object _gate = new();

    private NavigationCardStore(SqlSugarScope client, string target, bool ownsClient)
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
    /// 解析连接并创建卡片库。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>本方法不抛</b>：建表/连库失败一律折成 <c>Error</c> 返回。卡片墙、收藏、
    /// 卡片快捷键都是**可降级**功能（前端拿到 Error 会显示"卡片库不可用"），
    /// 而抛出去会穿过没有 try/catch 的 <c>HomeCards</c> 直达界面，
    /// 把 SqlSugar 那句与病因毫不相干的"属性需要 get set"糊到用户脸上
    /// （真因通常是 <c>Database:Provider</c> 与连接串不匹配）。
    /// </remarks>
    /// <returns>成功时 <c>Store</c> 非空；失败（数据库未配置 / 连不上 / 建表失败）时返回<see langword="null"/> 与原因，由调用方回 <c>{ok:false, code:"DbNotConfigured"}</c>。</returns>
    public static (NavigationCardStore? Store, string? Error) Create()
    {
        try
        {
            string? overrideFile = Environment.GetEnvironmentVariable(DatabaseFileEnvVar);
            if (!string.IsNullOrWhiteSpace(overrideFile))
            {
                string full = Path.GetFullPath(overrideFile);
                SqlSugarScope local = AppDatabase.OpenLocalSqlite(full);
                var localStore = new NavigationCardStore(local, $"Sqlite {full}", ownsClient: true)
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

            // 远程库：表已存在，**不建表**；但若整个应用被重定向到本地 SQLite
            // （YUANDL_DB_CONNECTION + YUANDL_DB_TYPE=Sqlite 的 e2e 隔离模式），则允许建表。
            AppDatabase.Shared.InitTablesIfLocal(client!, typeof(NavigationCard));
            return (new NavigationCardStore(client!, AppDatabase.Shared.Description, ownsClient: false), null);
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
            _db.CodeFirst.InitTables(typeof(NavigationCard));
        }
    }

    /// <summary>
    /// 取**启用中**的卡片。
    /// </summary>
    /// <remarks>
    /// 即 <c>Where(x =&gt; x.Status)</c>，按主键序返回。
    /// </remarks>
    /// <returns>启用中的卡片列表，按 <c>Id</c> 升序；无数据时为空列表（非 <c>null</c>）。</returns>
    public List<NavigationCard> QueryEnabled()
    {
        lock (_gate)
        {
            return _db.Queryable<NavigationCard>().Where(x => x.Status).OrderBy(x => x.Id).ToList();
        }
    }

    /// <summary>
    /// 按快捷键文本反查卡片。
    /// </summary>
    /// <param name="keyboardValue">如 <c>Ctrl + D</c>，需与库中 <c>KeyboardValue</c> 完全一致。</param>
    /// <returns>命中的第一张卡片；无匹配时返回 <see langword="null"/>（不抛异常）。</returns>
    public NavigationCard? FindByKeyboardValue(string keyboardValue)
    {
        lock (_gate)
        {
            return _db.Queryable<NavigationCard>()
                .Where(a => a.KeyboardValue == keyboardValue)
                .First();
        }
    }

    /// <summary>
    /// 该快捷键文本是否已被**别的**卡片占用。
    /// </summary>
    /// <remarks>
    /// 以 <c>HotkeyCode.ToString()</c> 的文本为唯一键、排除自身 <c>Id</c>。
    /// </remarks>
    /// <param name="keyboardValue">拟占用的快捷键文本，如 <c>Ctrl + Shift + G</c>。</param>
    /// <param name="excludeId">要排除的卡片主键（编辑场景传自身 <c>Id</c>；新增场景传 <c>0</c>）。</param>
    /// <returns>已被其他卡片占用时返回 <c>true</c>；否则 <c>false</c>。</returns>
    public bool IsKeyboardValueTaken(string keyboardValue, int excludeId)
    {
        lock (_gate)
        {
            return _db.Queryable<NavigationCard>()
                .Where(a => a.KeyboardValue == keyboardValue && a.Id != excludeId)
                .Any();
        }
    }

    /// <summary>
    /// 按**旧页面类名**查一张卡片（收藏状态、标题等）。
    /// </summary>
    /// <remarks>
    /// 用 <c>First()</c> 而非 <c>Single()</c>：库中同名若重复（历史脏数据）不应抛异常，
    /// 取第一条即可。
    /// </remarks>
    /// <param name="name">旧页面类名（<c>NavigationCard.Name</c>），允许前后空白；空值直接短路。</param>
    /// <returns>命中的卡片；未收藏或 <paramref name="name"/> 为空时返回 <see langword="null"/>。</returns>
    public NavigationCard? FindByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        string key = name.Trim();
        lock (_gate)
        {
            return _db.Queryable<NavigationCard>()
                .Where(a => a.Name == key)
                .OrderBy(a => a.Id)
                .First();
        }
    }

    /// <summary>
    /// 页面类名是否已被收藏（卡片存在即已收藏）。
    /// </summary>
    /// <remarks>
    /// <b>判据是 <c>Any()</c> —— 卡片存在即已收藏</b>：
    /// 库里那 16 行存量卡片全部是收藏出来的（<c>ToolType</c> 非 <c>Node</c> 的都算收藏项），
    /// 而 <c>IsFollow</c> 列从未被读取过，只作为写入时置位。
    /// </remarks>
    /// <param name="name">旧页面类名（<c>NavigationCard.Name</c>），允许前后空白。</param>
    /// <returns>库中存在同名卡片即返回 <c>true</c>；<paramref name="name"/> 为空或无该行返回 <c>false</c>。</returns>
    public bool ExistsByName(string? name) => FindByName(name) is not null;

    /// <summary>
    /// 收藏旧页面（插入一行卡片），返回新行主键；已存在时返回既有行主键。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 插入分支：<c>Status = true</c>、<c>IsFollow = true</c>、<c>Name / Title / Description / Icon</c>
    /// 取自当前页导航项、<c>ToolType</c> 取该页所属组、<c>Shortcut = new object()</c>（写入后即 <c>{}</c>）。
    /// </para>
    /// <para>
    /// 🔴 <c>Id</c> 是 <c>IsIdentity</c> —— 插入必须走 <c>ExecuteReturnIdentity</c> 回读真实主键，
    /// 不能拿 CLR 上的 <c>0</c> 当主键用。
    /// </para>
    /// <para>
    /// 🔴 <c>IsFollow</c> 单列已存在却为 false 的情况（理论上不该有）也一并纠正：
    /// 收藏是"确保它为 true"，而不是"只插新行"。
    /// </para>
    /// </remarks>
    /// <param name="name">页面类名（<c>NavigationCard.Name</c>，也是收藏键）。</param>
    /// <param name="title">卡片标题（当前页导航项标题）。</param>
    /// <param name="description">卡片描述；无该字段时传空串。</param>
    /// <param name="icon">Fluent 图标名（如 <c>Bug24</c>）；未知传空串走兜底字形。</param>
    /// <param name="toolType">该页所属工具组。</param>
    /// <param name="isSystem">是否为系统（Node 组）页 —— Node 组页不显示收藏按钮，但接口仍照收。</param>
    /// <returns>该卡片的真实主键（新建行走 <c>ExecuteReturnIdentity</c> 回读；已存在行返回既有 <c>Id</c>）。</returns>
    public int AddFavorite(
        string name,
        string title,
        string description,
        string icon,
        PageToolEnum toolType,
        bool isSystem)
    {
        lock (_gate)
        {
            NavigationCard? existing = _db.Queryable<NavigationCard>()
                .Where(a => a.Name == name)
                .OrderBy(a => a.Id)
                .First();

            if (existing is not null)
            {
                // 已存在：只把 IsFollow 纠正为 true（单列更新，不碰其余列）。
                if (!existing.IsFollow)
                {
                    _db.Updateable<NavigationCard>()
                        .SetColumns(a => a.IsFollow == true)
                        .SetColumns(a => a.ModifyTime == DateTime.Now)
                        .Where(a => a.Id == existing.Id)
                        .ExecuteCommand();
                }

                return existing.Id;
            }

            var model = new NavigationCard
            {
                // 固定取值：Status=true, IsFollow=true, Shortcut 置空对象（列落 "{}"）
                Status = true,
                IsFollow = true,
                Name = name,
                Title = title,
                Description = description,
                Icon = icon,
                ToolType = toolType,
                isSystem = isSystem,
                Shortcut = "{}",
                // 🔴 KeyboardValue 显式置 null —— 新收藏的卡片不该凭空带一个全局热键。
                KeyboardValue = null,
            };

            return _db.Insertable(model).ExecuteReturnIdentity();
        }
    }

    /// <summary>
    /// 取消收藏（按 <c>Name</c> 删除卡片行），返回是否真的删掉了行。
    /// </summary>
    /// <remarks>
    /// 对应旧 <c>MainWindowViewModel.OnFollowButton</c> 的删除分支：
    /// <c>Deleteable&lt;NavigationCard&gt;().Where(a =&gt; a.Name == SelectedItem.Name).ExecuteCommand()</c>。
    /// </remarks>
    /// <param name="name">旧页面类名（<c>NavigationCard.Name</c>），允许前后空白；空值直接返回 <c>false</c>。</param>
    /// <returns>实际删除的行数大于 0 时为 <c>true</c>；该卡片本不存在或 <paramref name="name"/> 为空时为 <c>false</c>。</returns>
    public bool RemoveFavorite(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        string key = name.Trim();
        lock (_gate)
        {
            return _db.Deleteable<NavigationCard>()
                .Where(a => a.Name == key)
                .ExecuteCommand() > 0;
        }
    }

    /// <summary>
    /// 只更新快捷键三列。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>必须显式列列名</b>，不能用 <c>Updateable(entity)</c> 一把梭：
    /// 那会把未提交的列以 CLR 默认值落库（README §6.47 已在该坑上栽过）。
    /// 本方法只提交 <see cref="NavigationCard.Shortcut"/> / <see cref="NavigationCard.KeyboardValue"/> /
    /// <c>DateEntityTkey&lt;Tkey&gt;.ModifyTime</c> 三列，其余列原样不动。
    /// </remarks>
    /// <param name="id">目标卡片主键。</param>
    /// <param name="shortcutJson">快捷键配置 JSON（无快捷键时传 <c>"{}"</c>）。</param>
    /// <param name="keyboardValue">全局热键文本；为 <see langword="null"/> 表示清除热键。</param>
    /// <returns>受影响行数大于 0 时为 <c>true</c>；主键不存在时为 <c>false</c>。</returns>
    public bool UpdateShortcut(int id, string shortcutJson, string? keyboardValue)
    {
        lock (_gate)
        {
            return _db.Updateable<NavigationCard>()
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
