using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.Entity.Models.DatabaseSync;

/// <summary>
/// 数据库连接配置
/// </summary>
/// <remarks>
/// <para>
/// 搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\VMModel\DatabaseSync\DatabaseConnectionConfig.cs</c>。
/// </para>
/// <para>
/// <b>差异（已登记，结构性）</b>：旧版继承 <c>CommunityToolkit.Mvvm</c> 的
/// <c>ObservableObject</c>、字段用 <c>[ObservableProperty]</c> 标注（供 WPF 绑定做变更通知）。
/// 新架构下界面状态归 Vue、宿主侧只把该对象当 DTO 经桥接 JSON 收发（服务层全文未订阅
/// <c>PropertyChanged</c>），故改为普通自动属性。属性名、类型与默认值**逐项保留**。
/// </para>
/// </remarks>
public class DatabaseConnectionConfig
{
    /// <summary>
    /// 连接名称
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 数据库类型
    /// </summary>
    public DatabaseTypeEnum DatabaseType { get; set; } = DatabaseTypeEnum.MySQL;

    /// <summary>
    /// 连接字符串
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// 服务器地址
    /// </summary>
    public string Server { get; set; } = string.Empty;

    /// <summary>
    /// 端口号
    /// </summary>
    public int Port { get; set; } = 3306;

    /// <summary>
    /// 数据库名称
    /// </summary>
    public string Database { get; set; } = string.Empty;

    /// <summary>
    /// 用户名
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// 密码
    /// </summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// 其他连接选项（额外参数）
    /// </summary>
    public Dictionary<string, string> Options { get; set; } = new();

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreateTime { get; set; } = DateTime.Now;

    /// <summary>
    /// 修改时间
    /// </summary>
    public DateTime? ModifyTime { get; set; }

    /// <summary>
    /// 是否启用
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// 是否集成安全（Windows认证）
    /// </summary>
    public bool? IntegratedSecurity { get; set; }

    /// <summary>
    /// 原始连接字符串
    /// </summary>
    public string? OriginalConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// 是否使用SSL
    /// </summary>
    public bool? UseSSL { get; set; }

    /// <summary>
    /// 连接超时（秒）
    /// </summary>
    public int? ConnectionTimeout { get; set; }

    /// <summary>
    /// 字符集编码
    /// </summary>
    public string? Charset { get; set; } = string.Empty;

    /// <summary>
    /// 测试连接
    /// </summary>
    /// <returns>连接是否成功</returns>
    public bool TestConnection()
    {
        // 旧实现的占位方法（永不返回 false，实际连接测试走 IDatabaseSyncService.TestConnection）
        return true;
    }
}
