using ScreenRecorderLib;
using SRecorder = ScreenRecorderLib.Recorder;

namespace Yuandl.DevTools.Services.Recorder;

/// <summary>一个音频设备（投影给前端下拉框）。</summary>
/// <param name="DeviceName">引擎用的设备名（<c>AudioOptions.AudioInputDevice</c> 要的值）。</param>
/// <param name="FriendlyName">给人看的名字。</param>
internal sealed record RecordingAudioDevice(string DeviceName, string FriendlyName);

/// <summary>一个显示器。</summary>
/// <param name="Index">驱动器序号（<c>Recorder.GetDisplays()</c> 的下标，录制时要回传）。</param>
/// <param name="FriendlyName">显示名。</param>
/// <param name="DeviceName">设备名（同 <c>FriendlyName</c>，引擎里两者常相同）。</param>
internal sealed record RecordingDisplay(int Index, string FriendlyName, string DeviceName);

/// <summary>一个摄像头。</summary>
/// <param name="DeviceName">引擎用的设备名。</param>
/// <param name="FriendlyName">给人看的名字。</param>
internal sealed record RecordingCamera(string DeviceName, string FriendlyName);

/// <summary>
/// 录制设备枚举 —— 旧 <c>RecorderPageViewModel</c> 构造器里那几句
/// （<c>Recorder.GetSystemAudioDevices</c> ×2、<c>GetDisplays</c>、<c>GetSystemVideoCaptureDevices</c>）
/// 的宿主侧落点。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么单开一个类而不是塞进 <see cref="RecorderSession"/></b>：
/// 枚举是**无状态的只读探测**，且页面一进来就要（下拉框要先填好）；
/// 会话只在真正开录时才创建。混在一起会让"只是打开页面看看"也去构造一个会话对象。
/// </para>
/// <para>
/// 🔴 <b>枚举可能抛异常</b>：<c>GetSystemAudioDevices</c> 内部会碰 Windows 音频终结点，
/// 无声卡 / 音频服务停止 / 无摄像头的机器上会抛 <c>COMException</c> 一类。
/// 旧版没兜（直接崩在 ViewModel 构造器里），这里逐项 try 住并回空列表 ——
/// "没有麦克风"不该让整页打不开。
/// </para>
/// </remarks>
internal static class RecorderDevices
{
    /// <summary>是否有任何音频设备（供前端判断要不要禁用相关选项）。</summary>
    public static (IReadOnlyList<RecordingAudioDevice> Input, IReadOnlyList<RecordingAudioDevice> Output) AudioDevices()
        => (Audio(AudioDeviceSource.InputDevices), Audio(AudioDeviceSource.OutputDevices));

    private static IReadOnlyList<RecordingAudioDevice> Audio(AudioDeviceSource source)
    {
        try
        {
            return SRecorder.GetSystemAudioDevices(source)
                .Select(d => new RecordingAudioDevice(d.DeviceName, d.FriendlyName))
                .ToList();
        }
        catch (Exception ex)
        {
            Web.StartupDiagnostics.Write($"[录屏] 枚举音频设备失败（{source}）：{ex.Message}");
            return [];
        }
    }

    /// <summary>枚举显示器。</summary>
    public static IReadOnlyList<RecordingDisplay> Displays()
    {
        try
        {
            return SRecorder.GetDisplays()
                .Select((d, i) => new RecordingDisplay(i, d.FriendlyName, d.DeviceName))
                .ToList();
        }
        catch (Exception ex)
        {
            Web.StartupDiagnostics.Write($"[录屏] 枚举显示器失败：{ex.Message}");
            return [];
        }
    }

    /// <summary>枚举摄像头。</summary>
    public static IReadOnlyList<RecordingCamera> Cameras()
    {
        try
        {
            return SRecorder.GetSystemVideoCaptureDevices()
                .Select(c => new RecordingCamera(c.DeviceName, c.FriendlyName))
                .ToList();
        }
        catch (Exception ex)
        {
            Web.StartupDiagnostics.Write($"[录屏] 枚举摄像头失败：{ex.Message}");
            return [];
        }
    }
}
