// 【模块】src/Yuandl.Services/Data/AppTable.cs
// 【前端入口】经宿主桥接 NativeBridge.Hosts.Profiles、NativeBridge.Data 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Text.Json;
using SqlSugar;

namespace Yuandl.Services.Data;

/// <summary>
/// 应用表（页面领域数据）的非泛型 CRUD 契约。
/// </summary>
/// <remarks>
/// <para>
/// 存在的意义：桥接参数只支持字符串，而表名在运行期才知道 → 需要一个「非泛型入口 + 泛型实现」
/// 的组合，才能在保持类型安全的同时按表名分发。实现见 <see cref="AppTable{T}"/>。
/// </para>
/// <para>
/// JSON 的序列化/反序列化由实现内部完成（统一走 <c>BridgeJson.Api</c>），
/// 因此桥接层不需要知道任何实体类型。
/// </para>
/// </remarks>
internal interface IAppTable
{
    /// <summary>
    /// 表名（用于诊断输出）。
    /// </summary>
    string Table { get; }

    /// <summary>
    /// 实体类型（用于建表与诊断）。
    /// </summary>
    Type EntityType { get; }

    /// <summary>
    /// 取全表（返回 <c>List&lt;T&gt;</c>；数据量都很小，整表取回后由前端筛选）。
    /// </summary>
    /// <returns>整表实体列表（装箱为 <see cref="object"/>）。</returns>
    object ListAll();

    /// <summary>
    /// 按 JSON 插入一行，返回自增主键（失败 0）。
    /// </summary>
    /// <param name="json">实体 JSON（camelCase）。</param>
    /// <returns>新行自增主键；反序列化失败返回 0。</returns>
    int Insert(string json);

    /// <summary>
    /// 按 JSON 数组批量插入，返回受影响行数。
    /// </summary>
    /// <param name="json">实体 JSON 数组。</param>
    /// <returns>受影响行数；空数组或反序列化失败返回 0。</returns>
    int InsertMany(string json);

    /// <summary>
    /// 按 JSON 更新一行（主键取自实体本身，SqlSugar 依 <c>IsPrimaryKey</c> 生成 WHERE）。
    /// </summary>
    /// <param name="json">实体 JSON。</param>
    /// <returns>受影响行数；主键缺失、行不存在或未提供任何可更新列时返回 0。</returns>
    int Update(string json);

    /// <summary>
    /// 按主键删除。
    /// </summary>
    /// <param name="id">主键。</param>
    /// <returns>受影响行数（0 表示不存在该主键）。</returns>
    int Delete(int id);

    /// <summary>
    /// 按主键批量删除。
    /// </summary>
    /// <param name="ids">主键集合。</param>
    /// <returns>受影响行数；空集合返回 0。</returns>
    int DeleteMany(int[] ids);
}

/// <summary>
/// 应用表的泛型实现 —— 所有表共用这一份 CRUD 逻辑。
/// </summary>
/// <remarks>
/// 只做单表 CRUD。复杂查询（联表、分组、业务规则）不该塞进这里，
/// 页面专用逻辑仍放各功能自己的 Store（如 <c>PortProxyStore</c>），保持开闭原则。
/// </remarks>
/// <typeparam name="T">实体类型。</typeparam>
internal sealed class AppTable<T> : IAppTable
    where T : class, new()
{
    /// <summary>
    /// 复用的数据库客户端（全应用共用一个 <see cref="SqlSugarScope"/>）。
    /// </summary>
    private readonly SqlSugarScope _db;

    /// <summary>
    /// 构造指定实体的 CRUD 入口。
    /// </summary>
    /// <param name="db">已初始化的数据库客户端。</param>
    public AppTable(SqlSugarScope db)
    {
        _db = db;
    }

    /// <inheritdoc />
    public string Table { get; } = typeof(T).Name;

    /// <inheritdoc />
    public Type EntityType => typeof(T);

    /// <inheritdoc />
    /// <returns>整表实体列表（装箱为 <see cref="object"/>）；空表时返回空列表而非 <c>null</c>。</returns>
    public object ListAll() => _db.Queryable<T>().ToList();

    /// <inheritdoc />
    /// <returns>新行的自增主键；<paramref name="json"/> 反序列化为 <c>null</c> 时返回 0（不落库）。</returns>
    /// <remarks>
    /// 与 <see cref="Update"/> 相反，插入是「全集」语义：SqlSugar 会写入全部映射列，
    /// 因此调用方<b>必须</b>提供远程库中 <c>NOT NULL</c> 且无 DB 默认值的列
    /// （尤其审计列 <c>CreateTime</c>，漏传会以 <c>0001-01-01</c> 落库并报 1292）。
    /// 各列可空性见 <c>docs/_ledger/07-remote-baseline.md</c>。
    /// </remarks>
    public int Insert(string json)
    {
        T? entity = BridgeJson.Deserialize<T>(json);
        return entity is null ? 0 : _db.Insertable(entity).ExecuteReturnIdentity();
    }

    /// <inheritdoc />
    /// <returns>受影响行数（即实际写入的行数）；空数组或反序列化失败返回 0。</returns>
    public int InsertMany(string json)
    {
        List<T>? list = BridgeJson.Deserialize<List<T>>(json);
        return list is null or { Count: 0 } ? 0 : _db.Insertable(list).ExecuteCommand();
    }

    /// <inheritdoc />
    /// <returns>受影响行数；JSON 为 <c>null</c>、主键为 0、JSON 未提供任何可更新列或目标行不存在时均返回 0。</returns>
    /// <remarks>
    /// <para>
    /// <b>PATCH 语义</b>：只更新 JSON 里<b>真正出现</b>的列，未出现的列保持库中原值。
    /// </para>
    /// <para>
    /// 🔴 不走 <c>_db.Updateable(entity).ExecuteCommand()</c> 一把梭的原因：SqlSugar 对
    /// <c>Updateable(entity)</c> 默认写<b>全部</b>映射列，前端没给的列会以 CLR 默认值落库 ——
    /// <c>DateTime</c> 变 <c>0001-01-01</c>（撞远程库 <c>datetime NOT NULL</c>，报 1292）、
    /// 审计列被清成 NULL、<c>bool</c> 变 false。先按主键取现行、再用提供的键覆盖，
    /// 等价于 SQL 的 <c>UPDATE ... SET 仅提供的列</c>，且不依赖 SqlSugar 列名解析细节。
    /// </para>
    /// <para>
    /// 代价是「读一次 + 写一次」两次往返（远程库各约几十毫秒）。桌面单用户场景可接受；
    /// 若将来出现并发写，应改为带 <c>Where</c> 的条件更新。
    /// </para>
    /// </remarks>
    public int Update(string json)
    {
        T? incoming = BridgeJson.Deserialize<T>(json);
        if (incoming is null) return 0;

        EntityInfo entity = _db.EntityMaintenance.GetEntityInfo<T>();
        EntityColumnInfo? primaryKey = entity.Columns.FirstOrDefault(c => c.IsPrimarykey);
        if (primaryKey is null) return 0;

        object? idValue = primaryKey.PropertyInfo.GetValue(incoming);
        if (idValue is null || Convert.ToInt64(idValue) == 0) return 0;

        HashSet<string> provided = ReadProvidedKeys(json);
        if (provided.Count == 0) return 0;

        T? existing = _db.Queryable<T>().InSingle(idValue);
        if (existing is null) return 0;

        foreach (EntityColumnInfo column in entity.Columns)
        {
            if (column.IsPrimarykey || !provided.Contains(column.PropertyName)) continue;
            column.PropertyInfo.SetValue(existing, column.PropertyInfo.GetValue(incoming));
        }

        return _db.Updateable(existing).ExecuteCommand();
    }

    /// <summary>
    /// 读出 JSON 对象里出现过的属性名（大小写不敏感，用于界定「要改哪些列」）。
    /// </summary>
    /// <param name="json">实体 JSON（camelCase）。</param>
    /// <returns>JSON 顶层出现过的属性名集合（大小写不敏感）；非对象 JSON 返回空集合。</returns>
    private static HashSet<string> ReadProvidedKeys(string json)
    {
        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return keys;
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            keys.Add(property.Name);
        }
        return keys;
    }

    /// <inheritdoc />
    /// <returns>受影响行数；主键不存在时返回 0，不抛异常。</returns>
    public int Delete(int id) => _db.Deleteable<T>().In(id).ExecuteCommand();

    /// <inheritdoc />
    /// <returns>受影响行数；<paramref name="ids"/> 为空数组时直接返回 0，不发 SQL。</returns>
    public int DeleteMany(int[] ids) =>
        ids.Length == 0 ? 0 : _db.Deleteable<T>().In(ids).ExecuteCommand();
}
