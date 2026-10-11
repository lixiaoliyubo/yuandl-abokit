using System;
namespace Yuandl.Entity.Enums;
/// <summary>
/// 设备状态枚举
/// </summary>
public enum DeviceState
{
    /// <summary>
    /// 未知状态
    /// </summary>
    Unknown,

    /// <summary>
    /// 离线
    /// </summary>
    Offline,

    /// <summary>
    /// 在线
    /// </summary>
    Online,

    /// <summary>
    /// 未授权
    /// </summary>
    Unauthorized,

    /// <summary>
    /// 加载中
    /// </summary>
    Loading
}