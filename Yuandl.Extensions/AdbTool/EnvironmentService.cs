using Microsoft.Extensions.Logging;
using System.Diagnostics;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;
using Yuandl.Extensions.Helpers;

namespace Yuandl.Extensions.AdbTool;

/// <summary>
/// 环境服务实现类，提供Android开发环境和设备管理功能的具体实现
/// </summary>
public class EnvironmentService : IEnvironmentService
{
    private readonly ILogger<EnvironmentService> _logger;
    private readonly AvdCommandService _avdCommandService;
    private readonly IDeviceInfoService _deviceInfo;
    private readonly IAvdInstallService _installService;

    // 添加日志事件
    public event Action<string> OnLogMessage;

    /// <summary>
    /// 初始化环境服务
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public EnvironmentService(
        ILogger<EnvironmentService> logger,
        AvdCommandService avdCommandService,
        IDeviceInfoService deviceInfo,
        IAvdInstallService installService)
    {
        _logger = logger;
        _avdCommandService = avdCommandService;
        _deviceInfo = deviceInfo;
        _installService = installService;

        // 转发安装服务的日志消息
        _installService.OnLogMessage += message => OnLogMessage?.Invoke(message);
    }

    /// <summary>
    /// 记录日志消息
    /// </summary>
    /// <param name="message">日志消息</param>
    private void LogMessage(string message)
    {
        OnLogMessage?.Invoke(message);
        _logger.LogInformation(message);
    }

    /// <summary>
    /// 安装所需的开发环境
    /// </summary>
    /// <returns>返回安装结果和消息的元组</returns>
    public async Task<(bool success, string message)> InstallEnvironment(CancellationToken cancellationToken = default)
    {
        return await _installService.InstallEnvironment(cancellationToken);
    }

    /// <summary>
    /// 启动指定的模拟器
    /// </summary>
    /// <param name="device">设备信息</param>
    /// <param name="isTablet">是否以平板模式启动</param>
    /// <returns>启动成功返回true，否则返回false</returns>
    public async Task<bool> StartSimulator(DeviceInfo device, bool isTablet = false)
        {
            try
            {
                var isRunning = await _deviceInfo.IsSimulatorRunning(device.Name);
                if (isRunning)
                {
                    LogMessage($"模拟器{device.Name}已经运行");
                    return true;
                }
                LogMessage($"正在启动模拟器 {device.Name}...");
                // 确保 AVD 配置正确
                await _installService.ConfigureAvd(device.Name, isTablet);

                var arguments = $"-avd {device.Name} " +
                               //"-no-snapshot-load " + //禁止模拟器从之前保存的快照中加载虚拟设备的状态
                               "-gpu host " + //指定模拟器使用主机（即运行模拟器的计算机）的 GPU 进行图形渲染
                               "-no-audio " + //禁用模拟器的音频功能
                               "-scale 1 " + //参数调整屏幕显示大小
                               "-show-kernel " + //启动模拟器时显示内核的启动信息
                               "-netdelay none " + //模拟网络延迟。none 表示不模拟任何网络延迟
                               "-netspeed full " + //模拟网络速度。full 代表全速网络，意味着网络带宽没有限制，数据可以以最快的速度进行传输
                               "-grpc-use-token " + //启用 gRPC（一种高性能、开源和通用的远程过程调用协议）的令牌认证机制
                               "-idle-grpc-timeout 30000 " +//设置 gRPC 连接的空闲超时时间，单位为毫秒
                           //"-show-kernel " + //在启动模拟器时显示内核的启动信息
                           "-verbose " + //启用详细日志输出
                           "-no-mouse-reposition " + //禁止模拟器自动重新定位鼠标
                           $"-memory {(isTablet ? "4096" : "2048")} " +
                           //"-version " + //显示模拟器版本号
                           //"-window-size <大小>  " + //绕过 Android 特定设置时设置窗口大小。
                           "-feature HardwareDecoder ";//启用硬件解码功能
            if (isTablet)
            {
                arguments += $"-skin 2960x1440 ";
            }
            else
            {
                arguments += $"-skin 1440x2960 ";
            }
            await ProcessHelper.ExecuteCommandAsync(EnvironmentConfig.Paths.EmulatorPath, arguments, isWait: false);

            // 检查模拟器是否成功启动
            var isAvdStart = await _deviceInfo.IsAvdBootAsync(device);

            return isAvdStart; // 返回匹配的设备序列号
        }
        catch (Exception ex)
        {
            LogMessage($"启动模拟器失败: {ex.Message}");
        }
        return false;
    }
    /// <summary>
    /// 停止指定的模拟器
    /// </summary>
    /// <param name="avdName">模拟器名称</param>
    /// <returns>停止成功返回true，否则返回false</returns>
    public async Task<bool> StopSimulator(string deviceId)
        {
            try
            {
                var isRunning = await _deviceInfo.IsSimulatorRunning(deviceId);
                if (isRunning)
                {
                    await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} emu kill");
                    LogMessage($"已停止模拟器 {deviceId}");
                    return true;
                }

                LogMessage($"未找到运行中的模拟器 {deviceId}");
                return false;
        }
        catch (Exception ex)
        {
            LogMessage($"停止模拟器失败: {ex.Message}");
            return false;
        }
    }



    /// <summary>
    /// 检查环境配置
    /// </summary>
    /// <returns>返回环境检查结果，包含各项环境检查的状态</returns>
    public async Task<EnvironmentCheckResult> CheckEnvironment()
    {
        return await _installService.CheckEnvironment();
    }
}
