using System.Net;
using Yuandl.Entity.Enums;

namespace Yuandl.Entity.VMModel;


/// <summary>
/// 表示Android设备的详细信息
/// </summary>
/// <remarks>
/// 旧工程继承 ObservableObject（CommunityToolkit）并由 XAML 绑定消费；
/// 新工程服务层只做数据装载、经桥接以快照 JSON 回传前端，无需属性通知，
/// 故等价改写为普通 POCO（字段名/默认值与旧源生成属性一致）。
/// </remarks>
public class DeviceInfo
{
    /// <summary>
    /// 设备唯一标识符
    /// </summary>
    /// <remarks>
    /// 对于物理设备，通常是设备序列号
    /// 对于模拟器，通常是emulator-端口号的格式
    /// </remarks>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// 设备名称
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 设备型号
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// 设备制造商
    /// </summary>
    public string Manufacturer { get; set; } = string.Empty;

    /// <summary>
    /// Android系统版本
    /// </summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>
    /// 设备IP地址
    /// </summary>
    public IPAddress? IpAddress { get; set; }

    /// <summary>
    /// 设备MAC地址
    /// </summary>
    public string MacAddress { get; set; } = string.Empty;

    /// <summary>
    /// 设备类型（物理设备或模拟器）
    /// </summary>
    public DeviceType Type { get; set; }

    /// <summary>
    /// 是否为物理设备
    /// </summary>
    public bool IsConnectDev => (Type == DeviceType.Tablet || Type == DeviceType.Wear || Type == DeviceType.Phone || Type == DeviceType.TV) ;

    /// <summary>
    /// 设备状态（在线、离线等）
    /// </summary>
    public DeviceState State { get; set; }

    /// <summary>
    /// 设备序列号
    /// </summary>
    public string SerialNumber { get; set; } = string.Empty;

    /// <summary>
    /// 设备分辨率
    /// </summary>
    /// <remarks>格式为"宽x高"，例如"1920x1080"</remarks>
    public string Resolution { get; set; } = string.Empty;

    /// <summary>
    /// 设备屏幕密度（DPI）
    /// </summary>
    public int Density { get; set; }

    /// <summary>
    /// 是否打开日志
    /// </summary>
    public bool IsOpenLog { get; set; }

    /// <summary>
    /// 设备总内存（字节）
    /// </summary>
    public long TotalMemory { get; set; }

    /// <summary>
    /// 设备可用内存（字节）
    /// </summary>
    public long AvailableMemory { get; set; }

    /// <summary>
    /// CPU核心数
    /// </summary>
    public int CpuCores { get; set; }

    /// <summary>
    /// CPU型号
    /// </summary>
    public string CpuModel { get; set; } = string.Empty;

    /// <summary>
    /// 设备的总存储空间（字节）
    /// </summary>
    public long TotalStorage { get; set; }

    /// <summary>
    /// 设备已使用的存储空间（字节）
    /// </summary>
    public long UsedStorage { get; set; }

    /// <summary>
    /// 设备的可用存储空间（字节）
    /// </summary>
    public long AvailableStorage { get; set; }

    /// <summary>
    /// avd路径
    /// </summary>
    public string AvdPath { get; set; } = string.Empty;

    /// <summary>
    /// 安卓版本
    /// </summary>
    public string AndroidVersion { get; set; } = string.Empty;

    /// <summary>
    /// 设备的所有属性集合
    /// </summary>
    /// <remarks>
    /// 存储从adb shell getprop命令获取的所有系统属性
    /// </remarks>
    public Dictionary<string, string> Properties { get; set; } = new();

    public bool IsEmulator => Type == DeviceType.Emulator;
    public bool IsConnected => State == DeviceState.Online;

    // 便利属性
    public string MemoryInfo => $"{FormatSize(TotalMemory)} ({FormatSize(AvailableMemory)} 可用)";
    public string StorageInfo => $"{FormatSize(TotalStorage)} ({FormatSize(AvailableStorage)} 可用)";
    public string CpuInfo => $"{CpuModel} ({CpuCores}核)";

    // 显示名称
    public string DisplayName => string.IsNullOrEmpty(Model) ? Name : $"{Manufacturer} {Model}";


    /// <summary>
    /// 格式化文件大小
    /// </summary>
    /// <param name="bytes">字节数</param>
    /// <returns>返回格式化后的大小字符串</returns>
    private string FormatSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB", "TB" };
        int order = 0;
        double size = bytes;
        while (size >= 1024 && order < sizes.Length - 1)
        {
            order++;
            size = size / 1024;
        }
        return $"{size:0.##} {sizes[order]}";
    }
}
