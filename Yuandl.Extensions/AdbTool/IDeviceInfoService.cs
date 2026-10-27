using Yuandl.Entity.VMModel;

namespace Yuandl.Extensions.AdbTool;

/// <summary>
/// 设备信息服务接口，定义获取和处理Android设备信息的方法
/// </summary>
public interface IDeviceInfoService
{
    Task<string?> GetProperty(string deviceId, string property);
    /// <summary>
    /// 获取所有可用的模拟器列表
    /// </summary>
    /// <returns>
    /// 返回模拟器名称列表
    /// </returns>
    Task<List<string>> GetAvailableSimulators();

    /// <summary>
    /// 获取所有可用设备
    /// </summary>
    /// <returns>
    /// 返回设备信息列表，包括已连接的设备
    /// </returns>
    Task<List<DeviceInfo>> GetAllDevices();

    /// <summary>
    /// 检查模拟器是否正在运行
    /// </summary>
    /// <param name="deviceId">
    /// 模拟器ID
    /// </param>
    /// <returns>
    /// 如果模拟器正在运行返回true，否则返回false
    /// </returns>
    Task<bool> IsSimulatorRunning(string deviceId);
    /// <summary>
    /// 从AVD配置文件加载设备信息
    /// </summary>
    /// <param name="deviceInfo">
    /// 要更新的设备信息对象
    /// </param>
    /// <param name="configPath">
    /// 配置文件路径
    /// </param>
    Task LoadAvdConfig(DeviceInfo deviceInfo, string configPath);

    /// <summary>
    /// devices获取所有已连接的设备
    /// </summary>
    /// <param name="isdevices"></param>
    /// <returns></returns>
    Task<List<DeviceInfo>> GetConnectedDevices(bool isdevices = false);


    /// <summary>
    /// 轮询检测设备并匹配 AVD 名称是否启动成功
    /// </summary>
    /// <param name="device">
    /// emulator-xxxx
    /// </param>
    /// <param name="timeoutSeconds">
    /// 120
    /// </param>
    /// <returns></returns>
    /// <exception cref="TimeoutException"></exception>
    Task<bool> IsAvdBootAsync(DeviceInfo device, int timeoutSeconds = 120);

    /// <summary>
    /// 通过设备序列号获取 AVD 名称
    /// </summary>
    /// <param name="deviceSerial">
    /// emulator-xxxx
    /// </param>
    /// <returns></returns>
    string GetAvdNameFromDevice(string deviceSerial);

    /// <summary>
    /// 验证设备是否完全就绪
    /// </summary>
    /// <param name="deviceSerial">
    /// emulator-xxxx
    /// </param>
    /// <returns></returns>
    bool IsDeviceReady(string deviceSerial);

    /// <summary>
    /// 获取设备详细信息
    /// </summary>
    /// <param name="deviceInfo">
    /// 设备ID
    /// </param>
    /// <returns>
    /// 返回包含设备详细信息的DeviceInfo对象，如果未找到设备返回null
    /// </returns>
    Task<DeviceInfo> GetDetails(DeviceInfo deviceInfo);
}
