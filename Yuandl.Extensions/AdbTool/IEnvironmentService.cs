
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;

namespace Yuandl.Extensions.AdbTool;

/// <summary>
/// 环境服务接口，提供Android开发环境和设备管理功能
/// </summary>
public interface IEnvironmentService
{
    /// <summary>
    /// 日志消息事件（只回词条键/参数或原始文本，文案由前端渲染）
    /// </summary>
    event Action<InstallLogEntry> OnLogMessage;

    /// <summary>
    /// 检查环境配置
    /// </summary>
    /// <returns>
    /// 返回环境检查结果
    /// </returns>
    Task<EnvironmentCheckResult> CheckEnvironment();

    /// <summary>
    /// 安装所需的开发环境
    /// </summary>
    /// <returns>
    /// 返回安装结果和消息
    /// </returns>
    Task<(bool success, string message)> InstallEnvironment(CancellationToken cancellationToken = default);

    /// <summary>
    /// 启动指定的模拟器
    /// </summary>
    /// <param name="device">
    /// 设备信息
    /// </param>
    /// <param name="isTablet">
    /// 是否以平板模式启动
    /// </param>
    /// <returns>
    /// 启动成功返回true，否则返回false
    /// </returns>
    Task<bool> StartSimulator(DeviceInfo device, bool isTablet = false);

    /// <summary>
    /// 停止指定的模拟器
    /// </summary>
    /// <param name="avdName">
    /// 模拟器名称
    /// </param>
    /// <returns>
    /// 停止成功返回true，否则返回false
    /// </returns>
    Task<bool> StopSimulator(string avdName);


}
