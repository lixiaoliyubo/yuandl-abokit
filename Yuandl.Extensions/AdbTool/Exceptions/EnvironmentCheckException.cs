using System;

namespace Yuandl.Extensions.AdbTool.Exceptions;

/// <summary>
/// 环境检查异常类
/// </summary>
public class EnvironmentCheckException : Exception
{
    /// <summary>
    /// 构造函数
    /// </summary>
    public EnvironmentCheckException() : base()
    {}

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="message">
    /// 异常消息
    /// </param>
    public EnvironmentCheckException(string message) : base(message)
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
    public EnvironmentCheckException(string message, Exception innerException) : base(message, innerException)
    {}
}
