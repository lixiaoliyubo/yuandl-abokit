using System;
using Yuandl.Entity.ExtModels;

namespace Yuandl.Extensions.AdbTool;

/// <summary>
/// 安装服务接口，负责Android开发环境的安装和配置
/// </summary>
public interface IAvdInstallService
{
    /// <summary>
    /// 日志消息事件（只回词条键/参数或原始文本，文案由前端渲染）
    /// </summary>
    event Action<InstallLogEntry> OnLogMessage;

    /// <summary>
    /// 安装所需的开发环境
    /// </summary>
    /// <returns>
    /// 返回安装结果和消息
    /// </returns>
    Task<(bool success, string message)> InstallEnvironment(CancellationToken cancellationToken = default);

    /// <summary>
    /// 检查环境配置
    /// </summary>
    /// <returns>
    /// 返回环境检查结果，包含各项环境检查的状态
    /// </returns>
    Task<EnvironmentCheckResult> CheckEnvironment();
    /// <summary>
    /// 配置Android虚拟设备
    /// </summary>
    /// <param name="avdName">
    /// 模拟器名称
    /// </param>
    /// <param name="isTablet">
    /// 是否为平板模式
    /// </param>
    /// <returns>
    /// 返回配置结果和消息的元组
    /// </returns>
    /// <remarks>
    /// 此方法会：
    /// 1. 检查并创建AVD配置目录
    /// 2. 生成配置文件
    /// 3. 设置硬件参数（CPU、内存、存储等）
    /// 4. 配置显示参数（分辨率、DPI等）
    /// </remarks>
    Task<(bool success, string message)> ConfigureAvd(string avdName, bool isTablet = false);

}
