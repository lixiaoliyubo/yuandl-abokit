// 【模块】Yuandl.Services/FileSystem/GitReview/GitReviewException.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// Git 代码审查域的业务异常：带机器可读错误码，由桥接层统一转成 <c>ok:false</c> 回包。
/// </summary>
/// <remarks>
/// 移植自 GitDiffReviewer（§10）：错误码是**前端词条路由的键**（如 <c>NotARepo</c>），
/// 不是给用户看的文案 —— 文案一律由前端按当前语言渲染。
/// </remarks>
public sealed class GitReviewException : Exception
{
    /// <summary>
    /// 机器可读错误码（NotARepo / GitNotFound / PathEscape …）。
    /// </summary>
    public string Code { get; }

    /// <summary>
    /// 用错误码与说明构造异常。
    /// </summary>
    public GitReviewException(string code, string message) : base(message)
    {
        Code = code;
    }
}
