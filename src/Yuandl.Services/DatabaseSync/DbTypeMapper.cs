// 【模块】src/Yuandl.Services/DatabaseSync/DbTypeMapper.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using SqlSugar;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.Services.DatabaseSync;

/// <summary>
/// 数据库类型 → C# 类型的反向映射注册表
/// 各 Provider 静态构造调用 <see cref="Register"/> 注册映射，供全局静态 <see cref="GetCSharpType"/> 使用
/// </summary>
public static class DbTypeMapper
{
    /// <summary>
    /// 各数据库类型映射表（DatabaseTypeEnum → 映射字典）
    /// 由各 Provider 的静态构造调用 Register 填充
    /// </summary>
    private static readonly Dictionary<DatabaseTypeEnum, Dictionary<string, Func<string, Type>>> DbTypeMaps = new();

    /// <summary>
    /// 注册指定数据库类型的映射字典（各 Provider 静态构造调用）
    /// </summary>
    /// <param name="dbType">数据库类型</param>
    /// <param name="map">该数据库类型 → C# 类型映射字典</param>
    public static void Register(DatabaseTypeEnum dbType, Dictionary<string, Func<string, Type>> map)
    {
        DbTypeMaps[dbType] = map;
    }

    /// <summary>
    /// 根据数据库类型和数据类型获取对应的 C# 类型（全局静态 API）
    /// </summary>
    /// <param name="dbType">SqlSugar 数据库类型</param>
    /// <param name="dbDataType">数据库数据类型名（可能带精度，如 varchar(255)）</param>
    /// <returns>对应的 C# 类型，未注册时返回 object</returns>
    public static Type GetCSharpType(DbType dbType, string dbDataType)
    {
        if (dbDataType.IsNullOrEmpty())
            return typeof(object);

        var lowerType = dbDataType.ToLowerInvariant();

        // 处理带精度的类型（如 varchar(255), decimal(18,2)）：用范围运算符截取基础类型名，避免 Split 产生中间数组
        var parenIndex = lowerType.IndexOf('(');
        var baseType = (parenIndex >= 0 ? lowerType[..parenIndex] : lowerType).Trim();

        // 将 SqlSugar DbType 显式映射为自定义 DatabaseTypeEnum（避免枚举 int 值强转导致错位）
        var enumType = ToDatabaseTypeEnum(dbType);
        if (enumType == null)
            return typeof(object);

        if (DbTypeMaps.TryGetValue(enumType.Value, out var map))
            return GetTypeFromMap(map, baseType, dbDataType);

        // 未注册：返回 object
        return typeof(object);
    }

    /// <summary>
    /// 将 SqlSugar DbType 显式映射为自定义 DatabaseTypeEnum（Access 对应 DbType.Custom）
    /// </summary>
    /// <param name="dbType">SqlSugar 数据库类型</param>
    /// <returns>对应的 <see cref="DatabaseTypeEnum"/>；不支持的类型返回 <see langword="null"/>。</returns>
    private static DatabaseTypeEnum? ToDatabaseTypeEnum(DbType dbType)
    {
        return dbType switch
        {
            DbType.MySql => DatabaseTypeEnum.MySQL,
            DbType.SqlServer => DatabaseTypeEnum.SQLServer,
            DbType.Oracle => DatabaseTypeEnum.Oracle,
            DbType.PostgreSQL => DatabaseTypeEnum.PostgreSQL,
            DbType.Sqlite => DatabaseTypeEnum.SQLite,
            DbType.Custom => DatabaseTypeEnum.Access,
            _ => null
        };
    }

    /// <summary>
    /// 从映射字典中按基础类型名查找 C# 类型（精确匹配优先，其次包含关系匹配）
    /// </summary>
    /// <param name="map">该数据库类型的映射字典</param>
    /// <param name="baseType">去掉精度后的类型名（小写）</param>
    /// <param name="originalType">原始类型文本（可能带精度），传给映射函数</param>
    /// <returns>匹配到的 C# 类型；无匹配时返回 <see cref="object"/>。</returns>
    private static Type GetTypeFromMap(
        Dictionary<string, Func<string, Type>> map,
        string baseType,
        string originalType)
    {
        if (map.TryGetValue(baseType, out var typeFunc))
            return typeFunc(originalType);

        // 特殊匹配：包含关系
        foreach (var key in map.Keys)
        {
            if (baseType.Contains(key) || key.Contains(baseType))
                return map[key](originalType);
        }

        return typeof(object);
    }
}
