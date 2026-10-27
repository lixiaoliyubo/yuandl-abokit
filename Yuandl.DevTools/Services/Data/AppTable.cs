using System.Text.Json;
using SqlSugar;

namespace Yuandl.DevTools.Services.Data;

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
    object ListAll();

    /// <summary>
    /// 按 JSON 插入一行，返回自增主键（失败 0）。
    /// </summary>
    /// <param name="json">
    /// 实体 JSON（camelCase）。
    /// </param>
    int Insert(string json);

    /// <summary>
    /// 按 JSON 数组批量插入，返回受影响行数。
    /// </summary>
    /// <param name="json">
    /// 实体 JSON 数组。
    /// </param>
    int InsertMany(string json);

    /// <summary>
    /// 按 JSON 更新一行（主键取自实体本身，SqlSugar 依 <c>IsPrimaryKey</c> 生成 WHERE）。
    /// </summary>
    /// <param name="json">
    /// 实体 JSON。
    /// </param>
    int Update(string json);

    /// <summary>
    /// 按主键删除。
    /// </summary>
    /// <param name="id">
    /// 主键。
    /// </param>
    int Delete(int id);

    /// <summary>
    /// 按主键批量删除。
    /// </summary>
    /// <param name="ids">
    /// 主键集合。
    /// </param>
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
    private readonly SqlSugarScope _db;

    public AppTable(SqlSugarScope db)
    {
        _db = db;
    }

    /// <inheritdoc />
    public string Table { get; } = typeof(T).Name;

    /// <inheritdoc />
    public Type EntityType => typeof(T);

    /// <inheritdoc />
    public object ListAll() => _db.Queryable<T>().ToList();

    /// <inheritdoc />
    /// <remarks>
    /// 与 <see cref="Update"/> 相反，插入是「全集」语义：SqlSugar 会写入全部映射列，
    /// 因此调用方<b>必须</b>提供远程库中 <c>NOT NULL</c> 且无 DB 默认值的列
    /// （尤其审计列 <c>CreateTime</c>，漏传会以 <c>0001-01-01</c> 落库并报 1292）。
    /// 各列可空性见 <c>docs/_ledger/07-remote-baseline.md</c>。
    /// </remarks>
    public int Insert(string json)
    {
        T? entity = Bridge.BridgeJson.Deserialize<T>(json);
        return entity is null ? 0 : _db.Insertable(entity).ExecuteReturnIdentity();
    }

    /// <inheritdoc />
    public int InsertMany(string json)
    {
        List<T>? list = Bridge.BridgeJson.Deserialize<List<T>>(json);
        return list is null or { Count: 0 } ? 0 : _db.Insertable(list).ExecuteCommand();
    }

    /// <inheritdoc />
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
        T? incoming = Bridge.BridgeJson.Deserialize<T>(json);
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
    /// <param name="json">
    /// 实体 JSON（camelCase）。
    /// </param>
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
    public int Delete(int id) => _db.Deleteable<T>().In(id).ExecuteCommand();

    /// <inheritdoc />
    public int DeleteMany(int[] ids) =>
        ids.Length == 0 ? 0 : _db.Deleteable<T>().In(ids).ExecuteCommand();
}
