// 【模块】src/Yuandl.Entity/ExtModels/EnvironmentCheckResult.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.ExtModels;

/// <summary>
/// 环境检查结果
/// </summary>
public class EnvironmentCheckResult
{
    /// <summary>
    /// 是否安装了Java环境
    /// </summary>
    public bool HasJava { get; set; }

    /// <summary>
    /// 是否安装了ADB工具
    /// </summary>
    public bool HasPlatformTools { get; set; }

    /// <summary>
    /// 是否安装了模拟器
    /// </summary>
    public bool HasEmulator { get; set; }

    /// <summary>
    /// 是否安装了系统镜像
    /// </summary>
    public bool HasSystemImages { get; set; }

    /// <summary>
    /// 是否安装了打包工具
    /// </summary>
    public bool HasbuildTools { get; set; }

    /// <summary>
    /// 是否存在AVD主目录
    /// </summary>
    public bool HasAvdHome { get; set; }

    /// <summary>
    /// 是否存在可用的模拟器
    /// </summary>
    public bool HasSimulator { get; set; }

    /// <summary>
    /// 可用的模拟器列表
    /// </summary>
    public List<string> Simulators { get; set; } = new();
}
