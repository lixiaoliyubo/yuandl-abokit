// 【模块】src/Yuandl.Entity/Enums/DeviceState.cs
// 【性质】数据实体层（数据库/服务共用模型）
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