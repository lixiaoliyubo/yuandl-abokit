namespace Yuandl.Entity.VMModel;

/// <summary>
/// APK 信息模型
/// </summary>
/// <remarks>
/// 旧工程继承 ObservableObject（CommunityToolkit）并由 XAML 绑定消费；
/// 新工程服务层装载后经桥接以快照 JSON 回传前端，无需属性通知，
/// 故等价改写为普通 POCO（字段名/默认值与旧源生成属性一致）。
/// </remarks>
public class ApkInfo
{
    /// <summary>
    /// APK 文件路径
    /// </summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>
    /// 包名
    /// </summary>
    public string PackageName { get; set; } = string.Empty;

    /// <summary>
    /// 版本名称
    /// </summary>
    public string VersionName { get; set; } = string.Empty;

    /// <summary>
    /// 版本号
    /// </summary>
    public int VersionCode { get; set; }

    /// <summary>
    /// 应用名称
    /// </summary>
    public string AppName { get; set; } = string.Empty;

    /// <summary>
    /// 最小SDK版本
    /// </summary>
    public int MinSdkVersion { get; set; }

    /// <summary>
    /// 目标SDK版本
    /// </summary>
    public int TargetSdkVersion { get; set; }

    /// <summary>
    /// 文件大小（字节）
    /// </summary>
    public string FileSize { get; set; } = string.Empty;

    /// <summary>
    /// 是否已安装
    /// </summary>
    public bool IsInstalled { get; set; }

    /// <summary>
    /// 是否为系统应用
    /// </summary>
    public bool IsSystem { get; set; }

    /// <summary>
    /// 已安装版本
    /// </summary>
    public string InstalledVersion { get; set; } = string.Empty;

    /// <summary>
    /// 应用图标
    /// </summary>
    public string? Icon { get; set; }
}
