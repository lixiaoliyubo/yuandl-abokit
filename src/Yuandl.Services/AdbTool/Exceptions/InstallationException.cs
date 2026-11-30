// 【模块】src/Yuandl.Services/AdbTool/Exceptions/InstallationException.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System;

namespace Yuandl.Services.AdbTool.Exceptions;

/// <summary>
/// 安装异常类
/// </summary>
public class InstallationException : Exception
{
    /// <summary>
    /// 构造函数
    /// </summary>
    public InstallationException() : base()
    {}

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="message">异常消息</param>
    public InstallationException(string message) : base(message)
    {}

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="message">异常消息</param>
    /// <param name="innerException">内部异常</param>
    public InstallationException(string message, Exception innerException) : base(message, innerException)
    {}
}
