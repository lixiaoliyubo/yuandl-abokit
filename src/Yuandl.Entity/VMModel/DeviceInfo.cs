// 【模块】src/Yuandl.Entity/VMModel/DeviceInfo.cs
// 【性质】数据实体层（数据库/服务共用模型）
using System.Net;
using Yuandl.Entity.Enums;

namespace Yuandl.Entity.VMModel;


/// <summary>
/// 表示Android设备的详细信息
/// </summary>
/// <remarks>
/// 服务层只做数据装载、经桥接以快照 JSON 回传前端，无需属性通知，
/// 故为普通 POCO。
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
    /// <remarks>
    /// 格式为"宽x高"，例如"1920x1080"
    /// </remarks>
    public string Resolution { get; set; } = string.Empty;

    /// <summary>
    /// 设备屏幕密度（DPI）
    /// </summary>
    public int Density { get; set; }

    /// <summary>
    /// Android API Level（<c>ro.build.version.sdk</c>，如 34）
    /// </summary>
    public int ApiLevel { get; set; }

    /// <summary>
    /// 电池电量百分比（0-100，取 <c>dumpsys battery</c> 的 level）
    /// </summary>
    public int BatteryLevel { get; set; }

    /// <summary>
    /// 电池充电状态（Charging / Discharging / NotCharging / Full / Unknown）
    /// </summary>
    public string BatteryStatus { get; set; } = string.Empty;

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

    /// <summary>
    /// 是否为模拟器（<see cref="Type"/> 为 <see cref="DeviceType.Emulator"/>）。
    /// </summary>
    public bool IsEmulator => Type == DeviceType.Emulator;

    /// <summary>
    /// 当前是否已连接（<see cref="State"/> 为 <see cref="DeviceState.Online"/>）。
    /// </summary>
    public bool IsConnected => State == DeviceState.Online;

    /// <summary>
    /// 供界面展示的设备名称：<see cref="Model"/> 为空时退回 <see cref="Name"/>，
    /// 否则为「制造商 + 型号」。
    /// </summary>
    public string DisplayName => string.IsNullOrEmpty(Model) ? Name : $"{Manufacturer} {Model}";
}
