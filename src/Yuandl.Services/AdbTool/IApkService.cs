// 【模块】src/Yuandl.Services/AdbTool/IApkService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Collections.ObjectModel;
using Yuandl.Entity.VMModel;

namespace Yuandl.Services.AdbTool;

/// <summary>
/// APK 管理服务接口
/// </summary>
public interface IApkService
{
    /// <summary>
    /// 获取APK文件的详细信息
    /// </summary>
    /// <param name="packageName">应用包名</param>
    /// <param name="deviceId">设备ID</param>
    /// <returns>APK信息对象，如果解析失败则返回null</returns>
    Task<ApkInfo?> GetApkInfo(string deviceId, string packageName);

    /// <summary>
    /// 安装APK
    /// </summary>
    Task<(bool, string)> InstallApk(string deviceId, string filePath, bool reinstall = false);

    /// <summary>
    /// 卸载应用
    /// </summary>
    Task<(bool, string)> UninstallApp(string deviceId, string packageName, bool keepData = false);

    /// <summary>
    /// 获取设备已安装的应用列表
    /// </summary>
    Task<bool> GetInstalledApps(ObservableCollection<ApkInfo> apps, string deviceId, bool systemApps, CancellationToken token);

    /// <summary>
    /// 清除应用数据
    /// </summary>
    Task<bool> ClearAppData(string deviceId, string packageName);

    /// <summary>
    /// 启动应用
    /// </summary>
    Task<bool> StartApp(string deviceId, string packageName);

    /// <summary>
    /// 停止应用
    /// </summary>
    Task<bool> StopApp(string deviceId, string packageName);
} 