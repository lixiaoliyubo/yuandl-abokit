// 【模块】src/Yuandl.Entity/Enums/DeviceType.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;
/// <summary>
/// 设备类型枚举
/// </summary>
public enum DeviceType
{
    /// <summary>
    /// 未知设备类型
    /// </summary>
    Unknown,

    /// <summary>
    /// 模拟器
    /// </summary>
    Emulator,

    /// <summary>
    /// 手机
    /// </summary>
    Phone,

    /// <summary>
    /// 平板
    /// </summary>
    Tablet,

    /// <summary>
    /// 电视
    /// </summary>
    TV,

    /// <summary>
    /// 可穿戴设备
    /// </summary>
    Wear
}
