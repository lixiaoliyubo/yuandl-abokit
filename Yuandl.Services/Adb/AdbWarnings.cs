// 【模块】Yuandl.Services/Adb/AdbWarnings.cs
// 【前端入口】经宿主桥接 NativeBridge.Adb 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Adb;

/// <summary>
/// ADB 页「友情提示」的**稳定标识**（不是文案）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>为什么服务层不再直接返回句子</b>：界面语言由前端切换，
/// 宿主把中文或英文句子透传上去，必然有一半用户看到外语。
/// 现在服务层只回这里的标识，由 <c>NativeBridge.Adb</c> 拼成词条键
/// （<c>pages.adb.warn.&lt;id&gt;</c>），文案在前端 <c>locales/pages/adb.ts</c>。
/// </para>
/// <para>
/// 值的命名规则：camelCase，与前端词条键名**逐字一致**（门禁可交叉校验）。
/// </para>
/// </remarks>
internal static class AdbWarnings
{
    /// <summary>
    /// 未选择设备。
    /// </summary>
    public const string DeviceRequired = "deviceRequired";

    /// <summary>
    /// 选中的设备不在线。
    /// </summary>
    public const string DeviceOffline = "deviceOffline";

    /// <summary>
    /// 未选择设备或文件路径。
    /// </summary>
    public const string DeviceAndFileRequired = "deviceAndFileRequired";

    /// <summary>
    /// 未选择设备或未填写 shell 命令。
    /// </summary>
    public const string DeviceAndCommandRequired = "deviceAndCommandRequired";

    /// <summary>
    /// 未选择设备或 APK 文件。
    /// </summary>
    public const string DeviceAndApkRequired = "deviceAndApkRequired";

    /// <summary>
    /// 找不到 adb.exe（模拟器投屏依赖它）。
    /// </summary>
    public const string ScrcpyAdbMissing = "scrcpyAdbMissing";

    /// <summary>
    /// 配置的 scrcpy.exe 不存在。
    /// </summary>
    public const string ScrcpyMissing = "scrcpyMissing";

    /// <summary>
    /// 启动未成功（设备启动 / 模拟器拉起失败）。
    /// </summary>
    public const string StartFailed = "startFailed";

    /// <summary>
    /// 已有设备正在录屏。
    /// </summary>
    public const string RecordAlreadyRunning = "recordAlreadyRunning";

    /// <summary>
    /// 当前没有正在进行的录屏。
    /// </summary>
    public const string RecordNotRunning = "recordNotRunning";

    /// <summary>
    /// 录屏启动失败。
    /// </summary>
    public const string RecordFailed = "recordFailed";

    /// <summary>
    /// 录屏文件拉取失败。
    /// </summary>
    public const string RecordPullFailed = "recordPullFailed";

    /// <summary>
    /// 设备文件路径不能为空。
    /// </summary>
    public const string PathRequired = "pathRequired";

    /// <summary>
    /// 设备文件操作失败（新建 / 删除 / 重命名）。
    /// </summary>
    public const string FileOperationFailed = "fileOperationFailed";
}
