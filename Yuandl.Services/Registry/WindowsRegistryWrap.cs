// 【模块】Yuandl.Services/Registry/WindowsRegistryWrap.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Yuandl.Services.RegistryWrap;

/// <summary>
/// 注册表根键类型枚举。
/// </summary>
public enum RegistryTypeEnum
{
    /// <summary>
    /// HKEY_CURRENT_USER
    /// </summary>
    CurrentUser,

    /// <summary>
    /// HKEY_LOCAL_MACHINE
    /// </summary>
    LocalMachine,

    /// <summary>
    /// HKEY_CLASSES_ROOT
    /// </summary>
    ClassesRoot,

    /// <summary>
    /// HKEY_USERS
    /// </summary>
    Users,
}

/// <summary>
/// 注册表键接口，定义了对注册表键的基本操作方法。
/// </summary>
/// <remarks>
/// 把 <c>RegistryKey</c> 抽象出来以便替换实现（测试/模拟）；
/// 清理与优化服务大量依赖它，故保留该抽象。
/// </remarks>
[SupportedOSPlatform("windows")]
public interface IRegistryKey : IDisposable
{
    /// <summary>
    /// 获取注册表键的名称
    /// </summary>
    string Name { get; }

    /// <summary>
    /// 获取子键的数量
    /// </summary>
    int SubKeyCount { get; }

    /// <summary>
    /// 获取值的数量
    /// </summary>
    int ValueCount { get; }

    /// <summary>
    /// 获取注册表键的安全句柄
    /// </summary>
    SafeRegistryHandle Handle { get; }

    /// <summary>
    /// 获取所有子键名称的数组
    /// </summary>
    /// <returns>直接子键名称；无权访问时返回空数组。</returns>
    string[] GetSubKeyNames();

    /// <summary>
    /// 以只读方式打开指定的子键
    /// </summary>
    /// <param name="name">子键相对路径。</param>
    /// <returns>子键句柄；不存在或无权限时返回 <c>null</c>。</returns>
    IRegistryKey? OpenSubKey(string name);

    /// <summary>
    /// 打开指定的子键，可指定是否可写
    /// </summary>
    /// <param name="name">子键相对路径。</param>
    /// <param name="writable"><c>true</c> 以可写方式打开；<c>false</c> 只读。</param>
    /// <returns>子键句柄；不存在或无权限时返回 <c>null</c>。</returns>
    IRegistryKey? OpenSubKey(string name, bool writable);

    /// <summary>
    /// 创建新的子键
    /// </summary>
    /// <param name="subkey">子键相对路径，已存在则直接打开。</param>
    /// <returns>可写的子键句柄；创建失败返回 <c>null</c>。</returns>
    IRegistryKey? CreateSubKey(string subkey);

    /// <summary>
    /// 创建新的子键，可指定是否可写
    /// </summary>
    /// <param name="subkey">子键相对路径，已存在则直接打开。</param>
    /// <param name="writable"><c>true</c> 以可写方式打开；<c>false</c> 只读。</param>
    /// <returns>子键句柄；创建失败返回 <c>null</c>。</returns>
    IRegistryKey? CreateSubKey(string subkey, bool writable);

    /// <summary>
    /// 获取所有值名称的数组
    /// </summary>
    /// <returns>值名称；无权访问时返回空数组。</returns>
    string[] GetValueNames();

    /// <summary>
    /// 获取指定名称的字符串值
    /// </summary>
    /// <param name="name">值名称。</param>
    /// <returns>字符串值；不存在或类型不符时返回空串。</returns>
    string GetStringValue(string name);

    /// <summary>
    /// 获取指定名称的值
    /// </summary>
    /// <param name="name">值名称。</param>
    /// <returns>原始值对象；不存在时返回 <c>null</c>。</returns>
    object? GetValue(string name);

    /// <summary>
    /// 获取指定名称的值，如果不存在则返回默认值
    /// </summary>
    /// <param name="name">值名称。</param>
    /// <param name="defaultValue">值不存在时的回退值。</param>
    /// <returns>注册表中的值；不存在时返回 <paramref name="defaultValue"/>。</returns>
    object GetValue(string name, object defaultValue);

    /// <summary>
    /// 获取指定名称的值
    /// </summary>
    /// <param name="name">值名称。</param>
    /// <param name="defaultValue">值不存在或类型转换失败时的回退值。</param>
    /// <returns>按 <typeparamref name="T"/> 转换后的值；失败时返回默认值。</returns>
    T GetValue<T>(string name, object defaultValue);

    /// <summary>
    /// 按路径与键名读取注册表值
    /// </summary>
    /// <param name="registryPath">相对当前根键的子键路径。</param>
    /// <param name="keyName">值名称。</param>
    /// <param name="isCreate">子键不存在时是否创建（创建时 <paramref name="defaultValue"/> 不能为空）。</param>
    /// <param name="defaultValue">读取失败时的回退值。</param>
    /// <returns>按 <typeparamref name="T"/> 转换后的值；失败时返回默认值。</returns>
    T GetValue<T>(string registryPath, string keyName, bool isCreate = false, object? defaultValue = null);

    /// <summary>
    /// 设置指定名称的值，并指定值类型
    /// </summary>
    /// <param name="name">值名称。</param>
    /// <param name="value">要写入的值。</param>
    /// <param name="valueKind">注册表值类型（DWord / String / Binary 等）。</param>
    void SetValue(string name, object value, RegistryValueKind valueKind);

    /// <summary>
    /// 设置指定名称的值
    /// </summary>
    /// <param name="name">值名称。</param>
    /// <param name="value">要写入的值，值类型由注册表按运行时类型推断。</param>
    void SetValue(string name, object value);

    /// <summary>
    /// 按路径与键名写入注册表值
    /// </summary>
    /// <param name="keyPath">相对当前根键的子键路径，不存在时自动创建。</param>
    /// <param name="keyName">值名称；<c>null</c> 时只创建子键、不写值。</param>
    /// <param name="defaultValue">要写入的值，按运行时类型选择注册表值类型。</param>
    /// <returns><c>true</c> 写入成功；无权限等异常被吞掉并返回 <c>false</c>。</returns>
    bool SetValue(string keyPath, string? keyName = null, object? defaultValue = null);

    /// <summary>
    /// 删除指定名称的值
    /// </summary>
    /// <param name="name">值名称。</param>
    /// <param name="throwOnMissingValue">值不存在时是否抛异常；<c>false</c> 静默忽略。</param>
    void DeleteValue(string name, bool throwOnMissingValue = false);

    /// <summary>
    /// 按路径删除注册表值或子键
    /// </summary>
    /// <param name="keyPath">相对当前根键的子键路径。</param>
    /// <param name="valueName">值名称；为空时递归删除整个子键（含其下所有值）。</param>
    /// <returns><c>true</c> 删除成功；失败（无权限等）返回 <c>false</c>。</returns>
    bool DeleteValue(string keyPath, string? valueName = null);

    /// <summary>
    /// 删除指定的子键
    /// </summary>
    /// <param name="subkey">子键相对路径；该键仍有子键时删除会失败并被忽略。</param>
    void DeleteSubKey(string subkey);

    /// <summary>
    /// 删除指定的子键树（包括所有子项和数据）
    /// </summary>
    /// <param name="subkey">子键相对路径。</param>
    /// <param name="throwOnMissingSubKey">子键不存在时是否抛异常。</param>
    void DeleteSubKeyTree(string subkey, bool throwOnMissingSubKey);
}

/// <summary>
/// 注册表根键的默认实现（包装 <see cref="RegistryKey"/>）。
/// </summary>
/// <remarks>
/// 包装 <see cref="RegistryKey"/> 的根键默认实现。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryKey : IRegistryKey, IDisposable
{
    /// <summary>
    /// HKEY_LOCAL_MACHINE 根键
    /// </summary>
    public static readonly IRegistryKey WindowsLocalMachine = new WindowsRegistryKey(Registry.LocalMachine);

    /// <summary>
    /// HKEY_CURRENT_USER 根键
    /// </summary>
    public static readonly IRegistryKey WindowsCurrentUser = new WindowsRegistryKey(Registry.CurrentUser);

    /// <summary>
    /// HKEY_CLASSES_ROOT 根键
    /// </summary>
    public static readonly IRegistryKey WindowsClassesRoot = new WindowsRegistryKey(Registry.ClassesRoot);

    /// <summary>
    /// HKEY_USERS 根键
    /// </summary>
    public static readonly IRegistryKey WindowsUsers = new WindowsRegistryKey(Registry.Users);

    private bool _disposedValue;
    private readonly RegistryKey _registryKey;

    /// <summary>
    /// 用给定的 <see cref="RegistryKey"/> 初始化实例。
    /// </summary>
    /// <param name="registryKey">要包装的注册表键，不能为 <c>null</c>。</param>
    public WindowsRegistryKey(RegistryKey registryKey)
    {
        _registryKey = registryKey ?? throw new ArgumentNullException(nameof(registryKey));
    }

    /// <inheritdoc />
    public string Name => _registryKey.Name;

    /// <inheritdoc />
    public int SubKeyCount => _registryKey.SubKeyCount;

    /// <inheritdoc />
    public int ValueCount => _registryKey.ValueCount;

    /// <inheritdoc />
    public SafeRegistryHandle Handle => _registryKey.Handle;

    /// <inheritdoc />
    public IRegistryKey? OpenSubKey(string name)
    {
        try
        {
            RegistryKey? registryKey = _registryKey.OpenSubKey(name);
            return registryKey != null ? new WindowsRegistryKey(registryKey) : null;
        }
        catch (SecurityException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public IRegistryKey? OpenSubKey(string name, bool writable)
    {
        try
        {
            RegistryKey? registryKey = _registryKey.OpenSubKey(name, writable);
            return registryKey != null ? new WindowsRegistryKey(registryKey) : null;
        }
        catch (SecurityException)
        {
        }
        catch (ArgumentException)
        {
        }
        catch (Exception)
        {
        }
        return null;
    }

    /// <inheritdoc />
    public IRegistryKey? CreateSubKey(string subkey)
    {
        RegistryKey? registryKey = _registryKey.CreateSubKey(subkey);
        return registryKey == null ? null : new WindowsRegistryKey(registryKey);
    }

    /// <inheritdoc />
    public IRegistryKey? CreateSubKey(string subkey, bool writable)
    {
        RegistryKey? registryKey = _registryKey.CreateSubKey(subkey, writable);
        return registryKey == null ? null : new WindowsRegistryKey(registryKey);
    }

    /// <inheritdoc />
    public string[] GetSubKeyNames()
    {
        try
        {
            return _registryKey.GetSubKeyNames();
        }
        catch
        {
            // 权限不足或键已失效时返回空数组
            return Array.Empty<string>();
        }
    }

    /// <inheritdoc />
    public string[] GetValueNames()
    {
        try
        {
            return _registryKey.GetValueNames();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <inheritdoc />
    public T GetValue<T>(string name, object defaultValue)
    {
        object? value = _registryKey.GetValue(name);
        if (value == null)
        {
            return GetDefaultValue<T>(defaultValue);
        }

        try
        {
            return (T)Convert.ChangeType(value, typeof(T))!;
        }
        catch (Exception)
        {
            return GetDefaultValue<T>(defaultValue);
        }
    }

    /// <inheritdoc />
    public object? GetValue(string name) => _registryKey.GetValue(name);

    /// <inheritdoc />
    public string GetStringValue(string name)
    {
        object? value = _registryKey.GetValue(name);
        return value is string strValue ? strValue : string.Empty;
    }

    /// <inheritdoc />
    public object GetValue(string name, object defaultValue) => _registryKey.GetValue(name, defaultValue);

    /// <inheritdoc />
    public T GetValue<T>(string registryPath, string keyName, bool isCreate = false, object? defaultValue = null)
    {
        if (isCreate && defaultValue == null)
        {
            throw new ArgumentNullException(nameof(defaultValue), "当创建键时默认值不能为null");
        }

        RegistryKey? key = null;
        try
        {
            key = _registryKey.OpenSubKey(registryPath, !isCreate);

            if (key == null && isCreate)
            {
                key = _registryKey.CreateSubKey(registryPath);
                key?.SetValue(keyName, defaultValue!);
            }

            if (key != null && !string.IsNullOrEmpty(keyName))
            {
                object? value = key.GetValue(keyName, defaultValue);
                if (value != null)
                {
                    try
                    {
                        return (T)Convert.ChangeType(value, typeof(T))!;
                    }
                    catch (InvalidCastException)
                    {
                        return GetDefaultValue<T>(defaultValue);
                    }
                }
            }
        }
        finally
        {
            key?.Close();
        }

        return GetDefaultValue<T>(defaultValue);
    }

    /// <inheritdoc />
    public bool SetValue(string keyPath, string? keyName = null, object? defaultValue = null)
    {
        try
        {
            using (RegistryKey key = _registryKey.CreateSubKey(keyPath))
            {
                if (keyName != null)
                {
                    switch (defaultValue)
                    {
                        case int intValue:
                            key.SetValue(keyName, intValue, RegistryValueKind.DWord);
                            break;
                        case byte[] byteArrayValue:
                            key.SetValue(keyName, byteArrayValue, RegistryValueKind.Binary);
                            break;
                        case string str:
                            key.SetValue(keyName, str, RegistryValueKind.String);
                            break;
                        case long longValue:
                            key.SetValue(keyName, longValue, RegistryValueKind.QWord);
                            break;
                        case float floatValue:
                            key.SetValue(keyName, floatValue.ToString(), RegistryValueKind.String);
                            break;
                        case double doubleValue:
                            key.SetValue(keyName, doubleValue.ToString(), RegistryValueKind.String);
                            break;
                        case not null:
                            key.SetValue(keyName, defaultValue);
                            break;
                    }
                }
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void SetValue(string name, object value, RegistryValueKind valueKind)
        => _registryKey.SetValue(name, value, valueKind);

    /// <inheritdoc />
    public void SetValue(string name, object value) => _registryKey.SetValue(name, value);

    /// <inheritdoc />
    public void DeleteValue(string name, bool throwOnMissingValue = false)
    {
        try
        {
            _registryKey.DeleteValue(name, throwOnMissingValue);
        }
        catch
        {
            // 权限不足时忽略
        }
    }

    /// <inheritdoc />
    public void DeleteSubKey(string subkey)
    {
        try
        {
            _registryKey.DeleteSubKey(subkey);
        }
        catch
        {
        }
    }

    /// <inheritdoc />
    public void DeleteSubKeyTree(string subkey, bool throwOnMissingSubKey)
    {
        try
        {
            _registryKey.DeleteSubKeyTree(subkey, throwOnMissingSubKey);
        }
        catch
        {
        }
    }

    /// <inheritdoc />
    public bool DeleteValue(string keyPath, string? valueName = null)
    {
        try
        {
            if (!string.IsNullOrEmpty(valueName))
            {
                using RegistryKey? key = _registryKey.OpenSubKey(keyPath, true);
                key?.DeleteValue(valueName, false);
            }
            else
            {
                // 🔴 必须用 **DeleteSubKeyTree**（递归），不能用 DeleteSubKey：
                //    DeleteSubKey(path, false) 在**该键还有子键时会直接抛 InvalidOperationException**
                //    （Win32 RegDeleteKey 对含子键的键默认拒绝，除非传 REG_OPTION_... 递归标志）。
                //    而本方法的契约是"删除整个子键（含其下所有值与子键）"（见 IRegistryKey 注释），
                //    调用方（如关闭「恢复经典右键菜单」删 {86ca1aa0-…}\InprocServer32 的**父键**）
                //    面对的正是"有子键的键" —— 用 DeleteSubKey 会静默失败（异常被下面的 catch 吞掉），
                //    表现为"关掉了但注册表没变、下次打开还是勾选状态"。
                //    DeleteSubKeyTree 的语义才是"删掉这棵子树"。
                _registryKey.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 按目标类型转换默认值；转换失败返回类型默认值。
    /// </summary>
    /// <param name="defaultValue">配置里给出的默认值，可为空。</param>
    /// <returns>转换后的默认值；为空或无法转换时返回 <typeparamref name="T"/> 的默认值。</returns>
    private static T GetDefaultValue<T>(object? defaultValue)
    {
        if (defaultValue == null)
        {
            return default!;
        }

        try
        {
            return (T)Convert.ChangeType(defaultValue, typeof(T))!;
        }
        catch (InvalidCastException)
        {
            return default!;
        }
        catch (FormatException)
        {
            return default!;
        }
        catch (OverflowException)
        {
            return default!;
        }
    }

    /// <summary>
    /// 释放底层注册表键（可被重复调用）。
    /// </summary>
    /// <param name="disposing"><c>true</c> 由 <see cref="Dispose()"/> 主动调用；<c>false</c> 由终结器调用。</param>
    private void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            _registryKey?.Dispose();
            _disposedValue = true;
        }
    }

    /// <summary>
    /// 析构函数，释放非托管资源。
    /// </summary>
    ~WindowsRegistryKey() => Dispose(disposing: false);

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Windows 注册表访问入口（提供四个根键），支持替换根键实现以便测试。
/// </summary>
/// <remarks>
/// 提供四个根键的静态入口。
/// </remarks>
public static class WindowsRegistry
{
    private static readonly Dictionary<RegistryHive, IRegistryKey> s_baseKeys = new();

    /// <summary>
    /// HKEY_CURRENT_USER 根键
    /// </summary>
    public static IRegistryKey CurrentUser => GetValueOrDefault(RegistryHive.CurrentUser, WindowsRegistryKey.WindowsCurrentUser);

    /// <summary>
    /// HKEY_LOCAL_MACHINE 根键
    /// </summary>
    public static IRegistryKey LocalMachine => GetValueOrDefault(RegistryHive.LocalMachine, WindowsRegistryKey.WindowsLocalMachine);

    /// <summary>
    /// HKEY_CLASSES_ROOT 根键
    /// </summary>
    public static IRegistryKey ClassesRoot => GetValueOrDefault(RegistryHive.ClassesRoot, WindowsRegistryKey.WindowsClassesRoot);

    /// <summary>
    /// HKEY_USERS 根键
    /// </summary>
    public static IRegistryKey Users => GetValueOrDefault(RegistryHive.Users, WindowsRegistryKey.WindowsUsers);

    /// <summary>
    /// 更改指定注册表根键的实现（测试/模拟场景）。
    /// </summary>
    /// <param name="hive">要替换的根键类型。</param>
    /// <param name="registryKey">新的根键实现，不能为 <c>null</c>。</param>
    public static void ChangeBaseKey(RegistryHive hive, IRegistryKey registryKey)
    {
        s_baseKeys.Remove(hive);
        s_baseKeys.Add(hive, registryKey ?? throw new ArgumentNullException(nameof(registryKey)));
    }

    /// <summary>
    /// 重置所有自定义注册表根键。
    /// </summary>
    internal static void ResetBaseKey() => s_baseKeys.Clear();

    /// <summary>
    /// 取根键：已被 <see cref="ChangeBaseKey"/> 替换则用替换实现，否则用默认实现。
    /// </summary>
    /// <param name="key">根键类型。</param>
    /// <param name="defaultValue">未替换时使用的默认根键。</param>
    /// <returns>该根键当前生效的实现。</returns>
    private static IRegistryKey GetValueOrDefault(RegistryHive key, IRegistryKey defaultValue)
        => s_baseKeys.TryGetValue(key, out IRegistryKey? value) ? value : defaultValue;
}

/// <summary>
/// 注册表键**缓存/复用**作用域 —— 在一次批量读取（如"系统优化"页整体刷新设置）期间
/// 复用已打开的子键句柄，避免对同一个键反复 <c>OpenSubKey</c>。
/// </summary>
/// <remarks>
/// 🔴 <b>为什么需要它</b>：设置页有 30+ 项，其中多数集中在少数几个键下
/// （<c>Explorer\Advanced</c> 一个键就占了 10 项以上）。若每项各开一次键，
/// 一次刷新会发起 30+ 次注册表句柄打开 —— 每项都有内核态/用户态切换开销，
/// 反映到界面上就是"打开系统优化页要卡一下"。
/// <para>
/// 🔴 <b>为什么必须用 <see cref="IDisposable"/> 作用域包住</b>：缓存里持有的是
/// **已打开的注册表句柄**（非托管资源）。不收口就会句柄泄漏，长时间反复切页
/// 最终耗尽进程句柄表。用 <c>using</c> 包住读取循环，出作用域即全部关闭。
/// </para>
/// <para>
/// ⚠️ 缓存**只在单个作用域内有效**，且**只读**。写入路径（<c>SetValue</c>/<c>DeleteValue</c>）
/// 不用它 —— 写入后需要立即回读校验，缓存会返回陈旧句柄上的旧值。
/// </para>
/// </remarks>
public sealed class RegistryKeyCacheScope : IDisposable
{
    private readonly Dictionary<string, IRegistryKey> _keys = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    /// <summary>
    /// 按 (根键, 路径) 取子键；命中缓存则直接复用。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <returns>子键；打开失败（不存在/无权限）返回 <see langword="null"/>。</returns>
    public IRegistryKey? Open(IRegistryKey root, string path)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(RegistryKeyCacheScope));
        }

        if (string.IsNullOrEmpty(path))
        {
            return root;
        }

        // 根键身份 + 路径共同构成缓存键：HKCU 与 HKLM 下同名路径是两个不同的键
        string cacheKey = $"{root.Name}\u0001{path}";
        if (_keys.TryGetValue(cacheKey, out IRegistryKey? cached))
        {
            return cached;
        }

        IRegistryKey? opened = root.OpenSubKey(path);
        if (opened is not null)
        {
            // 只缓存成功打开的；失败（键不存在）不缓存，避免"后建的键"被永久判为不存在
            _keys[cacheKey] = opened;
        }

        return opened;
    }

    /// <summary>
    /// 关闭并清空所有缓存的键句柄。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (IRegistryKey key in _keys.Values)
        {
            try
            {
                key.Dispose();
            }
            catch
            {
                // 关闭失败无副作用（进程退出时系统会回收），忽略
            }
        }

        _keys.Clear();
    }
}

/// <summary>
/// 注册表路径解析工厂。
/// </summary>
/// <remarks>
/// 按根键枚举解析注册表路径。
/// </remarks>
public static class RegistryBaseKeyFactory
{
    /// <summary>
    /// 由根键枚举取根键实例。
    /// </summary>
    /// <param name="baseKey">根键类型枚举。</param>
    /// <returns>对应的根键实现（受 <see cref="WindowsRegistry.ChangeBaseKey"/> 替换影响）。</returns>
    public static IRegistryKey GetRegistryBaseKey(this RegistryTypeEnum baseKey)
    {
        return baseKey switch
        {
            RegistryTypeEnum.CurrentUser => WindowsRegistry.CurrentUser,
            RegistryTypeEnum.LocalMachine => WindowsRegistry.LocalMachine,
            RegistryTypeEnum.ClassesRoot => WindowsRegistry.ClassesRoot,
            RegistryTypeEnum.Users => WindowsRegistry.Users,
            _ => throw new ArgumentOutOfRangeException(nameof(baseKey), baseKey, null),
        };
    }

    /// <summary>
    /// 由根键枚举取根键路径字符串。
    /// </summary>
    /// <param name="baseKey">根键类型枚举。</param>
    /// <returns>注册表路径前缀，如 <c>HKEY_CURRENT_USER</c>。</returns>
    public static string GetRegistryKey(this RegistryTypeEnum baseKey)
    {
        return baseKey switch
        {
            RegistryTypeEnum.CurrentUser => "HKEY_CURRENT_USER",
            RegistryTypeEnum.LocalMachine => "HKEY_LOCAL_MACHINE",
            RegistryTypeEnum.ClassesRoot => "HKEY_CLASSES_ROOT",
            RegistryTypeEnum.Users => "HKEY_USERS",
            _ => throw new ArgumentOutOfRangeException(nameof(baseKey), baseKey, null),
        };
    }

    /// <summary>
    /// 由完整路径取根键实例。
    /// </summary>
    /// <param name="registryPath">以 <c>HKEY_*</c> 开头的完整注册表路径（前缀不区分大小写）。</param>
    /// <returns>路径前缀对应的根键实现。</returns>
    /// <exception cref="ArgumentException">路径不以任何已知根键前缀开头。</exception>
    public static IRegistryKey GetRegistryKey(this string registryPath)
    {
        if (registryPath.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase))
        {
            return WindowsRegistry.LocalMachine;
        }

        if (registryPath.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
        {
            return WindowsRegistry.CurrentUser;
        }

        if (registryPath.StartsWith("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase))
        {
            return WindowsRegistry.ClassesRoot;
        }

        if (registryPath.StartsWith("HKEY_USERS", StringComparison.OrdinalIgnoreCase))
        {
            return WindowsRegistry.Users;
        }

        throw new ArgumentException("Invalid registry path.");
    }

    /// <summary>
    /// 由完整路径取根键枚举。
    /// </summary>
    /// <param name="registryPath">以 <c>HKEY_*</c> 开头的完整注册表路径（前缀不区分大小写）。</param>
    /// <returns>路径前缀对应的根键枚举值。</returns>
    /// <exception cref="ArgumentException">路径不以任何已知根键前缀开头。</exception>
    public static RegistryTypeEnum GetRegistryTypeEnum(this string registryPath)
    {
        if (registryPath.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryTypeEnum.LocalMachine;
        }

        if (registryPath.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryTypeEnum.CurrentUser;
        }

        if (registryPath.StartsWith("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryTypeEnum.ClassesRoot;
        }

        if (registryPath.StartsWith("HKEY_USERS", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryTypeEnum.Users;
        }

        throw new ArgumentException("Invalid registry path.");
    }
}
