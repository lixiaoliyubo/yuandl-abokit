// 【模块】src/Yuandl.Services/AdbTool/EnvironmentConfig.cs
// 【前端入口】经宿主桥接 FileBridge 暴露 —— 前端 hostApi.file.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using Yuandl.Common.Helper;

namespace Yuandl.Services.AdbTool;

/// <summary>
/// 环境配置静态类
/// </summary>
public static class EnvironmentConfig
{
    /// <summary>
    /// 版本常量
    /// </summary>
    public static class Versions
    {
        /// <summary>
        /// 目标 Android API 级别（30 = Android 11）。
        /// </summary>
        public const string AndroidApiLevel = "30";  // Android 11

        /// <summary>
        /// Android SDK Build-Tools 版本号。
        /// </summary>
        public const string BuildToolsVersion = "30.0.3";

        /// <summary>
        /// 系统镜像修订版本号（r09）。
        /// </summary>
        public const string SystemImageRevision = "r09";
    }

    /// <summary>
    /// 本地路径配置
    /// </summary>
    public static class Paths
    {
        // 获取基础目录，优先使用D盘，否则使用C盘
        /// <summary>
        /// 工具安装基础目录（<c>D:\Android</c> 或 <c>C:\Android</c>）。
        /// </summary>
        public static readonly string ToolsDir = GetToolsDir();

        /// <summary>
        /// 下载与解压用的临时目录。
        /// </summary>
        public static readonly string TempDir = Path.Combine(ToolsDir, "temp");

        // Android 用户目录
        /// <summary>
        /// Android 用户目录（<c>.android</c>）。
        /// </summary>
        public static readonly string AndroidHome = GetAvdDir();// Path.Combine(ToolsDir, ".android");

        /// <summary>
        /// AVD（模拟器实例）目录。
        /// </summary>
        public static readonly string AvdDir = Path.Combine(AndroidHome, "avd");

        // SDK 目录结构
        /// <summary>
        /// Android SDK 根目录。
        /// </summary>
        public static readonly string SdkDir = Path.Combine(ToolsDir, "android-sdk");  // 修改这里，确保只有一层

        /// <summary>
        /// platform-tools 目录（含 adb.exe）。
        /// </summary>
        public static readonly string PlatformToolsDir = Path.Combine(SdkDir, "platform-tools");

        /// <summary>
        /// platforms 目录（含各 API 级别的 android.jar）。
        /// </summary>
        public static readonly string PlatformDir = Path.Combine(SdkDir, "platforms");

        /// <summary>
        /// 模拟器目录（含 emulator.exe）。
        /// </summary>
        public static readonly string EmulatorDir = Path.Combine(SdkDir, "emulator");

        /// <summary>
        /// build-tools 目录。
        /// </summary>
        public static readonly string BuildToolsDir = Path.Combine(SdkDir, "build-tools");

        /// <summary>
        /// 系统镜像目录。
        /// </summary>
        public static readonly string SystemImagesDir = Path.Combine(SdkDir,"system-images");

        /// <summary>
        /// 命令行工具目录（sdkmanager / avdmanager 所在）。
        /// </summary>
        public static readonly string CmdlineToolsDir = Path.Combine(SdkDir, "cmdline-tools", "latest");

        // 可执行文件
        /// <summary>
        /// adb 可执行文件完整路径。
        /// </summary>
        public static readonly string AdbPath = Path.Combine(PlatformToolsDir, "adb.exe");

        /// <summary>
        /// 模拟器可执行文件完整路径。
        /// </summary>
        public static readonly string EmulatorPath = Path.Combine(EmulatorDir, "emulator.exe");

        /// <summary>
        /// sdkmanager 批处理文件完整路径。
        /// </summary>
        public static readonly string SdkManagerPath = Path.Combine(CmdlineToolsDir, "bin", "sdkmanager.bat");

        /// <summary>
        /// avdmanager 批处理文件完整路径。
        /// </summary>
        public static readonly string AvdManagerPath = Path.Combine(CmdlineToolsDir, "bin", "avdmanager.bat");

        /// <summary>
        /// 获取工具安装基础目录
        /// 优先选择D盘，如果D盘不可用则使用C盘
        /// </summary>
        /// <returns>可用的基础目录绝对路径；D 盘不可用时返回 <c>C:\Android</c>。</returns>
        private static string GetToolsDir()
        {
            var dDrivePath = Path.Combine("D:", "Android");
            var cDrivePath = Path.Combine("C:", "Android");

            try
            {
                // 检查D盘是否存在且可写
                if (Directory.Exists("D:\\") &&
                    (Directory.Exists(dDrivePath) || CanCreateDirectory(dDrivePath)))
                {
                    return dDrivePath;
                }
            }
            catch
            {
                // 如果访问D盘出错，忽略异常，使用C盘
            }

            return cDrivePath;
        }
        /// <summary>
        /// 获取 AVD（模拟器实例）存放目录。
        /// </summary>
        /// <returns><c>D:\Android\.android</c> 可用时用它，否则返回用户目录下的 <c>.android</c>。</returns>
        private static string GetAvdDir()
        {
            var dDrivePath = Path.Combine("D:", "Android", ".android");
            var cDrivePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android");

            try
            {
                // 检查D盘是否存在且可写
                if (Directory.Exists("D:\\") && Directory.Exists(dDrivePath) && CanCreateDirectory(dDrivePath))
                {
                    return dDrivePath;
                }
            }
            catch
            {
                // 如果访问D盘出错，忽略异常，使用C盘
            }

            return cDrivePath;
        }

        /// <summary>
        /// 查找ADB工具的路径
        /// </summary>
        /// <returns>已找到的 adb.exe 绝对路径；全部候选都不存在时返回裸命令名 <c>adb</c>（依赖 PATH）。</returns>
        public static string FindAdbPath()
        {
            // 从环境变量中查找
            var androidHome = Environment.GetEnvironmentVariable("ANDROID_HOME");
            if (!string.IsNullOrEmpty(androidHome))
            {
                var adbPath = Path.Combine(androidHome, "platform-tools", "adb.exe");
                if (File.Exists(adbPath))
                {
                    return adbPath;
                }
            }

            // 在默认安装目录中查找
            var defaultPaths = new[]
            {
            @"D:\Android\android-sdk\platform-tools",
            @"C:\Program Files\Android\android-sdk\platform-tools",
            @"C:\Program Files (x86)\Android\android-sdk\platform-tools",
            @"C:\Program Files\Android\Android Studio\platform-tools",
            @"C:\Users\%USERNAME%\AppData\Local\Android\Sdk\platform-tools"
        };

            foreach (var path in defaultPaths)
            {
                var expandedPath = Environment.ExpandEnvironmentVariables(path);
                var adbPath = Path.Combine(expandedPath, "adb.exe");
                if (File.Exists(adbPath))
                {
                    return adbPath;
                }
            }

            return "adb";
        }
        /// <summary>
        /// 验证所有必需目录
        /// </summary>
        public static void ValidateDirectories()
        {
            var directories = new[]
            {
                ToolsDir,
                TempDir,
                AndroidHome,
                AvdDir,
                SdkDir,
                PlatformDir,
                PlatformToolsDir,
                EmulatorDir,
                SystemImagesDir,
                CmdlineToolsDir
            };

            foreach (var dir in directories)
            {
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
        }
        /// <summary>
        /// 检查是否可以在指定路径创建目录
        /// </summary>
        /// <param name="path">待检查的目录路径。</param>
        /// <returns>目录已存在或创建成功返回 <c>true</c>；无权限等异常返回 <c>false</c>。</returns>
        private static bool CanCreateDirectory(string path)
        {
            try
            {
                // 尝试创建目录
                Directory.CreateDirectory(path);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 下载链接配置
    /// </summary>
    public static class Downloads
    {
        // Java 环境
        /// <summary>
        /// JDK 17 下载地址候选列表（按顺序回退）。
        /// </summary>
        public static string[] JavaUrl = new string[] {
            "https://aka.ms/download-jdk/microsoft-jdk-17.0.12-windows-x64.zip",
            "https://download.oracle.com/java/17/archive/jdk-17.0.12_windows-x64_bin.zip",
            "https://mirrors.huaweicloud.com/openjdk/17/openjdk-17_windows-x64_bin.zip",
            "https://d.injdk.cn/d/download/openjdk/17/openjdk-17_windows-x64_bin.zip",
            "https://download.java.net/java/GA/jdk17/0d483333a00540d886896bac774ff48b/35/GPL/openjdk-17_windows-x64_bin.zip"
        };

        // Android SDK Command-line Tools
        /// <summary>
        /// Android SDK 命令行工具的下载地址候选列表。
        /// </summary>
        public static string[] CommandLineToolsUrl = new string[] {

            "https://mirrors.cloud.tencent.com/AndroidSDK/commandlinetools-win-13114758_latest.zip",
            "https://googledownloads.cn/android/repository/commandlinetools-win-13114758_latest.zip",
            "https://dl.google.com/android/repository/commandlinetools-win-13114758_latest.zip"
        };

        // Platform Tools (包含 ADB)
        /// <summary>
        /// platform-tools（含 ADB）的下载地址候选列表。
        /// </summary>
        public static string[] PlatformToolsUrl = new string[] {
            "https://mirrors.cloud.tencent.com/AndroidSDK/platform-tools_r36.0.2-win.zip",
            "https://googledownloads.cn/android/repository/platform-tools-latest-windows.zip",
            "https://dl.google.com/android/repository/platform-tools-latest-windows.zip"
        };

        // Android SDK 相关
        /// <summary>
        /// build-tools 的下载地址候选列表。
        /// </summary>
        public static string[] BuildToolsUrl = new string[] {// 
            $"https://mirrors.cloud.tencent.com/AndroidSDK/build-tools_r{Versions.BuildToolsVersion}-windows.zip",
            $"https://dl.google.com/android/repository/build-tools_r{Versions.BuildToolsVersion}-windows.zip",
            $"https://googledownloads.cn/android/repository/build-tools-windows_r19.0.2.zip"
        };
        /// <summary>
        /// 对应 API 级别的 platform 包下载地址。
        /// </summary>
        public static readonly string PlatformUrl = $"https://dl.google.com/android/repository/platform-{Versions.AndroidApiLevel}_r01.zip";

        // 模拟器相关
        /// <summary>
        /// 模拟器安装包的下载地址候选列表。
        /// </summary>
        public static string[] EmulatorUrl = new string[] {
            "https://mirrors.cloud.tencent.com/AndroidSDK/emulator-windows_x64-14518053.zip",
            "https://googledownloads.cn/android/repository/emulator-windows_x64-14518053.zip",
            "https://dl.google.com/android/repository/emulator-windows_x64-14518053.zip",
        };
        /// <summary>
        /// 对应 API 级别的 x86_64 系统镜像下载地址。
        /// </summary>
        public static readonly string SystemImageUrl = $"https://dl.google.com/android/repository/sys-img/google_apis/x86_64-{Versions.AndroidApiLevel}_{Versions.SystemImageRevision}.zip";

        // 皮肤和其他资源
        /// <summary>
        /// 设备皮肤资源包下载地址。
        /// </summary>
        public const string SkinsUrl = "https://dl.google.com/android/repository/devices-6_1.zip";

        /// <summary>
        /// SDK 附加组件包下载地址。
        /// </summary>
        public const string ExtrasUrl = "https://dl.google.com/android/repository/extras.zip";

    }

    /// <summary>
    /// SDK 配置
    /// </summary>
    public static class SdkConfig
    {
        /// <summary>
        /// 目标 API 级别（同 <see cref="Versions.AndroidApiLevel"/>）。
        /// </summary>
        public const string ApiLevel = Versions.AndroidApiLevel;

        /// <summary>
        /// 创建的 AVD 名称。
        /// </summary>
        public const string AvdName = $"Pixel_API_{Versions.AndroidApiLevel}";

        /// <summary>
        /// AVD 使用的设备型号。
        /// </summary>
        public const string AvdDevice = "pixel";

        /// <summary>
        /// AVD 的 CPU 架构。
        /// </summary>
        public const string AvdAbi = "x86_64";

        /// <summary>
        /// AVD 的系统镜像标签。
        /// </summary>
        public const string AvdTag = "google_apis";

        /// <summary>
        /// 系统镜像在 SDK 内的相对路径（用 <c>;</c> 分隔的层级）。
        /// </summary>
        public static readonly string SystemImagePath = string.Join(";",new string[] { "system-images", $"android-{ApiLevel}", AvdTag, AvdAbi });
    }

    /// <summary>
    /// 安装配置
    /// </summary>
    public static class InstallConfig
    {
        /// <summary>
        /// 写入 AVD <c>config.ini</c> 的硬件参数表。
        /// </summary>
        public static readonly Dictionary<string, string> AvdConfig = new Dictionary<string, string>
        {

    // 表示模拟器是否配备硬件键盘
    // 值为 "yes" 表示模拟器具备硬件键盘，用户可以通过键盘输入；值为 "no" 则表示没有硬件键盘
    { "hw.keyboard", "yes" }, 
    // 表示模拟器是否有主按键（如返回键、主页键等实体按键）
    // "yes" 表示有主按键，方便模拟物理设备上的实体按键操作
    { "hw.mainKeys", "yes" }, 
    // 表示硬件键盘是否有盖子（类似于翻盖手机的键盘盖）
    // "yes" 意味着模拟有键盘盖的场景，可用于模拟特定设备的键盘使用情况
    { "hw.keyboard.lid", "yes" }, 
    // 定义硬件键盘的字符映射表
    // "qwerty2" 是一种常见的字符映射方案，对应标准的 QWERTY 键盘布局，用于确定键盘按键与字符的对应关系
    { "hw.keyboard.charmap", "qwerty2" }, 
    // 表示模拟器是否有方向键（D-pad）
    // "yes" 表示具备方向键，可用于模拟游戏手柄或特定设备上的方向控制操作
    { "hw.dPad", "yes" }, 
    // 表示模拟器是否支持硬件控制
    // "yes" 表明模拟器支持硬件输入控制，如使用外部控制器等进行操作
    { "hw.controls", "yes" }, 
    // 表示模拟器是否有轨迹球
    // "yes" 表示具备轨迹球，轨迹球可以用于控制屏幕上的光标移动等操作
    { "hw.trackBall", "yes" }, 
    // 表示模拟器是否模拟加速度计传感器
    // "yes" 意味着模拟器可以模拟设备的加速度变化，常用于开发和测试需要使用加速度计的应用，如游戏中的重力感应功能
    { "hw.accelerometer", "yes" }, 
    // 表示模拟器是否模拟接近传感器
    // "yes" 表示支持模拟接近传感器，接近传感器可用于检测物体与设备的距离，例如打电话时检测手机是否靠近脸部以自动熄灭屏幕
    { "hw.sensors.proximity", "yes" }, 
    // 表示模拟器是否模拟磁场传感器
    // "yes" 表示可以模拟磁场传感器，磁场传感器可用于检测设备周围的磁场强度和方向，常用于指南针等应用
    { "hw.sensors.magnetic_field", "yes" }, 
    // 表示模拟器是否模拟方向传感器
    // "yes" 表示支持模拟方向传感器，方向传感器可用于确定设备的朝向，如在地图应用中指示方向
    { "hw.sensors.orientation", "yes" }, 
    // 表示模拟器是否模拟温度传感器
    // "yes" 表示可以模拟温度传感器，用于开发和测试需要获取设备周围温度信息的应用
    { "hw.sensors.temperature", "yes" }, 
    // 表示模拟器是否启用 GPU（图形处理单元）
    // "yes" 表示启用 GPU 加速，可提高模拟器的图形渲染性能，使图形界面更加流畅
    { "hw.gpu.enabled", "yes" }, 
    // 定义 GPU 的工作模式
    // "swiftshader_indirect" 是一种 GPU 模拟模式，使用 SwiftShader 软件渲染器进行间接的图形渲染，可在不支持硬件加速的环境中提供较好的图形性能
    { "hw.gpu.mode", "swiftshader_indirect" }, 
    // 定义模拟器分配的内存大小（以 MB 为单位）
    // "2048" 表示为模拟器分配 2048MB（即 2GB）的内存，可根据需要调整该值以满足不同应用的运行需求
    { "hw.ramSize", "2048" }, 
    // 定义模拟器屏幕的像素密度（DPI）
    // "420" 表示屏幕的像素密度为 420 DPI，不同的像素密度会影响应用在屏幕上的显示效果，如字体大小、图标尺寸等
    { "hw.lcd.density", "420" }, 
    // 定义模拟器屏幕的宽度（以像素为单位）
    // "1080" 表示屏幕宽度为 1080 像素，结合屏幕高度可确定屏幕的分辨率
    { "hw.lcd.width", "1080" }, 
    // 定义模拟器屏幕的高度（以像素为单位）
    // "1920" 表示屏幕高度为 1920 像素，与屏幕宽度共同构成 1080x1920 的分辨率
    { "hw.lcd.height", "1920" }, 
    // 定义模拟器模拟的设备名称
    // "pixel" 表示模拟的设备名称为 Pixel，常用于模拟 Google Pixel 系列手机的特性
    { "hw.device.name", "pixel" }, 
    // 定义模拟器模拟的设备制造商
    // "Google" 表示模拟的设备制造商为 Google，与设备名称结合可更准确地模拟特定品牌和型号的设备
    { "hw.device.manufacturer", "Google" }, 
    // 定义模拟器启动时的初始屏幕方向
    // "landscape" 表示初始屏幕方向为横向（横屏），也可以设置为 "portrait" 表示纵向（竖屏）
    { "hw.initialOrientation", "landscape" }, 
    // 表示模拟器的皮肤是否支持动态调整
    // "yes" 表示支持动态调整皮肤，可根据需要在运行时改变模拟器的外观
    { "skin.dynamic", "yes" }, 
    // 定义模拟器使用的皮肤名称
    // "1080x1920" 表示使用与 1080x1920 分辨率匹配的皮肤，皮肤可以定义模拟器的外观样式，如屏幕边框、按钮布局等
    { "skin.name", "1080x1920" }
        };
    }
}