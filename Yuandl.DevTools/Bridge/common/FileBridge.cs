// 【宿主桥接】Yuandl.DevTools/Bridge/common/FileBridge.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.file.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
﻿using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>file</c> 域宿主对象：本地文件系统读写与**原生文件对话框**。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么文件对话框必须在这里</b>：网页只能通过 <c>&lt;input type="file"&gt;</c> 拿到
/// 用户"选中文件的内容"，**拿不到完整路径**，也无法选择文件夹 / 指定保存位置。
/// 需要"路径本身"的场景（后续的批量转换、目录级工具）只能由原生侧弹系统对话框提供。
/// </para>
/// <para>
/// <b>返回值约定</b>：全部返回 <see cref="BridgeResult"/> 的 JSON。
/// 业务失败（不存在 / 无权限）走 <c>ok=false</c>，不抛异常 —— 见 <see cref="BridgeResult"/> 的说明。
/// </para>
/// <para>
/// <b>路径处理</b>：一律要求可解析的路径并规范化为绝对路径，
/// 避免相对路径随宿主进程工作目录漂移而产生"明明文件在却找不到"的困惑。
/// </para>
/// </remarks>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.AutoDual)]
public sealed class FileBridge
{
    private readonly Dispatcher _dispatcher;
    private readonly HostEventHub _eventHub;

    /// <summary>
    /// 进行中的批量替换任务（taskId → 取消令牌）。
    /// </summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _tasks = new();

    /// <summary>
    /// 桥接失败原因：词条键 + 参数（🔴 宿主只回标识，文案由前端渲染）。
    /// </summary>
    private sealed record FileFailure(
        string MessageKey,
        Dictionary<string, string>? MessageParams = null,
        string? Detail = null);

    /// <summary>
    /// 按「错误码 + 词条键 + 参数」产出失败回复（不留界面文案）。
    /// </summary>
    /// <param name="code">错误码，前端据此分支处理。</param>
    /// <param name="failure">失败原因，含词条键与参数。</param>
    /// <returns>序列化后的 <see cref="BridgeResult"/> 失败 JSON。</returns>
    private static string FailWith(string code, FileFailure failure) =>
        BridgeResult.FailJson(code, failure.Detail ?? string.Empty, failure.MessageKey, failure.MessageParams);

    /// <summary>
    /// 创建 <c>file</c> 域桥接对象。
    /// </summary>
    /// <param name="dispatcher">宿主 UI 线程调度器，用于弹出原生对话框。</param>
    /// <param name="eventHub">消息通道，用于回推批量替换进度。</param>
    internal FileBridge(Dispatcher dispatcher, HostEventHub eventHub)
    {
        _dispatcher = dispatcher;
        _eventHub = eventHub;
    }

    /// <summary>
    /// 判断路径是否存在，并区分文件 / 目录。
    /// </summary>
    /// <param name="path">待检测的文件或目录路径，相对路径按宿主工作目录解析。</param>
    /// <returns>含 <c>path</c>、<c>exists</c>、<c>isDirectory</c> 的 JSON；路径非法时返回失败回复。</returns>
    public Task<string> Exists(string path)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }

        bool isDirectory = Directory.Exists(full);

        return Task.FromResult(BridgeResult.OkJson(new
        {
            path = full,
            exists = isDirectory || File.Exists(full),
            isDirectory,
        }));
    }

    /// <summary>
    /// 读取文本文件（自动识别 BOM，无 BOM 按 UTF-8）。
    /// </summary>
    /// <param name="path">要读取的文件绝对路径。</param>
    /// <returns>含路径、正文、字符数与实测编码名的 JSON；文件不存在或无权限时返回失败回复。</returns>
    /// <remarks>
    /// 🔴 IO 丢线程池：宿主对象方法体在 UI 线程同步执行，读几 MB 文本会把窗口连同
    /// WebView 一起冻住（用户 2026-11-05 反馈「切换页面卡到无响应」）。
    /// </remarks>
    public Task<string> ReadText(string path)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }

        if (!File.Exists(full))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.fileNotExist", new { path = full }));
        }

        return Task.Run(() =>
        {
            try
            {
                using StreamReader reader = new(full, detectEncodingFromByteOrderMarks: true);
                string text = reader.ReadToEnd();

                return BridgeResult.OkJson(new
                {
                    path = full,
                    text,
                    length = text.Length,
                    encoding = reader.CurrentEncoding.WebName,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return BridgeResult.FailJson("ReadFailed", ex.Message, "pages.host.detail.readFailed", new { detail = ex.Message });
            }
        });
    }

    /// <summary>
    /// 读取文件并返回 Base64 文本（供图片等**二进制**内容使用）。
    /// </summary>
    /// <remarks>
    /// 新增文本读取接口：<see cref="ReadText"/> 会把二进制
    /// 按 UTF-8 解码而损坏内容，前端要读图片必须先拿到原始字节。
    /// </remarks>
    /// <param name="path">要读取的文件绝对路径。</param>
    /// <returns>含路径、Base64 正文、字节数与推断 MIME 类型的 JSON；读取失败时返回失败回复。</returns>
    public Task<string> ReadBase64(string path)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }

        if (!File.Exists(full))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.fileNotExist", new { path = full }));
        }

        // 🔴 IO 丢线程池（同 ReadText）：图片可能几十 MB，Base64 编码同样耗时
        return Task.Run(() =>
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(full);

                return BridgeResult.OkJson(new
                {
                    path = full,
                    base64 = Convert.ToBase64String(bytes),
                    length = bytes.Length,
                    mimeType = GuessMimeType(full),
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return BridgeResult.FailJson("ReadFailed", ex.Message, "pages.host.detail.readFailed", new { detail = ex.Message });
            }
        });
    }

    /// <summary>
    /// 写入文本文件（UTF-8 无 BOM，自动创建上级目录）。
    /// </summary>
    /// <param name="path">目标文件绝对路径。</param>
    /// <param name="content">要写入的文本；<c>null</c> 按空串处理。</param>
    /// <returns>含目标路径与写入字符数的 JSON；写入失败时返回失败回复。</returns>
    public Task<string> WriteText(string path, string content)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }

        string value = content ?? string.Empty;

        // 🔴 IO 丢线程池（同 ReadText）：写大文本同样会占住 UI 线程
        return Task.Run(() =>
        {
            try
            {
                string? directory = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(full, value, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                return BridgeResult.OkJson(new { path = full, length = value.Length });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return BridgeResult.FailJson("WriteFailed", ex.Message, "pages.host.detail.writeFailed", new { detail = ex.Message });
            }
        });
    }

    /// <summary>
    /// 写入**二进制**文件（内容以 Base64 传入），自动创建上级目录。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="WriteText"/> 配对：文本走 UTF-8 编码，二进制（ICO / 图片 / 压缩包）必须走这条，
    /// 否则字节会被编码器改写。桥接参数**只支持字符串**，故二进制一律以 Base64 传递。
    /// 新增 ICO 落盘接口（前端拼好 ICO 容器后要落盘）。
    /// </remarks>
    /// <param name="path">目标文件绝对路径。</param>
    /// <param name="base64">文件内容的 Base64 文本。</param>
    /// <returns>含目标路径与写入字节数的 JSON；Base64 非法或写入失败时返回失败回复。</returns>
    public Task<string> WriteBase64(string path, string base64)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String((base64 ?? string.Empty).Trim());
        }
        catch (FormatException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidBase64", string.Empty, "pages.host.errors.InvalidBase64"));
        }

        // 🔴 IO 丢线程池（同 ReadText）
        return Task.Run(() =>
        {
            try
            {
                string? directory = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(full, bytes);

                return BridgeResult.OkJson(new { path = full, length = bytes.Length });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return BridgeResult.FailJson("WriteFailed", ex.Message, "pages.host.detail.writeFailed", new { detail = ex.Message });
            }
        });
    }

    /// <summary>
    /// 列出目录内容（目录优先，其次按名称不区分大小写排序）。
    /// </summary>
    /// <param name="path">要列举的目录绝对路径。</param>
    /// <returns>含目录路径、条目数与条目数组的 JSON；目录不存在或读取失败时返回失败回复。</returns>
    public Task<string> List(string path)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }

        if (!Directory.Exists(full))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.directoryNotExist", new { path = full }));
        }

        // 🔴 目录枚举丢线程池：网络盘 / 几万条目的目录能枚举几百毫秒
        return Task.Run(() =>
        {
            try
            {
                List<FileEntryDto> entries = new DirectoryInfo(full)
                    .EnumerateFileSystemInfos()
                    .OrderByDescending(entry => entry is DirectoryInfo)
                    .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(ToEntryDto)
                    .ToList();

                return BridgeResult.OkJson(new
                {
                    path = full,
                    count = entries.Count,
                    entries,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return BridgeResult.FailJson("ListFailed", ex.Message, "pages.host.detail.listFailed", new { detail = ex.Message });
            }
        });
    }

    /// <summary>
    /// 取路径的详细信息（大小 / 时间 / 属性）。
    /// </summary>
    /// <param name="path">文件或目录的绝对路径。</param>
    /// <returns>单个 <see cref="FileEntryDto"/> 的 JSON；路径不存在或读取失败时返回失败回复。</returns>
    public Task<string> GetInfo(string path)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }

        if (!File.Exists(full) && !Directory.Exists(full))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.pathNotExist", new { path = full }));
        }

        try
        {
            return Task.FromResult(BridgeResult.OkJson(
                File.Exists(full)
                    ? ToEntryDto(new FileInfo(full))
                    : ToEntryDto(new DirectoryInfo(full))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(BridgeResult.FailJson("StatFailed", ex.Message, "pages.host.detail.statFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 取系统特殊目录的绝对路径。
    /// </summary>
    /// <param name="name"><c>desktop</c> / <c>documents</c> / <c>downloads</c> / <c>pictures</c> / <c>appdata</c> / <c>localappdata</c> / <c>temp</c>（大小写不敏感）。</param>
    /// <returns>含规范化目录名与绝对路径的 JSON；名称不支持时返回失败回复。</returns>
    public Task<string> GetSpecialFolder(string name)
    {
        string key = (name ?? string.Empty).Trim().ToLowerInvariant();

        string? resolved = key switch
        {
            "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "pictures" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "downloads" => Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            "appdata" => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "localappdata" => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "temp" => Path.GetTempPath(),
            _ => null,
        };

        return Task.FromResult(string.IsNullOrEmpty(resolved)
            ? BridgeResult.FailJson("UnknownFolder", string.Empty, "pages.host.detail.unknownFolder", new { name })
            : BridgeResult.OkJson(new { name = key, path = resolved }));
    }

    /// <summary>
    /// 弹出系统"打开文件"对话框，返回用户选中的绝对路径。
    /// </summary>
    /// <param name="optionsJson">可选的 JSON：<c>{ title, filter, multiselect, initialDirectory }</c>。</param>
    /// <returns>含 <c>canceled</c> 与 <c>paths</c>（多选时为多个路径）的 JSON。</returns>
    public async Task<string> PickOpen(string optionsJson)
    {
        FileDialogOptions options = ParseOptions(optionsJson);

        return await _dispatcher.InvokeAsync(() =>
        {
            OpenFileDialog dialog = new()
            {
                // 🔴 默认不写死界面文案：标题/过滤器由前端按当前语言传入；
                //    未传时交给系统默认（系统自己的本地化，宿主不掺和）。
                Title = options.Title ?? string.Empty,
                Filter = options.Filter ?? string.Empty,
                Multiselect = options.Multiselect,
            };

            ApplyInitialDirectory(dialog, options.InitialDirectory);
            bool? accepted = ShowDialog(dialog);

            return accepted == true
                ? BridgeResult.OkJson(new { canceled = false, paths = dialog.FileNames })
                : BridgeResult.OkJson(new { canceled = true, paths = Array.Empty<string>() });
        });
    }

    /// <summary>
    /// 弹出系统"选择文件夹"对话框。
    /// </summary>
    /// <param name="optionsJson">可选的 JSON：<c>{ title, initialDirectory }</c>。</param>
    /// <returns>含 <c>canceled</c> 与 <c>path</c>（取消时为 <c>null</c>）的 JSON。</returns>
    public async Task<string> PickFolder(string optionsJson)
    {
        FileDialogOptions options = ParseOptions(optionsJson);

        return await _dispatcher.InvokeAsync(() =>
        {
            OpenFolderDialog dialog = new()
            {
                Title = options.Title ?? string.Empty,
                Multiselect = false,
            };

            ApplyInitialDirectory(dialog, options.InitialDirectory);
            bool? accepted = ShowDialog(dialog);

            return accepted == true
                ? BridgeResult.OkJson(new { canceled = false, path = dialog.FolderName })
                : BridgeResult.OkJson(new { canceled = true, path = (string?)null });
        });
    }

    /// <summary>
    /// 弹出系统"另存为"对话框。
    /// </summary>
    /// <param name="optionsJson">可选的 JSON：<c>{ title, filter, fileName, initialDirectory }</c>。</param>
    /// <returns>含 <c>canceled</c> 与 <c>path</c>（取消时为 <c>null</c>）的 JSON。</returns>
    public async Task<string> PickSave(string optionsJson)
    {
        FileDialogOptions options = ParseOptions(optionsJson);

        return await _dispatcher.InvokeAsync(() =>
        {
            SaveFileDialog dialog = new()
            {
                Title = options.Title ?? string.Empty,
                Filter = options.Filter ?? string.Empty,
                FileName = options.FileName ?? string.Empty,
            };

            ApplyInitialDirectory(dialog, options.InitialDirectory);
            bool? accepted = ShowDialog(dialog);

            return accepted == true
                ? BridgeResult.OkJson(new { canceled = false, path = dialog.FileName })
                : BridgeResult.OkJson(new { canceled = true, path = (string?)null });
        });
    }

    // 内部辅助

    /// <summary>
    /// 规范化路径；失败时给出可直接展示的原因。
    /// </summary>
    /// <param name="path">用户传入的原始路径，可为空。</param>
    /// <param name="full">规范化后的绝对路径；失败时为空串。</param>
    /// <param name="failure">失败原因；成功时为 <c>null</c>。</param>
    /// <returns>规范化成功返回 <c>true</c>。</returns>
    private static bool TryNormalizePath(string? path, out string full, out FileFailure? failure)
    {
        full = string.Empty;
        failure = null;

        if (string.IsNullOrWhiteSpace(path))
        {
            failure = new FileFailure("pages.host.detail.pathEmpty");
            return false;
        }

        try
        {
            full = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            failure = new FileFailure(
                "pages.host.detail.pathFailed",
                new Dictionary<string, string> { ["detail"] = ex.Message },
                ex.Message);
            return false;
        }
    }

    /// <summary>
    /// 按扩展名猜 MIME 类型。
    /// </summary>
    /// <remarks>
    /// 只覆盖工具集会用到的图片类型；猜不出时给 <c>application/octet-stream</c>，
    /// 前端据此决定能否直接预览。**刻意不做内容嗅探** —— 读魔数会引入额外 IO，
    /// 对当前场景收益不成正比。
    /// </remarks>
    /// <param name="path">文件路径，仅取其扩展名。</param>
    /// <returns>MIME 类型；未知扩展名返回 <c>application/octet-stream</c>。</returns>
    private static string GuessMimeType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            ".ico" => "image/x-icon",
            _ => "application/octet-stream",
        };

    /// <summary>
    /// 把 <see cref="FileSystemInfo"/> 转换为前端可见的目录项。
    /// </summary>
    /// <param name="info">文件或目录信息对象。</param>
    /// <returns>填充好名称、路径、大小与修改时间等字段的 DTO。</returns>
    private static FileEntryDto ToEntryDto(FileSystemInfo info)
    {
        bool isDirectory = info is DirectoryInfo;

        long size = 0;
        if (info is FileInfo file)
        {
            try
            {
                size = file.Length;
            }
            catch (IOException)
            {
                // 文件在枚举与取属性之间被删除时忽略大小
            }
        }

        return new FileEntryDto
        {
            Name = info.Name,
            FullPath = info.FullName,
            IsDirectory = isDirectory,
            Size = size,
            LastWriteTime = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            Extension = isDirectory ? string.Empty : info.Extension,
        };
    }

    /// <summary>
    /// 反序列化对话框选项；空白或解析失败时退回默认值，保证对话框仍能弹出。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON，可为空。</param>
    /// <returns>可用的对话框选项实例，永不为 <c>null</c>。</returns>
    private static FileDialogOptions ParseOptions(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
        {
            return new FileDialogOptions();
        }

        try
        {
            return BridgeJson.Deserialize<FileDialogOptions>(optionsJson) ?? new FileDialogOptions();
        }
        catch (System.Text.Json.JsonException)
        {
            // 选项解析失败不应阻塞对话框弹出，退回默认值
            return new FileDialogOptions();
        }
    }

    /// <summary>
    /// 设置对话框的初始目录。
    /// </summary>
    /// <remarks>
    /// <see cref="OpenFolderDialog"/> 与 <see cref="FileDialog"/> 是**兄弟关系**
    /// （都继承 <see cref="CommonDialog"/>），只有各自声明了 <c>InitialDirectory</c>，
    /// 故此处按实际类型分派，不能统一当作 <see cref="FileDialog"/> 处理。
    /// </remarks>
    /// <param name="dialog">待设置的对话框。</param>
    /// <param name="initialDirectory">初始目录；为空或不存在时保持系统默认。</param>
    private static void ApplyInitialDirectory(CommonDialog dialog, string? initialDirectory)
    {
        if (string.IsNullOrWhiteSpace(initialDirectory) || !Directory.Exists(initialDirectory))
        {
            return;
        }

        switch (dialog)
        {
            case FileDialog fileDialog:
                fileDialog.InitialDirectory = initialDirectory;
                break;
            case OpenFolderDialog folderDialog:
                folderDialog.InitialDirectory = initialDirectory;
                break;
        }
    }

    /// <summary>
    /// 优先以主窗口为 Owner 弹框（保证模态正确、居中于窗口）。
    /// </summary>
    /// <param name="dialog">要显示的系统对话框。</param>
    /// <returns>用户确认返回 <c>true</c>，取消返回 <c>false</c>，关闭返回 <c>null</c>。</returns>
    private static bool? ShowDialog(CommonDialog dialog)
    {
        Window? owner = Application.Current?.MainWindow;
        return owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
    }

    // 文本批量查找 / 替换

    /// <summary>
    /// 返回系统可用的编码列表（供"更改编码"下拉）。
    /// </summary>
    /// <returns>含编码名、显示名与代码页的 JSON 数组。</returns>
    public Task<string> GetEncodings()
    {
        var encodings = Encoding.GetEncodings()
            .Select(e => new { name = e.Name, displayName = e.DisplayName, codePage = e.CodePage })
            .ToList();

        return Task.FromResult(BridgeResult.OkJson(encodings));
    }

    /// <summary>
    /// 批量文本查找 / 替换 / 还原备份（**同步**一次调用完成，供无进度需求的场景 / e2e 用）。
    /// </summary>
    /// <param name="paramsJson">参数 JSON，见 <see cref="TextReplaceParams"/>。</param>
    /// <returns>匹配到的文件路径列表 + 统计 + 耗时。</returns>
    public Task<string> TextReplace(string paramsJson)
    {
        if (!TryParseParams(paramsJson, out TextReplaceParams? p, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidParams", error!));
        }

        // 耗时操作放后台线程，避免阻塞宿主对象调用方
        return Task.Run(() => ToResultJson(ExecuteCore(p!, CancellationToken.None, null)));
    }

    /// <summary>
    /// 启动批量替换（**异步**），进度经消息通道 <c>textreplace.progress</c> 回推，
    /// 完成经 <c>textreplace.done</c> 回推。返回任务 ID，可用 <see cref="TextReplaceCancel"/> 取消。
    /// </summary>
    /// <param name="paramsJson">参数 JSON，见 <see cref="TextReplaceParams"/>。</param>
    /// <returns>含 <c>taskId</c> 的 JSON；参数非法时返回失败回复。</returns>
    public Task<string> TextReplaceStart(string paramsJson)
    {
        if (!TryParseParams(paramsJson, out TextReplaceParams? p, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidParams", error!));
        }

        string taskId = Guid.NewGuid().ToString("N");
        CancellationTokenSource cts = new();
        _tasks[taskId] = cts;

        _ = Task.Run(() =>
        {
            TextReplaceOutcome outcome = ExecuteCore(p!, cts.Token, (progress, currentPath) =>
                _eventHub.Publish(HostMessageNames.TextReplaceProgress, new
                {
                    taskId,
                    progress,
                    currentPath,
                }));

            _eventHub.Publish(HostMessageNames.TextReplaceDone, new
            {
                taskId,
                files = outcome.Files,
                count = outcome.Count,
                elapsedMs = outcome.ElapsedMs,
                canceled = cts.Token.IsCancellationRequested,
            });

            _tasks.TryRemove(taskId, out _);
        });

        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 取消进行中的批量替换任务。
    /// </summary>
    /// <param name="taskId">启动时返回的任务 ID。</param>
    /// <returns>成功取消返回 <c>canceled=true</c>；ID 为空或任务不存在时返回失败回复。</returns>
    public Task<string> TextReplaceCancel(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.taskIdMissing"));
        }

        if (_tasks.TryGetValue(taskId, out CancellationTokenSource? cts))
        {
            cts.Cancel();
            return Task.FromResult(BridgeResult.OkJson(new { canceled = true }));
        }

        return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.taskNotFound"));
    }

    /// <summary>
    /// 解析并校验参数；失败时返回错误说明。
    /// </summary>
    /// <param name="paramsJson">前端传入的参数 JSON。</param>
    /// <param name="parsed">解析成功后的参数对象；失败时为 <c>null</c>。</param>
    /// <param name="failure">失败原因（解析失败或必填项缺失）；成功时为 <c>null</c>。</param>
    /// <returns>参数完整可用返回 <c>true</c>。</returns>
    private static bool TryParseParams(string paramsJson, out TextReplaceParams? parsed, out FileFailure? failure)
    {
        parsed = null;
        failure = null;

        try
        {
            parsed = BridgeJson.Deserialize<TextReplaceParams>(paramsJson);
        }
        catch (System.Text.Json.JsonException ex)
        {
            failure = new FileFailure(
                "pages.host.detail.paramParseFailed",
                new Dictionary<string, string> { ["detail"] = ex.Message },
                ex.Message);
            return false;
        }

        if (parsed is null)
        {
            failure = new FileFailure("pages.host.detail.paramEmpty");
            return false;
        }

        string folder = parsed.FolderPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(folder))
        {
            failure = new FileFailure("pages.textReplace.errors.folderRequired");
            return false;
        }
        if (!Directory.Exists(folder))
        {
            failure = new FileFailure(
                "pages.textReplace.errors.folderNotExist",
                new Dictionary<string, string> { ["path"] = folder });
            return false;
        }
        if (!string.Equals(parsed.Mode, "restore", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(parsed.BeforeText))
        {
            failure = new FileFailure("pages.textReplace.errors.textRequired");
            return false;
        }

        return true;
    }

    /// <summary>
    /// 把执行结果转换为前端约定的 JSON 结构。
    /// </summary>
    /// <param name="outcome">批量替换的执行结果。</param>
    /// <returns>含命中文件列表、个数与耗时的 JSON。</returns>
    private static string ToResultJson(TextReplaceOutcome outcome) =>
        BridgeResult.OkJson(new
        {
            files = outcome.Files,
            count = outcome.Count,
            elapsedMs = outcome.ElapsedMs,
        });

    /// <summary>
    /// 文本批量查找/替换的单次执行结果（命中文件列表、命中个数与耗时毫秒）。
    /// </summary>
    /// <summary>
    /// 批量替换的一次执行结果（同步返回与异步回推共用）。
    /// </summary>
    /// <param name="Files">命中查找文本的文件绝对路径列表。</param>
    /// <param name="Count">命中文件个数。</param>
    /// <param name="ElapsedMs">扫描与替换的总耗时（毫秒）。</param>
    /// <returns>经 <see cref="ToResultJson"/> 转成前端 JSON 的结果对象。</returns>
    private sealed record TextReplaceOutcome(List<string> Files, int Count, long ElapsedMs);

    /// <summary>
    /// 文本批量查找 / 替换的搜索部分（支持 <c>$n</c> 反向引用等规则）。
    /// </summary>
    /// <param name="p">已校验的替换参数。</param>
    /// <param name="token">取消令牌，触发后停止遍历剩余目录。</param>
    /// <param name="onProgress">进度回调（百分比 0–100、当前目录）；为 <c>null</c> 时不回报。</param>
    /// <returns>命中文件列表、命中个数与耗时（毫秒）。</returns>
    private static TextReplaceOutcome ExecuteCore(
        TextReplaceParams p,
        CancellationToken token,
        Action<int, string>? onProgress)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        List<string> resultFiles = new();

        string[] fileTypes = (p.FileTypes ?? string.Empty)
            .Split(new[] { '/', '|', '-', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        bool allFiles = fileTypes.Contains("*.*", StringComparer.OrdinalIgnoreCase);
        RegexOptions regexOptions = GetRegexOptions(p);

        List<string> folders = new();
        CollectFolders(p.FolderPath!, folders, p.ChildCheck);

        int total = folders.Count;
        int processed = 0;

        foreach (string folder in folders)
        {
            if (token.IsCancellationRequested)
            {
                break;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(folder);
            }
            catch
            {
                processed++;
                continue; // 无权限访问的目录直接跳过
            }

            foreach (string file in files)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    FileInfo fi = new(file);

                    // 大于 1M 跳过
                    if (fi.Length / (1024 * 1024) > 1)
                    {
                        continue;
                    }

                    // 二进制扩展名跳过
                    if (Regex.IsMatch(fi.Extension,
                            "\\.(wmv|rm|rmvb|avi|dat|mkv|flv|vob|zip|rar|mov|m4v|3gp|mp4|iso|mdf|ldf|dll|exe)",
                            RegexOptions.IgnoreCase))
                    {
                        continue;
                    }

                    if (!allFiles)
                    {
                        string ext = fi.Extension;
                        if (ext.Length == 0)
                        {
                            continue;
                        }
                        if (!fileTypes.Contains(ext.Substring(1).ToLowerInvariant(), StringComparer.Ordinal))
                        {
                            continue;
                        }
                    }

                    // 还原备份模式：把 .bak 移回原文件
                    if (string.Equals(p.Mode, "restore", StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(file + ".bak"))
                        {
                            File.Move(file + ".bak", file, true);
                        }
                        continue;
                    }

                    // 读文件（自动识别 BOM，无 BOM 按默认）
                    string content;
                    Encoding encoding;
                    using (StreamReader reader = new(file, detectEncodingFromByteOrderMarks: true))
                    {
                        content = reader.ReadToEnd();
                        encoding = reader.CurrentEncoding;
                    }

                    bool matched = p.RegularCheck
                        ? Regex.IsMatch(content, p.BeforeText!, regexOptions)
                        : content.Contains(p.BeforeText!, StringComparison.Ordinal);

                    if (!matched)
                    {
                        continue;
                    }

                    resultFiles.Add(file);

                    if (!string.Equals(p.Mode, "replace", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (p.BeforeBackup)
                    {
                        fi.CopyTo(file + ".bak", true);
                    }

                    if (!string.IsNullOrEmpty(p.BeforeText) && !string.IsNullOrEmpty(p.AfterText))
                    {
                        content = p.RegularCheck
                            ? RegexReplaceAll(content, p.BeforeText!, p.AfterText!, regexOptions)
                            : content.Replace(p.BeforeText!, p.AfterText!);
                    }

                    if (!string.IsNullOrEmpty(p.Coding))
                    {
                        try
                        {
                            encoding = Encoding.GetEncoding(p.Coding);
                        }
                        catch (ArgumentException)
                        {
                            // 无效编码名回退到检测到的编码
                        }
                    }

                    using (StreamWriter writer = new(file, false, encoding))
                    {
                        writer.Write(content);
                    }
                }
                catch (UnauthorizedAccessException)
                {
                }
                catch (IOException)
                {
                }
            }

            processed++;
            if (onProgress is not null)
            {
                int progress = total == 0 ? 100 : processed * 100 / total;
                onProgress(progress, folder);
            }
        }

        stopwatch.Stop();

        return new TextReplaceOutcome(resultFiles, resultFiles.Count, stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// 递归收集所有子目录。
    /// </summary>
    /// <param name="path">起始目录，会先加入结果列表。</param>
    /// <param name="folderList">接收目录路径的列表（原地追加）。</param>
    /// <param name="includeSub">是否继续递归子目录。</param>
    private static void CollectFolders(string path, List<string> folderList, bool includeSub)
    {
        folderList.Add(path);
        if (!includeSub)
        {
            return;
        }

        string[] subDirectories;
        try
        {
            subDirectories = Directory.GetDirectories(path);
        }
        catch
        {
            return;
        }

        foreach (string sub in subDirectories)
        {
            CollectFolders(sub, folderList, includeSub);
        }
    }

    /// <summary>
    /// 读取注册表选项。
    /// </summary>
    /// <param name="p">替换参数，提供编译 / 忽略大小写 / 多行等开关。</param>
    /// <returns>与开关组合对应的 <see cref="RegexOptions"/>。</returns>
    private static RegexOptions GetRegexOptions(TextReplaceParams p)
    {
        RegexOptions ret = RegexOptions.None;
        if (p.Compiled) ret |= RegexOptions.Compiled;
        if (p.IgnoreCase) ret |= RegexOptions.IgnoreCase;
        if (p.Multiline) ret |= RegexOptions.Multiline;
        if (p.Singleline) ret |= RegexOptions.Singleline;
        if (p.ExplicitCapture) ret |= RegexOptions.ExplicitCapture;
        return ret;
    }

    /// <summary>
    /// 正则替换（支持 <c>$n</c> 反向引用，逐个匹配替换）。
    /// </summary>
    /// <param name="text">原文。</param>
    /// <param name="pattern">匹配模式。</param>
    /// <param name="replacement">替换文本，可用 <c>$n</c> 引用捕获组。</param>
    /// <param name="options">正则选项。</param>
    /// <returns>替换后的文本。</returns>
    private static string RegexReplaceAll(string text, string pattern, string replacement, RegexOptions options)
    {
        foreach (Match match in Regex.Matches(text, pattern, options))
        {
            string replaceString = new(replacement);
            foreach (Match item in Regex.Matches(replacement, "\\$(\\d+)"))
            {
                int groupIndex = int.Parse(item.Groups[1].Value);
                replaceString = replaceString.Replace(item.Value, match.Groups[groupIndex].Value);
            }
            text = text.Replace(match.Value, replaceString);
        }
        return text;
    }

    // 证书解析（X509Certificate2 + ASN.1 扩展解析在 C# 侧）

    /// <summary>
    /// 解码证书字符串（Base64 / PEM / PFX），返回证书详情。
    /// 证书解码（X509Certificate2 + ASN.1 扩展解析在 C# 侧）。
    /// </summary>
    /// <param name="data">证书原文（Base64 / PEM / PFX）；空白时直接返回空结果。</param>
    /// <param name="password">PFX 密码，非 PFX 可传空串。</param>
    /// <returns>含 <c>ok</c>、解码文本与提示词条键的 JSON。</returns>
    public Task<string> DecodeCertificate(string data, string password)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return Task.FromResult(BridgeResult.OkJson(new { decoded = "" }));
        }

        bool ok = TryDecodeCertificate(data, password, out string? decoded, out string? messageKey);
        return Task.FromResult(BridgeResult.OkJson(new { ok, decoded = decoded ?? "", messageKey }));
    }

    /// <summary>
    /// 读取证书文件并解码（返回原始字符串 + 详情）。
    /// </summary>
    /// <param name="path">证书文件绝对路径。</param>
    /// <returns>含原始证书文本、解码结果与提示词条键的 JSON；文件不存在或读取失败时返回失败回复。</returns>
    public Task<string> ParseCertificateFile(string path)
    {
        if (!TryNormalizePath(path, out string full, out FileFailure? error))
        {
            return Task.FromResult(FailWith("InvalidPath", error!));
        }
        if (!File.Exists(full))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.fileNotExist", new { path = full }));
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(full);
            string raw = GetRawCertificateString(bytes);
            TryDecodeCertificate(raw, string.Empty, out string? decoded, out string? messageKey);
            return Task.FromResult(BridgeResult.OkJson(new { raw, decoded = decoded ?? "", messageKey }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(BridgeResult.FailJson("ReadFailed", ex.Message, "pages.host.detail.readFailed", new { detail = ex.Message }));
        }
    }

    private const string BeginCertificate = "BEGIN CERTIFICATE";
    private const string BeginCertificateRequest = "BEGIN CERTIFICATE REQUEST";
    private const int ErrorInvalidPasswordHResult = unchecked((int)0x80070056);

    /// <summary>
    /// 导出证书的原始文本（Base64 / PEM 形态）。
    /// </summary>
    /// <param name="data">证书文件字节。</param>
    /// <returns>本身是 PEM 文本时原样返回，否则返回整段字节的 Base64。</returns>
    private static string GetRawCertificateString(byte[] data)
    {
        string value = Encoding.UTF8.GetString(data);
        if (value.Contains(BeginCertificate, StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }
        return Convert.ToBase64String(data);
    }

    /// <summary>
    /// 解码证书。
    /// </summary>
    /// <param name="input">证书原文（Base64 / PEM / PFX）。</param>
    /// <param name="password">PFX 密码。</param>
    /// <param name="decoded">解码后的证书文本；失败或提示态为 <see langword="null"/>。</param>
    /// <param name="messageKey">提示词条键（不支持 CSR / 密码错误）；界面文案由前端渲染。</param>
    /// <returns>证书可解析（含提示态）返回 <c>true</c>，格式非法返回 <c>false</c>。</returns>
    private static bool TryDecodeCertificate(string input, string? password, out string? decoded, out string? messageKey)
    {
        decoded = null;
        messageKey = null;
        string publicCert = input;
        if (publicCert.Contains('-'))
        {
            string[] splitCert = input.Split('-', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < splitCert.Length; i++)
            {
                if (string.Equals(splitCert[i], BeginCertificate, StringComparison.OrdinalIgnoreCase))
                {
                    publicCert = splitCert[i + 1];
                    break;
                }
                else if (string.Equals(splitCert[i], BeginCertificateRequest, StringComparison.OrdinalIgnoreCase))
                {
                    messageKey = "pages.certificate.errors.csrUnsupported";
                    return true;
                }
            }
        }

        X509Certificate2 certificate;
        try
        {
            certificate = new X509Certificate2(Convert.FromBase64String(publicCert), password);
            decoded = certificate.ToString();
        }
        catch (CryptographicException wce)
        {
            if (wce.HResult == ErrorInvalidPasswordHResult)
            {
                messageKey = "pages.certificate.errors.invalidPassword";
                return true;
            }
            return false;
        }
        catch (Exception)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(decoded) && certificate.Extensions.OfType<X509Extension>().Any())
        {
            decoded = string.Join(Environment.NewLine, decoded, DecodeExtensions(certificate));
        }

        return true;
    }

    /// <summary>
    /// 格式化 ASN.1 扩展。
    /// </summary>
    /// <param name="certificate">已解析的证书。</param>
    /// <returns>逐条扩展的多行文本；解析异常时返回空串。</returns>
    private static string DecodeExtensions(X509Certificate2 certificate)
    {
        try
        {
            StringBuilder extensionData = new();
            foreach (X509Extension x509Extension in certificate.Extensions)
            {
                AsnEncodedData asnEncodedData = new(x509Extension.Oid, x509Extension.RawData);
                extensionData.AppendLine($"[{x509Extension.Oid?.FriendlyName}]");
                foreach (string dataLine in asnEncodedData.Format(multiLine: true).Split(Environment.NewLine))
                {
                    extensionData.AppendLine($"  {dataLine}");
                }
            }
            return extensionData.ToString().Trim();
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Failed to parse X.509 extensions from certificate.");
        }
        return string.Empty;
    }

    // 目录哈希清单（文件校验批量生成）

    /// <summary>
    /// 枚举目录并计算每个文件的哈希，返回清单 JSON。
    /// </summary>
    /// <remarks>
    /// <b>为什么放宿主</b>：网页拿不到完整目录树（只能逐个 input file），
    /// 大文件流式哈希也必须走原生 IO；Task.Run 后台执行，不阻塞宿主 UI。
    /// 文件数上限 20000 防误扫系统盘全库；单文件失败只记 error 不中断整体。
    /// </remarks>
    /// <param name="paramsJson">{ path, recursive, algorithms:["MD5","SHA1","SHA256"], pattern?, maxBytes? }</param>
    /// <returns>含目录、文件清单（路径 / 大小 / 各算法哈希）、跳过项与耗时的 JSON；参数非法、目录不存在或文件超 20000 个时返回失败回复。</returns>
    public Task<string> HashDirectory(string paramsJson)
    {
        if (string.IsNullOrWhiteSpace(paramsJson))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        string path;
        bool recursive;
        string[] algorithms;
        string? pattern;
        long maxBytes;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(paramsJson);
            System.Text.Json.JsonElement root = doc.RootElement;
            path = root.TryGetProperty("path", out System.Text.Json.JsonElement p) ? p.GetString() ?? "" : "";
            recursive = root.TryGetProperty("recursive", out System.Text.Json.JsonElement r) && r.GetBoolean();
            algorithms = root.TryGetProperty("algorithms", out System.Text.Json.JsonElement a) && a.ValueKind == System.Text.Json.JsonValueKind.Array
                ? a.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray()
                : new[] { "SHA256" };
            pattern = root.TryGetProperty("pattern", out System.Text.Json.JsonElement pat) && pat.ValueKind == System.Text.Json.JsonValueKind.String ? pat.GetString() : null;
            maxBytes = root.TryGetProperty("maxBytes", out System.Text.Json.JsonElement mb) && mb.TryGetInt64(out long v) ? v : 512L * 1024 * 1024 * 1024;
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramParseFailed", new { detail = ex.Message }));
        }

        if (path.Length == 0 || !Directory.Exists(path))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.directoryNotExist", new { path }));
        }
        if (algorithms.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.hashAlgorithmRequired"));
        }

        string dir = Path.GetFullPath(path);
        return Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            var files = new List<string>();
            try
            {
                var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                var enumerator = pattern is { Length: > 0 }
                    ? Directory.EnumerateFiles(dir, pattern, option)
                    : Directory.EnumerateFiles(dir, "*", option);
                foreach (string f in enumerator)
                {
                    files.Add(f);
                    if (files.Count >= 20000)
                    {
                        return BridgeResult.FailJson("TooManyFiles", string.Empty, "pages.host.errors.TooManyFiles");
                    }
                }
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJson("ScanFailed", string.Empty, "pages.host.detail.scanFailed", new { detail = ex.Message });
            }

            var rows = new List<object>(files.Count);
            long totalBytes = 0;
            // 🔴 跳过 / 失败原因只回词条键与参数，文案由前端 pages.hashList.errors.* 渲染
            var errors = new List<object>();
            foreach (string f in files)
            {
                FileInfo fi;
                try
                {
                    fi = new FileInfo(f);
                }
                catch
                {
                    continue;
                }
                if (fi.Length > maxBytes)
                {
                    errors.Add(new
                    {
                        path = f,
                        messageKey = "pages.hashList.errors.fileTooLarge",
                        messageParams = new Dictionary<string, string>
                        {
                            ["path"] = f,
                            ["maxBytes"] = maxBytes.ToString(),
                        },
                    });
                    continue;
                }
                var hashes = new Dictionary<string, string>();
                try
                {
                    await using FileStream fs = new(f, FileMode.Open, FileAccess.Read, FileShare.Read,
                        1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    foreach (string alg in algorithms)
                    {
                        fs.Seek(0, SeekOrigin.Begin);
                        HashAlgorithm? h = alg.ToUpperInvariant() switch
                        {
                            "MD5" => MD5.Create(),
                            "SHA1" or "SHA-1" => SHA1.Create(),
                            "SHA256" or "SHA-256" => SHA256.Create(),
                            "SHA512" or "SHA-512" => SHA512.Create(),
                            _ => null,
                        };
                        if (h is null)
                        {
                            continue;
                        }
                        using (h)
                        {
                            byte[] hash = await h.ComputeHashAsync(fs);
                            hashes[alg.ToUpperInvariant()] = Convert.ToHexString(hash);
                        }
                    }
                    totalBytes += fi.Length;
                    rows.Add(new
                    {
                        path = f,
                        name = fi.Name,
                        size = fi.Length,
                        hashes,
                    });
                }
                catch (Exception ex)
                {
                    errors.Add(new
                    {
                        path = f,
                        messageKey = "pages.hashList.errors.fileFailed",
                        messageParams = new Dictionary<string, string>
                        {
                            ["path"] = f,
                            ["detail"] = ex.Message,
                        },
                    });
                }
            }

            return BridgeResult.OkJson(new
            {
                directory = dir,
                recursive,
                fileCount = rows.Count,
                totalBytes,
                elapsedMs = sw.ElapsedMilliseconds,
                files = rows,
                errors,
            });
        });
    }
}

/// <summary>
/// 目录项 / 文件信息（前端可见）。
/// </summary>
internal sealed class FileEntryDto
{
    /// <summary>
    /// 文件或目录名（不含路径）。
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 完整绝对路径。
    /// </summary>
    public string FullPath { get; init; } = "";

    /// <summary>
    /// 是否为目录。
    /// </summary>
    public bool IsDirectory { get; init; }

    /// <summary>
    /// 文件字节数；目录恒为 0。
    /// </summary>
    public long Size { get; init; }

    /// <summary>
    /// 最后修改时间，格式 <c>yyyy-MM-dd HH:mm:ss</c>。
    /// </summary>
    public string LastWriteTime { get; init; } = "";

    /// <summary>
    /// 扩展名（含点）；目录为空串。
    /// </summary>
    public string Extension { get; init; } = "";
}

/// <summary>
/// 文件对话框选项（前端传入的 JSON）。
/// </summary>
internal sealed class FileDialogOptions
{
    /// <summary>
    /// 对话框标题；为空时用系统默认标题。
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// 文件类型过滤串（Win32 格式，如 <c>文本|*.txt</c>）；为空表示不过滤。
    /// </summary>
    public string? Filter { get; init; }

    /// <summary>
    /// 是否允许选择多个文件。
    /// </summary>
    public bool Multiselect { get; init; }

    /// <summary>
    /// 初始目录；为空或不存在时用系统默认位置。
    /// </summary>
    public string? InitialDirectory { get; init; }

    /// <summary>
    /// 「另存为」对话框的默认文件名。
    /// </summary>
    public string? FileName { get; init; }
}

/// <summary>
/// 文本批量查找/替换参数（前端传入的 JSON）。
/// </summary>
internal sealed class TextReplaceParams
{
    /// <summary>
    /// 要扫描的根目录绝对路径；必填。
    /// </summary>
    public string? FolderPath { get; init; }

    /// <summary>
    /// 是否递归处理子目录。
    /// </summary>
    public bool ChildCheck { get; init; }

    /// <summary>
    /// 参与匹配的扩展名列表，用 <c>/</c> <c>|</c> <c>-</c> 空格或逗号分隔；<c>*.*</c> 表示全部。
    /// </summary>
    public string? FileTypes { get; init; }

    /// <summary>
    /// 查找 / 替换的原文；正则模式下为正则表达式。
    /// </summary>
    public string? BeforeText { get; init; }

    /// <summary>
    /// 替换后的文本；为空时只查找不替换。
    /// </summary>
    public string? AfterText { get; init; }

    /// <summary>
    /// 是否把原文当作正则表达式。
    /// </summary>
    public bool RegularCheck { get; init; }

    /// <summary>
    /// 正则是否忽略大小写。
    /// </summary>
    public bool IgnoreCase { get; init; }

    /// <summary>
    /// 正则是否启用单行模式（<c>.</c> 匹配换行）。
    /// </summary>
    public bool Singleline { get; init; }

    /// <summary>
    /// 正则是否启用多行模式（<c>^</c> <c>$</c> 匹配行首行尾）。
    /// </summary>
    public bool Multiline { get; init; }

    /// <summary>
    /// 是否预编译正则（大批量替换时可提速）。
    /// </summary>
    public bool Compiled { get; init; }

    /// <summary>
    /// 正则是否只捕获显式命名的分组。
    /// </summary>
    public bool ExplicitCapture { get; init; }

    /// <summary>
    /// 写入时使用的编码名（如 <c>utf-8</c>）；为空则沿用检测到的编码。
    /// </summary>
    public string? Coding { get; init; }

    /// <summary>
    /// 替换前是否把原文件备份为 <c>.bak</c>。
    /// </summary>
    public bool BeforeBackup { get; init; }

    /// <summary>
    /// search / replace / restore。
    /// </summary>
    public string? Mode { get; init; }
}

