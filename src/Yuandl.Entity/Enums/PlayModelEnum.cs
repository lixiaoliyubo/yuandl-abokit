// 【模块】src/Yuandl.Entity/Enums/PlayModelEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// 播放模式。
/// </summary>
public enum PlayModelEnum
{
    ListLoop, //列表循环
    SimpleLoop, //单曲循环
    RandomPlay, //随机循环
    OrderPlay, //顺序循环
}
