// 【模块】src/Yuandl.Services/AdbTool/Exceptions/EnvironmentCheckException.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System;

namespace Yuandl.Services.AdbTool.Exceptions;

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
    /// <param name="message">异常消息</param>
    public EnvironmentCheckException(string message) : base(message)
    {}

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="message">异常消息</param>
    /// <param name="innerException">内部异常</param>
    public EnvironmentCheckException(string message, Exception innerException) : base(message, innerException)
    {}
}
