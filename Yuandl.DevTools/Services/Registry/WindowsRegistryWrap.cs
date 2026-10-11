using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Yuandl.DevTools.Services.RegistryWrap;

/// <summary>注册表根键类型枚举（旧 <c>Yuandl.Entity/Enums/RegistryTypeEnum.cs</c> 原样搬运）。</summary>
public enum RegistryTypeEnum
{
    /// <summary>HKEY_CURRENT_USER</summary>
    CurrentUser,

    /// <summary>HKEY_LOCAL_MACHINE</summary>
    LocalMachine,

    /// <summary>HKEY_CLASSES_ROOT</summary>
    ClassesRoot,

    /// <summary>HKEY_USERS</summary>
    Users,
}

/// <summary>
/// 注册表键接口，定义了对注册表键的基本操作方法。
/// </summary>
/// <remarks>
/// 迁移自旧工程 <c>Yuandl.Extensions/RegistryWrap/IRegistryKey.cs</c>，**逐成员搬运**。
/// 旧实现用它把 <c>RegistryKey</c> 抽象出来以便替换实现（测试/模拟），
/// 迁移后行为一致 —— 清理与优化服务大量依赖它，故保留该抽象。
/// </remarks>
[SupportedOSPlatform("windows")]
public interface IRegistryKey : IDisposable
{
    /// <summary>获取注册表键的名称</summary>
    string Name { get; }

    /// <summary>获取子键的数量</summary>
    int SubKeyCount { get; }

    /// <summary>获取值的数量</summary>
    int ValueCount { get; }

    /// <summary>获取注册表键的安全句柄</summary>
    SafeRegistryHandle Handle { get; }

    /// <summary>获取所有子键名称的数组</summary>
    string[] GetSubKeyNames();

    /// <summary>以只读方式打开指定的子键</summary>
    IRegistryKey? OpenSubKey(string name);

    /// <summary>打开指定的子键，可指定是否可写</summary>
    IRegistryKey? OpenSubKey(string name, bool writable);

    /// <summary>创建新的子键</summary>
    IRegistryKey? CreateSubKey(string subkey);

    /// <summary>创建新的子键，可指定是否可写</summary>
    IRegistryKey? CreateSubKey(string subkey, bool writable);

    /// <summary>获取所有值名称的数组</summary>
    string[] GetValueNames();

    /// <summary>获取指定名称的字符串值</summary>
    string GetStringValue(string name);

    /// <summary>获取指定名称的值</summary>
    object? GetValue(string name);

    /// <summary>获取指定名称的值，如果不存在则返回默认值</summary>
    object GetValue(string name, object defaultValue);

    /// <summary>获取指定名称的值</summary>
    T GetValue<T>(string name, object defaultValue);

    /// <summary>按路径与键名读取注册表值</summary>
    T GetValue<T>(string registryPath, string keyName, bool isCreate = false, object? defaultValue = null);

    /// <summary>设置指定名称的值，并指定值类型</summary>
    void SetValue(string name, object value, RegistryValueKind valueKind);

    /// <summary>设置指定名称的值</summary>
    void SetValue(string name, object value);

    /// <summary>按路径与键名写入注册表值</summary>
    bool SetValue(string keyPath, string? keyName = null, object? defaultValue = null);

    /// <summary>删除指定名称的值</summary>
    void DeleteValue(string name, bool throwOnMissingValue = false);

    /// <summary>按路径删除注册表值或子键</summary>
    bool DeleteValue(string keyPath, string? valueName = null);

    /// <summary>删除指定的子键</summary>
    void DeleteSubKey(string subkey);

    /// <summary>删除指定的子键树（包括所有子项和数据）</summary>
    void DeleteSubKeyTree(string subkey, bool throwOnMissingSubKey);
}

/// <summary>
/// 注册表根键的默认实现（包装 <see cref="RegistryKey"/>）。
/// </summary>
/// <remarks>迁移自旧 <c>WindowsRegistryKey.cs</c>，逐方法搬运。</remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryKey : IRegistryKey, IDisposable
{
    /// <summary>HKEY_LOCAL_MACHINE 根键</summary>
    public static readonly IRegistryKey WindowsLocalMachine = new WindowsRegistryKey(Registry.LocalMachine);

    /// <summary>HKEY_CURRENT_USER 根键</summary>
    public static readonly IRegistryKey WindowsCurrentUser = new WindowsRegistryKey(Registry.CurrentUser);

    /// <summary>HKEY_CLASSES_ROOT 根键</summary>
    public static readonly IRegistryKey WindowsClassesRoot = new WindowsRegistryKey(Registry.ClassesRoot);

    /// <summary>HKEY_USERS 根键</summary>
    public static readonly IRegistryKey WindowsUsers = new WindowsRegistryKey(Registry.Users);

    private bool _disposedValue;
    private readonly RegistryKey _registryKey;

    /// <summary>用给定的 <see cref="RegistryKey"/> 初始化实例。</summary>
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
                key?.SetValue(keyName, defaultValue);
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
                _registryKey.DeleteSubKey(keyPath, false);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>按目标类型转换默认值；转换失败返回类型默认值。</summary>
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

    private void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            _registryKey?.Dispose();
            _disposedValue = true;
        }
    }

    /// <summary>析构函数，释放非托管资源。</summary>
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
/// <remarks>迁移自旧 <c>WindowsRegistry.cs</c>，逐成员搬运。</remarks>
public static class WindowsRegistry
{
    private static readonly Dictionary<RegistryHive, IRegistryKey> s_baseKeys = new();

    /// <summary>HKEY_CURRENT_USER 根键</summary>
    public static IRegistryKey CurrentUser => GetValueOrDefault(RegistryHive.CurrentUser, WindowsRegistryKey.WindowsCurrentUser);

    /// <summary>HKEY_LOCAL_MACHINE 根键</summary>
    public static IRegistryKey LocalMachine => GetValueOrDefault(RegistryHive.LocalMachine, WindowsRegistryKey.WindowsLocalMachine);

    /// <summary>HKEY_CLASSES_ROOT 根键</summary>
    public static IRegistryKey ClassesRoot => GetValueOrDefault(RegistryHive.ClassesRoot, WindowsRegistryKey.WindowsClassesRoot);

    /// <summary>HKEY_USERS 根键</summary>
    public static IRegistryKey Users => GetValueOrDefault(RegistryHive.Users, WindowsRegistryKey.WindowsUsers);

    /// <summary>更改指定注册表根键的实现（测试/模拟场景）。</summary>
    public static void ChangeBaseKey(RegistryHive hive, IRegistryKey registryKey)
    {
        s_baseKeys.Remove(hive);
        s_baseKeys.Add(hive, registryKey ?? throw new ArgumentNullException(nameof(registryKey)));
    }

    /// <summary>重置所有自定义注册表根键。</summary>
    internal static void ResetBaseKey() => s_baseKeys.Clear();

    private static IRegistryKey GetValueOrDefault(RegistryHive key, IRegistryKey defaultValue)
        => s_baseKeys.TryGetValue(key, out IRegistryKey? value) ? value : defaultValue;
}

/// <summary>
/// 注册表路径解析工厂。
/// </summary>
/// <remarks>迁移自旧 <c>RegistryBaseKeyFactory.cs</c>，逐方法搬运。</remarks>
public static class RegistryBaseKeyFactory
{
    /// <summary>由根键枚举取根键实例。</summary>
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

    /// <summary>由根键枚举取根键路径字符串。</summary>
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

    /// <summary>由完整路径取根键实例。</summary>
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

    /// <summary>由完整路径取根键枚举。</summary>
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
