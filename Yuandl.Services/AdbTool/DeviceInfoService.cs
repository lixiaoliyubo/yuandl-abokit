// 【模块】Yuandl.Services/AdbTool/DeviceInfoService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums;
using Yuandl.Entity.VMModel;
using Yuandl.Services.Helpers;
using Yuandl.Services.Network;

namespace Yuandl.Services.AdbTool;


/// <summary>
/// 设备信息服务，负责获取和处理Android设备的详细信息
/// </summary>
public class DeviceInfoService : IDeviceInfoService
{
    /// <summary>
    /// 日志记录器。
    /// </summary>
    private readonly ILogger<DeviceInfoService> _logger;
    /// <summary>
    /// ADB / AVD 命令执行器。
    /// </summary>
    private readonly AvdCommandService _avdCommandService;
    /// <summary>
    /// 各设备在线检测任务的取消令牌（键为设备 ID）。
    /// </summary>
    private Dictionary<string, CancellationTokenSource> _allDeviceToken;
    /// <summary>
    /// 初始化设备信息服务
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="avdCommandService">ADB / AVD 命令执行器</param>
    public DeviceInfoService(ILogger<DeviceInfoService> logger, AvdCommandService avdCommandService)
    {
        _logger = logger;
        _avdCommandService = avdCommandService;
        _allDeviceToken = new Dictionary<string, CancellationTokenSource>();
    }

    /// <summary>
    /// 读取单个系统属性（<c>adb shell getprop</c>）。
    /// </summary>
    /// <param name="deviceId">设备序列号。</param>
    /// <param name="property">属性名，如 <c>ro.product.model</c>。</param>
    /// <returns>属性值（已去首尾空白）；读取失败或值为空时返回 <c>null</c>。</returns>
    public async Task<string?> GetProperty(string deviceId, string property)
    {
        try
        {
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell getprop {property}");
            return !string.IsNullOrEmpty(result) ? result.Trim() : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, $"获取设备 {deviceId} 的属性 {property} 时出错");
            return null;
        }
    }
    /// <summary>
    /// 管理设备的运行状态检测任务
    /// </summary>
    /// <param name="device">设备信息</param>
    private async Task ManageDeviceMonitoringTask(DeviceInfo device)
    {
        // 如果设备已经存在监控任务，取消之前的任务
        if (_allDeviceToken.ContainsKey(device.Id))
        {
            _allDeviceToken[device.Id].Cancel();
            _allDeviceToken.Remove(device.Id);
            await Task.Delay(2000); // 等待任务取消完成
        }
        // 如果设备没有监控任务，创建一个新的 CancellationTokenSource
        _allDeviceToken.Add(device.Id, new CancellationTokenSource());

        // 根据设备类型启动相应的监控任务
        if (device.IsEmulator)
        {
            FindEmulatorCommandLine(device);
            _logger.LogInformation($"已启动模拟器 {device.Id} 的监控任务");
        }
        else
        {
            FindPhysicalDeviceRunning(device);
            _logger.LogInformation($"已启动物理设备 {device.Id} 的监控任务");
        }
    }
    /// <summary>
    /// 获取所有可用的模拟器列表
    /// </summary>
    /// <returns>返回模拟器名称列表</returns>
    public async Task<List<string>> GetAvailableSimulators()
    {
        try
        {
            var simulators = new List<string>();

            // 1. 检查已创建的 AVD
            var listAvdResult = await ProcessHelper.ExecuteCommandAsync(
                EnvironmentConfig.Paths.AvdManagerPath,
                "list avd",
                acceptLicense: false);

            if (listAvdResult.success)
            {
                var avdLines = listAvdResult.output.Split('\n');
                foreach (var line in avdLines)
                {
                    if (line.Contains("Name:"))
                    {
                        var avdName = line.Split(':')[1].Trim();
                        simulators.Add(avdName);
                        _logger.LogInformation("找到AVD: {AvdName}", avdName);
                    }
                }
            }

            // 2. 检查正在运行的模拟器
            var emuResult = await ProcessHelper.ExecuteCommandAsync(
                EnvironmentConfig.Paths.EmulatorPath,
                "-list-avds",
                acceptLicense: false);

            if (emuResult.success)
            {
                var runningAvds = emuResult.output
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Where(avd => !string.IsNullOrWhiteSpace(avd))
                    .ToList();

                foreach (var avd in runningAvds)
                {
                    if (!simulators.Contains(avd))
                    {
                        simulators.Add(avd);
                        _logger.LogInformation("找到运行中的模拟器: {AvdName}", avd);
                    }
                }
            }

            // 3. 检查通过 ADB 可见的设备
            var adbResult = await _avdCommandService.ExecuteAdbCommand("devices");
            var adbLines = adbResult.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var line in adbLines.Skip(1)) // 跳过 "List of devices attached"
            {
                var parts = line.Trim().Split('\t');
                if (parts.Length == 2 && parts[1].Contains("emulator"))
                {
                    var deviceId = parts[0];
                    simulators.Add(deviceId);
                    _logger.LogInformation("找到ADB设备: {DeviceId}", deviceId);
                }
            }

            if (!simulators.Any())
            {
                _logger.LogWarning("未找到任何Android模拟器");
            }
            else
            {
                _logger.LogInformation("共找到 {Count} 个模拟器", simulators.Count);
            }

            return simulators;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取可用模拟器列表时出错");
            return new List<string>();
        }
    }
    /// <summary>
    /// 获取所有可用设备
    /// </summary>
    /// <returns>返回设备信息列表，包括已连接的设备和可用的模拟器</returns>
    public async Task<List<DeviceInfo>> GetAllDevices()
    {
        var devices = new List<DeviceInfo>();

        // 获取所有连接的设备
        var connectedDevices = await GetConnectedDevices();
        foreach (var device in connectedDevices)
        {
            var result = await GetDetails(device);
            if (result != null)
            {
                await ManageDeviceMonitoringTask(device);
                devices.Add(result);
            }
        }
        // 获取所有可用的模拟器
        var emuResult = await ProcessHelper.ExecuteCommandAsync(EnvironmentConfig.Paths.EmulatorPath, "-list-avds", false);
        if (emuResult.success)
        {
            var availableAvds = emuResult.output.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Where(avd => !avd.IsNullOrEmpty());
            foreach (var avd in availableAvds)
            {
                var deviceInfo = devices.FirstOrDefault(a => a.Name == avd || avd == GetAvdNameFromDevice(a.Id));
                // 如果模拟器正在运行，获取详细信息
                if (deviceInfo == null)
                {
                    try
                    {
                        deviceInfo = new DeviceInfo()
                        {
                            Name = avd,
                            Id = avd,
                            State = DeviceState.Offline,
                            Type = DeviceType.Emulator
                        };
                        var configPath = Path.Combine(EnvironmentConfig.Paths.AvdDir, $"{avd}.ini");
                        var configHwPath = Path.Combine(EnvironmentConfig.Paths.AvdDir, $"{avd}.avd", "config.ini");

                        // 首先尝试读取 .ini 文件
                        if (File.Exists(configPath))
                        {
                            await LoadAvdConfig(deviceInfo, configPath);
                        }
                        else continue;

                        // 然后尝试读取 config.ini 文件（可能包含更多信息）
                        if (File.Exists(configHwPath))
                        {
                            await LoadAvdConfig(deviceInfo, configHwPath);
                            
                        }else continue;

                        devices.Add(deviceInfo);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError($"读取模拟器配置失败: {ex.Message}");
                    }
                }
            }
        }
        return devices;
    }

    /// <summary>
    /// 检查模拟器是否正在运行
    /// </summary>
    /// <param name="deviceId">模拟器名称</param>
    /// <returns>如果模拟器正在运行返回true，否则返回false</returns>
    public async Task<bool> IsSimulatorRunning(string deviceId)
    {
        try
        {
            // 2. 通过 ADB 验证设备是否真正可用
            var adbResult = await _avdCommandService.ExecuteAdbCommand("devices");
            var lines = adbResult.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var line in lines.Skip(1))
            {
                var parts = line.Trim().Split('\t');
                if (parts.Length == 2 && parts[1] == "device" && parts[0].Equals(deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogInformation("模拟器 {Name} 正在运行", deviceId);
                    return true;
                }
            }
            _logger.LogInformation("模拟器 {Name} 未运行", deviceId);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查模拟器状态时出错: {SimulatorName}", deviceId);
            return false;
        }
    }

    /// <summary>
    /// 从AVD配置文件加载设备信息
    /// </summary>
    /// <param name="deviceInfo">要更新的设备信息对象</param>
    /// <param name="configPath">配置文件路径</param>
    public async Task LoadAvdConfig(DeviceInfo deviceInfo, string configPath)
    {
        var configLines = await File.ReadAllLinesAsync(configPath);
        foreach (var line in configLines)
        {
            var parts = line.Split('=', 2);
            if (parts.Length == 2)
            {
                var key = parts[0].Trim();
                var value = parts[1].Trim();

                switch (key)
                {
                    case "path":
                        deviceInfo.AvdPath = value;
                        break;
                    case "target":
                        deviceInfo.AndroidVersion = value;
                        break;
                    case "hw.lcd.density":
                        if (int.TryParse(value, out int density))
                            deviceInfo.Density = density;
                        break;
                    case "hw.lcd.width":
                        if (int.TryParse(value, out int width))
                            deviceInfo.Resolution = $"{width}x{deviceInfo.Resolution.Split('x').LastOrDefault() ?? "0"}";
                        break;
                    case "hw.lcd.height":
                        if (int.TryParse(value, out int height))
                            deviceInfo.Resolution = $"{deviceInfo.Resolution.Split('x').FirstOrDefault() ?? "0"}x{height}";
                        break;
                    case "hw.ramSize":
                        if (long.TryParse(value, out long ramSize))
                            deviceInfo.TotalMemory = ramSize * 1024 * 1024; // MB to bytes
                        break;
                    case "hw.cpu.model":
                        deviceInfo.CpuModel = value;
                        break;
                    case "hw.cpu.ncore":
                        if (int.TryParse(value, out int cores))
                            deviceInfo.CpuCores = cores;
                        break;
                    case "hw.device.manufacturer":
                        deviceInfo.Manufacturer = value;
                        break;
                    case "hw.device.name":
                        deviceInfo.Model = value;
                        break;
                    case "image.sysdir.1":
                        if (value.Contains("android-"))
                        {
                            var match = Regex.Match(value, @"android-(\d+)");
                            if (match.Success)
                                deviceInfo.Version = match.Groups[1].Value;
                        }
                        break;
                }
            }
        }
    }
    /// <summary>
    /// devices获取所有已连接的设备
    /// </summary>
    /// <param name="isdevices">兼容旧调用方的占位开关，当前实现忽略该参数。</param>
    /// <returns>在线状态由 <c>adb devices</c> 结果映射（device/offline/unauthorized/未知）的设备列表。</returns>
    public async Task<List<DeviceInfo>> GetConnectedDevices(bool isdevices = false)
    {
        var devices = new List<DeviceInfo>();
        var runningDevices = await _avdCommandService.ExecuteAdbCommand("devices");
        var deviceLines = runningDevices.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in deviceLines.Skip(1))
        {
            var parts = line.Trim().Split('\t');
            if (parts.Length == 2)
            {
                var state = parts[1].ToLower() switch
                {
                    "device" => DeviceState.Online,
                    "offline" => DeviceState.Offline,
                    "unauthorized" => DeviceState.Unauthorized,
                    _ => DeviceState.Unknown
                };

                devices.Add(new DeviceInfo
                {
                    Id = parts[0],
                    Name = parts[0],
                    State = state
                });
            }
        }

        return devices;
    }

    /// <summary>
    /// 轮询检测设备并匹配 AVD 名称是否启动成功
    /// </summary>
    /// <param name="device">emulator-xxxx</param>
    /// <param name="timeoutSeconds">最长等待秒数（默认 120，按 3 秒间隔轮询）。</param>
    /// <returns>匹配到同名 AVD 且系统启动完成时为 <c>true</c>。</returns>
    /// <exception cref="TimeoutException">超时仍未见匹配的模拟器。</exception>
    public async Task<bool> IsAvdBootAsync(DeviceInfo device, int timeoutSeconds = 120)
    {
        DateTime startTime = DateTime.Now;
        TimeSpan timeout = TimeSpan.FromSeconds(timeoutSeconds);

        while (DateTime.Now - startTime < timeout)
        {
            // 获取当前所有在线设备
            List<DeviceInfo> devices = await GetConnectedDevices();
            foreach (var _device in devices)
            {
                // 检查设备是否为模拟器（序列号以 emulator- 开头）
                if (_device.Id.StartsWith("emulator-"))
                {
                    // 获取该设备的 AVD 名称
                    string avdName = GetAvdNameFromDevice(_device.Name);
                    if (avdName == device.Name)
                    {
                        device.Id = _device.Id;
                        // 进一步验证系统是否完全启动
                        if (IsDeviceReady(_device.Name))
                        {
                            await GetDetails(device);
                            await ManageDeviceMonitoringTask(device);
                            return true; // 返回匹配的设备序列号
                        }
                    }
                }
            }

            await Task.Delay(3000); // 间隔 3 秒轮询
        }

        throw new TimeoutException("No matching AVD device found");
    }

    /// <summary>
    /// 检查物理设备是否运行（通过 adb devices）
    /// </summary>
    /// <param name="device">要监控的设备，失联时状态被置为 <c>Offline</c>。</param>
    private async void FindPhysicalDeviceRunning(DeviceInfo device)
    {
        var token = _allDeviceToken[device.Id].Token;
        while (!token.IsCancellationRequested)
        {
            bool IsExist = false;
            try
            {
                IsExist = await IsSimulatorRunning(device.Id);

            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error checking physical device: {ex.Message}");
            }
            if (!IsExist)
            {
                device.State = DeviceState.Offline;
                break;
            }
            await Task.Delay(2000);
        }
    }
    /// <summary>
    /// 查找emulator启动参数
    /// </summary>
    /// <param name="device">要监控的模拟器，进程消失时状态被置为 <c>Offline</c>。</param>
    private async void FindEmulatorCommandLine(DeviceInfo device)
    {
        var token = _allDeviceToken[device.Id].Token;
        while (!token.IsCancellationRequested)
        {
            bool IsExist = false;
            try
            {
                // 获取进程的命令行参数
                string commandLine = GetProcessCommandLine("emulator") ?? string.Empty;

                if (!commandLine.IsNullOrEmpty() && commandLine.Contains($"-avd {device.Name} "))
                {
                    IsExist = true;
                }
            }
            catch (Exception ex)
            {
                // 处理可能的异常，如权限不足等
                _logger.LogError(ex, $"查找emulator启动参数时发生错误: {ex.Message}");
            }
            if (!IsExist)
            {
                device.State = DeviceState.Offline;
                break;
            }
            await Task.Delay(2000);
        }
    }

    /// <summary>
    /// 获取进程的命令行参数
    /// </summary>
    /// <param name="processName">进程名（不含 .exe），如 <c>emulator</c>。</param>
    /// <returns>第一个非空命令行；未找到时返回 <c>null</c>。</returns>
    private string? GetProcessCommandLine(string processName)
    {
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            // 不引 System.Management → PEB 直读（Yuandl.Services.Helpers.ProcessCommandLine，与宿主 §6.46 同源）。
            // 行为对齐：按进程名枚举，返回**第一个**非空命令行。
            foreach (Process process in Process.GetProcessesByName(processName))
            {
                try
                {
                    string commandLine = ProcessCommandLine.Read(process.Id);
                    if (!commandLine.IsNullOrEmpty())
                    {
                        return commandLine;
                    }
                }
                finally
                {
                    process.Dispose();
                }
            }

            return null;
        }
        else
        {
            // macOS/Linux: Use ps command
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = "ps",
                Arguments = $"-o args= -C {processName}",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using (Process? process = Process.Start(startInfo))
            {
                string output = process?.StandardOutput.ReadToEnd()??"";
                process?.WaitForExit();
                return output.Trim();
            }
        }
    }

    /// <summary>
    /// 通过设备序列号获取 AVD 名称
    /// </summary>
    /// <param name="deviceSerial">emulator-xxxx</param>
    /// <returns>AVD 名称（首行、去空白）；取不到时返回空串或原始输出。</returns>
    public string GetAvdNameFromDevice(string deviceSerial)
    {
        Process process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "adb",
                Arguments = $"-s {deviceSerial} emu avd name",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            }
        };

        process.Start();
        string avdName = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();

        // 输出类似：Pixel_7_Pro_API_30
        return avdName.Length > 0 ? avdName.Split('\r')[0] : avdName;
    }
    /// <summary>
    /// 验证设备是否完全就绪
    /// </summary>
    /// <param name="deviceSerial">emulator-xxxx</param>
    /// <returns><c>sys.boot_completed</c> 为 <c>1</c> 时返回 <c>true</c>。</returns>
    public bool IsDeviceReady(string deviceSerial)
    {
        Process process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "adb",
                Arguments = $"-s {deviceSerial} shell getprop sys.boot_completed",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            }
        };

        process.Start();
        string output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();

        return output == "1"; // 返回 true 如果系统已启动完成
    }

    /// <summary>
    /// 获取设备详细信息
    /// </summary>
    /// <param name="deviceInfo">设备ID</param>
    /// <returns>返回包含设备详细信息的DeviceInfo对象，如果未找到设备返回null</returns>
    public async Task<DeviceInfo> GetDetails(DeviceInfo deviceInfo)
    {
        var deviceId = deviceInfo.Id;
        try
        {
            var properties = await GetProperties(deviceId);
            deviceInfo.Name = properties.GetValueOrDefault("ro.boot.qemu.avd_name", "");
            if (deviceInfo.Name.IsNullOrEmpty())
            {
                deviceInfo.Name = properties.GetValueOrDefault("ro.product.name", "Unknown Device");
            }
            deviceInfo.Model = properties.GetValueOrDefault("ro.product.model", "");
            deviceInfo.Manufacturer = properties.GetValueOrDefault("ro.product.manufacturer", "");
            deviceInfo.Version = properties.GetValueOrDefault("ro.build.version.release", "");
            // API Level 同样来自系统属性，供前端「系统版本」指标卡展示
            if (int.TryParse(properties.GetValueOrDefault("ro.build.version.sdk", "0"), out var apiLevel))
            {
                deviceInfo.ApiLevel = apiLevel;
            }
            deviceInfo.SerialNumber = properties.GetValueOrDefault("ro.serialno", deviceId);
            deviceInfo.Properties = properties;

            // 获取设备类型
            deviceInfo.Type = DetermineDeviceType(properties);

            // 获取屏幕分辨率
            deviceInfo.Resolution = await GetResolution(deviceId);

            // 获取屏幕密度
            deviceInfo.Density = await GetDensity(deviceId);

            // 获取电池电量与充电状态
            var (batteryLevel, batteryStatus) = await GetBatteryInfo(deviceId);
            deviceInfo.BatteryLevel = batteryLevel;
            deviceInfo.BatteryStatus = batteryStatus;

            // 获取内存信息
            var (totalMemory, availableMemory) = await GetMemoryInfo(deviceId);
            deviceInfo.TotalMemory = totalMemory;
            deviceInfo.AvailableMemory = availableMemory;

            // 获取CPU信息
            var (cpuCores, cpuModel) = await GetCpuInfo(deviceId);
            deviceInfo.CpuCores = cpuCores;
            deviceInfo.CpuModel = cpuModel;

            // 获取存储信息
            var (totalStorage, usedStorage, availableStorage) = await GetStorageInfo(deviceId);
            deviceInfo.TotalStorage = totalStorage;
            deviceInfo.UsedStorage = usedStorage;
            deviceInfo.AvailableStorage = availableStorage;

            // 获取设备IP地址
            var ipAddress = await GetIpAddress(deviceId);
            if (ipAddress != null)
            {
                deviceInfo.IpAddress = ipAddress;
            }

            // 获取设备MAC地址
            var macAddress = await GetMacAddress(deviceId);
            if (!string.IsNullOrEmpty(macAddress))
            {
                deviceInfo.MacAddress = macAddress;
            }

        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备详细信息失败: {ex.Message}");
        }
        return deviceInfo;
    }

    /// <summary>
    /// 获取设备IP地址
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回设备的IP地址</returns>
    private async Task<IPAddress?> GetIpAddress(string deviceId)
    {
        try
        {
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell ip route");
            var match = Regex.Match(result, @"src (\d+\.\d+\.\d+\.\d+)");
            if (match.Success)
            {

                return IPAddress.Parse(match.Groups[1].Value.Trim());
            }
            else
            {

                var output = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell ip -f inet addr show wlan0");
                var lines = output.Split('\n');
                foreach (var line in lines)
                {
                    if (line.Contains("inet "))
                    {
                        var ipMatch = System.Text.RegularExpressions.Regex.Match(line, @"inet\s+(\d+\.\d+\.\d+\.\d+)");
                        if (ipMatch.Success)
                        {
                            return IPAddress.Parse(ipMatch.Groups[1].Value.Trim());
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备IpAddress失败: {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// 根据ID获取设备信息
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回设备信息，如果未找到返回null</returns>
    private async Task<DeviceInfo?> GetDeviceById(string deviceId)
    {
        try
        {
            var devices = await GetConnectedDevices();
            var device = devices.FirstOrDefault(d => d.Id == deviceId);
            if (device != null)
            {
                return await GetDetails(device);
            }
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备信息失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 获取设备属性
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回设备属性字典</returns>
    private async Task<Dictionary<string, string>> GetProperties(string deviceId)
    {
        var properties = new Dictionary<string, string>();
        try
        {
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell getprop");
            var lines = result.Split('\n', StringSplitOptions.RemoveEmptyEntries);

            foreach (var line in lines)
            {
                // 使用正则表达式匹配 [key]: [value] 格式
                var match = Regex.Match(line, @"\[(.*?)\]:\s*\[(.*?)\]");
                if (match.Success)
                {
                    var key = match.Groups[1].Value.Trim();
                    var value = match.Groups[2].Value.Trim();
                    if (!string.IsNullOrEmpty(key))
                    {
                        properties[key] = value;
                    }
                }
            }

            // 如果是模拟器，添加一些额外的属性
            if (deviceId.StartsWith("emulator-"))
            {
                try
                {
                    var avdName = GetAvdNameFromDevice(deviceId);
                    if (!string.IsNullOrEmpty(avdName))
                    {
                        properties["ro.boot.qemu.avd_name"] = avdName.Trim();
                    }
                }
                catch
                {
                    // 忽略获取模拟器名称时的错误
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备属性失败: {ex.Message}");
        }

        return properties;
    }

    /// <summary>
    /// 获取设备MAC地址
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回设备的MAC地址</returns>
    private async Task<string> GetMacAddress(string deviceId)
    {
        string result = string.Empty;

        try
        {
            // 尝试多种方法获取MAC地址
            var methods = new Func<Task<string>>[]
            {
                // 方法1: 通过settings命令获取WiFi MAC
                async () =>
                {
                    var result = await _avdCommandService.ExecuteAdbCommand(
                        $"-s {deviceId} shell settings get secure bluetooth_address");
                    return !string.IsNullOrEmpty(result) && !result.Contains("null") ? result.Trim() : string.Empty;
                },
                
                // 方法2: 通过ip命令获取
                async () =>
                {
                    var result = await _avdCommandService.ExecuteAdbCommand(
                        $"-s {deviceId} shell ip addr show");
                    var match = Regex.Match(result, @"link/ether\s+([0-9a-f:]{17})", RegexOptions.IgnoreCase);
                    return match.Success ? match.Groups[1].Value : string.Empty;
                },
                
                // 方法3: 通过netcfg命令获取
                async () =>
                {
                    var result = await _avdCommandService.ExecuteAdbCommand(
                        $"-s {deviceId} shell netcfg");
                    var match = Regex.Match(result, @"(wlan0|eth0|eth1)\s+UP\s+([0-9a-f:]{17})", RegexOptions.IgnoreCase);
                    return match.Success ? match.Groups[2].Value : string.Empty;
                },
                
                // 方法4: 通过dumpsys wifi获取
                async () =>
                {
                    var result = await _avdCommandService.ExecuteAdbCommand(
                        $"-s {deviceId} shell dumpsys wifi | grep \"MAC Address\"");
                    var match = Regex.Match(result, @"MAC Address\s*=\s*([0-9a-f:]{17})", RegexOptions.IgnoreCase);
                    return match.Success ? match.Groups[1].Value : string.Empty;
                }
            };
            foreach (var method in methods)
            {
                try
                {
                    var mac = await method();
                    if (!string.IsNullOrEmpty(mac) && mac.Length == 17) // 标准MAC地址长度
                    {
                        _logger.LogInformation($"设备 {deviceId} 获取到MAC地址: {mac}");
                        return mac;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug($"获取MAC地址方法失败: {ex.Message}");
                    continue;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"获取设备 {deviceId} 的MAC地址时发生错误");
        }
        // 如果所有方法都失败，生成一个基于设备ID的固定MAC地址
        var fallbackMac = GenerateFallbackMacAddress(deviceId);
        _logger.LogWarning($"设备 {deviceId} 无法获取真实MAC地址，使用生成的地址: {fallbackMac}");
        return fallbackMac;
    }

    /// <summary>
    /// 生成基于设备ID的固定MAC地址
    /// </summary>
    /// <param name="deviceId">设备序列号。</param>
    /// <returns>由 MD5 前 6 字节生成的本地管理 MAC 地址（<c>XX:XX:XX:XX:XX:XX</c>）。</returns>
    private string GenerateFallbackMacAddress(string deviceId)
    {
        // 使用设备ID的哈希值生成MAC地址
        using var md5 = System.Security.Cryptography.MD5.Create();
        var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(deviceId));

        // 确保是本地管理的MAC地址（第二个字节的第二位设为1）
        hash[0] = (byte)(hash[0] | 0x02);

        return string.Join(":", hash.Take(6).Select(b => b.ToString("X2")));
    }

    /// <summary>
    /// 获取设备分辨率
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回格式为"宽x高"的分辨率字符串</returns>
    private async Task<string> GetResolution(string deviceId)
    {
        try
        {
            // 方法1：使用 wm size 命令
            var displayInfo = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell wm size");
            var match = Regex.Match(displayInfo, @"Physical size: (\d+x\d+)");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }

            // 方法2：使用 dumpsys window 命令
            var windowInfo = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell dumpsys window displays");
            match = Regex.Match(windowInfo, @"init=(\d+x\d+)");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }

            // 方法3：从系统属性获取
            var width = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell getprop ro.product.lcd.width");
            var height = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell getprop ro.product.lcd.height");
            if (!string.IsNullOrEmpty(width) && !string.IsNullOrEmpty(height))
            {
                return $"{width.Trim()}x{height.Trim()}";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备分辨率失败: {ex.Message}");
        }
        return string.Empty;
    }

    /// <summary>
    /// 获取设备屏幕密度
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回设备的DPI值</returns>
    private async Task<int> GetDensity(string deviceId)
    {
        try
        {
            // 方法1：使用 wm density 命令
            var densityInfo = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell wm density");
            var match = Regex.Match(densityInfo, @"Physical density: (\d+)");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int density))
            {
                return density;
            }

            // 方法2：从系统属性获取
            var propDensity = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell getprop ro.sf.lcd_density");
            if (int.TryParse(propDensity.Trim(), out density))
            {
                return density;
            }

            // 方法3：从 dumpsys 获取
            var displayInfo = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell dumpsys display");
            match = Regex.Match(displayInfo, @"density (\d+)");
            if (match.Success && int.TryParse(match.Groups[1].Value, out density))
            {
                return density;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备密度失败: {ex.Message}");
        }
        return 0;
    }

    /// <summary>
    /// 获取设备电池电量与充电状态
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回电量百分比与状态标识（Charging / Discharging / NotCharging / Full / Unknown）</returns>
    private async Task<(int level, string status)> GetBatteryInfo(string deviceId)
    {
        try
        {
            // dumpsys battery 输出形如：
            //   level: 86
            //   status: 2
            var output = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell dumpsys battery");
            var level = 0;
            var status = "Unknown";
            foreach (var line in output.Split('\n'))
            {
                var separatorIndex = line.IndexOf(':');
                if (separatorIndex < 0) continue;

                var key = line[..separatorIndex].Trim();
                var value = line[(separatorIndex + 1)..].Trim();
                switch (key)
                {
                    case "level":
                        int.TryParse(value, out level);
                        break;
                    case "status":
                        // 2 充电中 / 3 放电中 / 4 未充电 / 5 已充满
                        status = value switch
                        {
                            "2" => "Charging",
                            "3" => "Discharging",
                            "4" => "NotCharging",
                            "5" => "Full",
                            _ => "Unknown",
                        };
                        break;
                }
            }
            return (level, status);
        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备电池信息失败: {ex.Message}");
            return (0, "Unknown");
        }
    }

    /// <summary>
    /// 获取设备内存信息
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回包含总内存和可用内存的元组（单位：字节）</returns>
    private async Task<(long total, long available)> GetMemoryInfo(string deviceId)
    {
        try
        {
            // 方法1：从 /proc/meminfo 获取
            var memInfo = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell cat /proc/meminfo");
            var totalMatch = Regex.Match(memInfo, @"MemTotal:\s+(\d+)");
            var availMatch = Regex.Match(memInfo, @"MemAvailable:\s+(\d+)");

            if (totalMatch.Success && availMatch.Success)
            {
                return (
                    long.Parse(totalMatch.Groups[1].Value) * 1024,
                    long.Parse(availMatch.Groups[1].Value) * 1024
                );
            }
            // 方法2：使用 dumpsys meminfo
            var dumpMemInfo = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell dumpsys meminfo");
            totalMatch = Regex.Match(dumpMemInfo, @"Total RAM: (\d+)");
            availMatch = Regex.Match(dumpMemInfo, @"Free RAM: (\d+)");

            if (totalMatch.Success && availMatch.Success)
            {
                return (
                    long.Parse(totalMatch.Groups[1].Value),
                    long.Parse(availMatch.Groups[1].Value)
                );
            }
        }
        catch (Exception ex)
        {
            _logger.LogError($"获取设备内存信息失败: {ex.Message}");
        }
        return (0, 0);
    }

    /// <summary>
    /// 获取设备CPU信息
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回包含CPU核心数和型号的元组</returns>
    private async Task<(int cores, string model)> GetCpuInfo(string deviceId)
    {
        try
        {
            int cores = 0;
            string model = string.Empty;

            // 获取CPU信息的多种方法
            var cpuInfoCommands = new[]
            {
                $"-s {deviceId} shell cat /proc/cpuinfo",
                $"-s {deviceId} shell getprop ro.hardware.chipname",
                $"-s {deviceId} shell getprop ro.board.platform",
                $"-s {deviceId} shell getprop ro.soc.manufacturer"
            };

            foreach (var command in cpuInfoCommands)
            {
                try
                {
                    var result = await _avdCommandService.ExecuteAdbCommand(command);
                    if (!string.IsNullOrEmpty(result))
                    {
                        // 尝试解析CPU型号
                        if (string.IsNullOrEmpty(model))
                        {
                            // 尝试多种正则表达式匹配模式
                            var patterns = new[]
                            {
                                @"Hardware\s*:\s*(.+)",           // 标准Hardware字段
                                @"model\s+name\s*:\s*(.+)",       // x86架构的model name
                                @"Processor\s*:\s*(.+)",          // ARM架构的Processor
                                @"CPU\s+implementer\s*:\s*(.+)",  // CPU implementer
                                @"CPU\s+architecture\s*:\s*(.+)"  // CPU architecture
                            };

                            foreach (var pattern in patterns)
                            {
                                var match = Regex.Match(result, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline);
                                if (match.Success)
                                {
                                    model = match.Groups[1].Value.Trim();
                                    break;
                                }
                            }

                            // 如果是直接属性值，直接使用
                            if (string.IsNullOrEmpty(model) && !result.Contains(":"))
                            {
                                model = result.Trim();
                            }
                        }

                        // 计算CPU核心数
                        if (cores == 0)
                        {
                            // 方法1：通过processor字段计数
                            cores = Regex.Matches(result, @"processor\s*:", RegexOptions.IgnoreCase).Count;

                            // 方法2：通过CPU核心目录计数
                            if (cores == 0)
                            {
                                var cpuCoresResult = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell ls /sys/devices/system/cpu/ | grep -c '^cpu[0-9]+'");
                                if (int.TryParse(cpuCoresResult.Trim(), out int parsedCores))
                                {
                                    cores = parsedCores;
                                }
                            }
                        }

                        // 如果已经获取到了所需信息，可以提前退出
                        if (!string.IsNullOrEmpty(model) && cores > 0)
                        {
                            break;
                        }
                    }
                }
                catch
                {
                    // 忽略单个命令的失败，继续尝试下一个
                    continue;
                }
            }

            // 如果是模拟器且未获取到信息，使用默认值
            if (deviceId.StartsWith("emulator-"))
            {
                if (string.IsNullOrEmpty(model))
                {
                    model = "Android Emulator";
                }
                if (cores == 0)
                {
                    cores = Environment.ProcessorCount / 2; // 使用系统CPU核心数的一半作为默认值
                }
            }

            // 确保至少返回一些信息
            return (
                cores: cores > 0 ? cores : 1,
                model: !string.IsNullOrEmpty(model) ? model : "Unknown CPU"
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"获取设备 {deviceId} 的CPU信息时发生错误");
            return (1, "Unknown CPU");
        }
    }

    /// <summary>
    /// 获取设备存储信息
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <returns>返回包含总存储空间、已用空间和可用空间的元组（单位：字节）</returns>
    private async Task<(long total, long used, long available)> GetStorageInfo(string deviceId)
    {
        try
        {
            // 依次尝试多种 df 写法：部分设备的 toybox/busybox 不支持 -k，切换到下一种继续
            var commands = new[]
            {
                $"-s {deviceId} shell df -k /data",
                $"-s {deviceId} shell df /data",
                $"-s {deviceId} shell df -k /data/user/0",
            };

            foreach (var command in commands)
            {
                try
                {
                    // 执行 df 命令并解析 /data 所在行
                    var output = await _avdCommandService.ExecuteAdbCommand(command);
                    if (TryParseDfOutput(output, out var storage))
                    {
                        _logger.LogInformation(
                            "设备 {DeviceId} 存储信息解析成功：总 {Total} 字节，已用 {Used} 字节，可用 {Available} 字节（{Command}）",
                            deviceId, storage.total, storage.used, storage.available, command);
                        return storage;
                    }
                }
                catch (Exception ex)
                {
                    // 单条命令失败（如参数不被支持）只记录警告，继续尝试下一种方式
                    _logger.LogWarning(ex, "设备 {DeviceId} 获取存储信息失败（{Command}），尝试其它方式", deviceId, command);
                }
            }

            _logger.LogWarning("设备 {DeviceId} 获取存储信息失败，所有方式均未解析到有效数据", deviceId);
            return (0, 0, 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "设备 {DeviceId} 获取存储信息时发生异常", deviceId);
            return (0, 0, 0);
        }
    }

    /// <summary>
    /// 解析 <c>df</c> 命令输出，取出目标分区的总量 / 已用 / 可用并换算成字节数。
    /// </summary>
    /// <param name="dfOutput">df 命令原始输出。</param>
    /// <param name="storage">解析结果：总量、已用、可用（单位：字节）。</param>
    /// <returns>解析成功返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    private static bool TryParseDfOutput(
        string? dfOutput,
        out (long total, long used, long available) storage)
    {
        storage = (0, 0, 0);
        if (dfOutput.IsNullOrEmpty())
        {
            return false;
        }

        // df 只查询单个路径，正常输出为「表头 + 一行数据」；
        // 这里逐行尝试，跳过表头（表头的数据列不是纯数字），取最后一行有效数据。
        var found = false;
        foreach (var line in dfOutput!
                     .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                     .Select(text => text.Trim()))
        {
            var columns = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // 至少要有 Filesystem + 三列容量 + 使用率 + 挂载点
            if (columns.Length < 5)
            {
                continue;
            }

            // 常规格式（Android toybox df 默认 1K 块）：
            // Filesystem  1K-blocks  Used  Available  Use%  Mounted on
            if (long.TryParse(columns[1], out var blocks)
                && long.TryParse(columns[2], out var usedBlocks)
                && long.TryParse(columns[3], out var availableBlocks)
                && blocks > 0)
            {
                storage = (blocks * 1024, usedBlocks * 1024, availableBlocks * 1024);
                found = true;
                continue;
            }

            // 带单位格式（df -h）：
            // Filesystem  Size  Used  Avail  Use%  Mounted on（如 114G / 98G / 16G）
            if (TryParseHumanSize(columns[1], out var totalBytes)
                && TryParseHumanSize(columns[2], out var usedBytes)
                && TryParseHumanSize(columns[3], out var availableBytes)
                && totalBytes > 0)
            {
                storage = (totalBytes, usedBytes, availableBytes);
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// 把 <c>df</c> 输出的容量文本（如 <c>114G</c>、<c>512M</c>、<c>1024</c>）换算成字节数。
    /// </summary>
    /// <param name="text">容量文本。</param>
    /// <param name="bytes">换算后的字节数。</param>
    /// <returns>解析成功返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    private static bool TryParseHumanSize(string? text, out long bytes)
    {
        bytes = 0;
        if (text.IsNullOrEmpty())
        {
            return false;
        }

        // 匹配「数字 + 可选单位」，兼容 1K / 1KiB / 1.5G 等写法
        var match = Regex.Match(text!, @"^(\d+(?:\.\d+)?)([KMGTP]?)(?:i?B)?$", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return false;
        }
        if (!double.TryParse(
                match.Groups[1].Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value))
        {
            return false;
        }

        // df 的容量单位按 1024 进制换算
        var factor = match.Groups[2].Value.ToUpperInvariant() switch
        {
            "K" => 1024d,
            "M" => 1024d * 1024,
            "G" => 1024d * 1024 * 1024,
            "T" => 1024d * 1024 * 1024 * 1024,
            "P" => 1024d * 1024 * 1024 * 1024 * 1024,
            _ => 1d,
        };
        bytes = (long)(value * factor);
        return true;
    }

    /// <summary>
    /// 按 <c>ro.build.characteristics</c> 判断设备形态。
    /// </summary>
    /// <param name="properties">设备属性字典。</param>
    /// <returns>模拟器 / TV / 手表 / 平板 / 手机（默认）。</returns>
    private DeviceType DetermineDeviceType(Dictionary<string, string> properties)
    {
        var characteristics = properties.GetValueOrDefault("ro.build.characteristics", "").ToLower();
        if (characteristics.Contains("emulator"))
            return DeviceType.Emulator;
        else if (characteristics.Contains("tv"))
            return DeviceType.TV;
        else if (characteristics.Contains("watch"))
            return DeviceType.Wear;
        else if (characteristics.Contains("tablet"))
            return DeviceType.Tablet;
        else if (characteristics.Contains("tablet"))
            return DeviceType.Tablet;
        else
            return DeviceType.Phone;
    }
}