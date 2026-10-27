using System;

namespace Yuandl.Extensions.AdbTool.Exceptions;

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
    /// <param name="message">
    /// 异常消息
    /// </param>
    public InstallationException(string message) : base(message)
    {}

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="message">
    /// 异常消息
    /// </param>
    /// <param name="innerException">
    /// 内部异常
    /// </param>
    public InstallationException(string message, Exception innerException) : base(message, innerException)
    {}
}
