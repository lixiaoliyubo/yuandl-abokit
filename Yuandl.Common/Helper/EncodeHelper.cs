using System.Security.Cryptography;
using System.Text;

namespace Yuandl.Common.Helper;

/// <summary>
/// DES 编码/加密辅助类。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>为什么必须逐字节一致</b>：远程库 <c>RdpConnection_Info</c> 的
/// <c>Host</c> / <c>UserName</c> / <c>PassWord</c> 三列存的是**本算法的密文**。
/// 现有 4 行用户数据都是旧密文 —— 算法、密钥或 IV 一改，这些连接就全部解不开。
/// 判据取「**互操作**」档：`tools/test-des-interop.mjs` 双向验证。
/// </para>
/// <para>
/// <b>三要素</b>：密钥 <see cref="DefaultEncryptKey"/>（8 字符，UTF-8 取字节）；
/// <b>IV 与密钥相同</b>；CBC + PKCS7，输出 Base64。空串早返回 <see cref="string.Empty"/>。
/// </para>
/// <para>
/// <b>容错语义</b>：公开入口的 <c>catch</c> 分支**返回原串**而不是抛异常
/// —— 于是「明文恰好长得像 Base64 但解不开」这类情况会原样透传。
/// </para>
/// </remarks>
public static class EncodeHelper
{
    /// <summary>
    /// 默认加密密钥（长度必须为 8 个字符）。
    /// </summary>
    public const string DefaultEncryptKey = "12734166";

    /// <summary>
    /// 使用默认密钥做 DES 加密。
    /// </summary>
    /// <param name="strText">
    /// 明文。
    /// </param>
    /// <returns>
    /// Base64 密文；失败时**返回原串**。
    /// </returns>
    public static string DESEncrypt(string strText)
    {
        try
        {
            return DESEncrypt(strText, DefaultEncryptKey);
        }
        catch
        {
            return strText;
        }
    }

    /// <summary>
    /// 使用默认密钥做 DES 解密。
    /// </summary>
    /// <param name="strText">
    /// Base64 密文。
    /// </param>
    /// <returns>
    /// 明文；失败时**返回原串**（未加密的历史数据也能照常显示）。
    /// </returns>
    public static string DESDecrypt(string strText)
    {
        try
        {
            return DESDecrypt(strText, DefaultEncryptKey);
        }
        catch
        {
            return strText;
        }
    }

    /// <summary>
    /// DES 加密。
    /// </summary>
    /// <param name="plainText">
    /// 明文。
    /// </param>
    /// <param name="key">
    /// 密钥（长度必须为 8 个字符）。
    /// </param>
    /// <returns>
    /// 加密后的 Base64 字符串。
    /// </returns>
    private static string DESEncrypt(string plainText, string key)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "密钥不能为空");
        }

        if (key.Length != 8)
        {
            throw new ArgumentException("DES密钥长度必须为8个字符", nameof(key));
        }

        byte[] inputBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);

        using DESCryptoServiceProvider des = new();
        des.Key = keyBytes;
        des.IV = keyBytes;
        des.Mode = CipherMode.CBC;
        des.Padding = PaddingMode.PKCS7;

        using ICryptoTransform encryptor = des.CreateEncryptor();
        byte[] encryptedBytes = encryptor.TransformFinalBlock(inputBytes, 0, inputBytes.Length);
        return Convert.ToBase64String(encryptedBytes);
    }

    /// <summary>
    /// DES 解密。
    /// </summary>
    /// <param name="cipherText">
    /// 密文（Base64 格式）。
    /// </param>
    /// <param name="key">
    /// 密钥（长度必须为 8 个字符）。
    /// </param>
    /// <returns>
    /// 解密后的明文。
    /// </returns>
    private static string DESDecrypt(string cipherText, string key)
    {
        if (string.IsNullOrEmpty(cipherText))
        {
            return string.Empty;
        }

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "密钥不能为空");
        }

        if (key.Length != 8)
        {
            throw new ArgumentException("DES密钥长度必须为8个字符", nameof(key));
        }

        byte[] inputBytes = Convert.FromBase64String(cipherText);
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);

        using DESCryptoServiceProvider des = new();
        des.Key = keyBytes;
        des.IV = keyBytes;
        des.Mode = CipherMode.CBC;
        des.Padding = PaddingMode.PKCS7;

        using ICryptoTransform decryptor = des.CreateDecryptor();
        byte[] decryptedBytes = decryptor.TransformFinalBlock(inputBytes, 0, inputBytes.Length);
        return Encoding.UTF8.GetString(decryptedBytes);
    }
}
