using System.Security.Cryptography;
using System.Text;

namespace Yuandl.Common.Helper;

/// <summary>
/// AES 加密解密帮助类
/// 提供基于 AES 算法的数据加密和解密功能
/// </summary>
/// <remarks>
/// <para>
/// 用于数据库同步任务的连接配置落库前加密（<c>DatabaseSyncConfig.Write</c>）。
/// </para>
/// <para>
/// <b>逐字节一致的三要素</b>（改动会导致既存密文无法解密）：
/// <list type="number">
///   <item>默认密钥字面量 <c>MIIEvQIBADANBgkqhkiG9w0BAQEFAASC</c>；</item>
///   <item>密钥派生 <see cref="CheckKey"/>：先试 Base64 解码，失败则 UTF-8 取字节，
///         再补齐/截断到 <b>32</b> 字节（Base64 解码恰好得 27 字节 → 尾部补 5 个 0）；</item>
///   <item>密文布局：<b>16 字节 IV 前缀 + CBC/PKCS7 密文</b>，整体再做 Base64。</item>
/// </list>
/// </para>
/// <para>
/// <b>容错</b>：加解密失败的 <c>catch</c> 分支返回 <c>string.Empty</c>
/// （不抛异常）；<see cref="DecryptData(string, string)"/> 先按 <c>'\n'</c> 分行、
/// 逐行解密再拼接（支持多行密文）。
/// </para>
/// </remarks>
public static class AesHelper
{
    /// <summary>
    /// 默认加密密钥
    /// </summary>
    private const string DefaultKey = "MIIEvQIBADANBgkqhkiG9w0BAQEFAASC";

    /// <summary>
    /// 使用默认密钥加密数据
    /// </summary>
    /// <param name="aesData">
    /// 要加密的数据
    /// </param>
    /// <returns>
    /// 加密后的Base64字符串
    /// </returns>
    public static string EncryptData(string aesData)
    {
        string key = DefaultKey;
        return EncryptData(aesData, key);
    }

    /// <summary>
    /// 使用指定密钥加密数据
    /// </summary>
    /// <param name="aesData">
    /// 要加密的数据
    /// </param>
    /// <param name="key">
    /// 加密密钥
    /// </param>
    /// <returns>
    /// 加密后的Base64字符串
    /// </returns>
    public static string EncryptData(string aesData, string key)
    {
        // 检查数据是否为空
        if (string.IsNullOrEmpty(aesData))
        {
            return string.Empty;
        }
        // 检查密钥是否为空，为空则使用默认密钥
        if (string.IsNullOrEmpty(key))
        {
            key = DefaultKey;
        }
        try
        {
            // 将数据转换为字节数组并加密
            return Convert.ToBase64String(Encrypt(new UTF8Encoding().GetBytes(aesData), key));
        }
        catch (Exception)
        {
            // 加密失败时返回空字符串
            return string.Empty;
        }
    }

    /// <summary>
    /// 使用默认密钥解密数据
    /// </summary>
    /// <param name="encryptedData">
    /// 加密后的Base64字符串
    /// </param>
    /// <returns>
    /// 解密后的原始字符串
    /// </returns>
    public static string DecryptData(string encryptedData)
    {
        string key = DefaultKey;
        return DecryptData(encryptedData, key);
    }

    /// <summary>
    /// 使用指定密钥解密数据
    /// </summary>
    /// <param name="encryptedData">
    /// 加密后的Base64字符串
    /// </param>
    /// <param name="key">
    /// 解密密钥
    /// </param>
    /// <returns>
    /// 解密后的原始字符串
    /// </returns>
    public static string DecryptData(string encryptedData, string key)
    {
        // 检查加密数据是否为空
        if (string.IsNullOrEmpty(encryptedData))
        {
            return string.Empty;
        }
        // 检查密钥是否为空，为空则使用默认密钥
        if (string.IsNullOrEmpty(key))
        {
            key = DefaultKey;
        }
        try
        {
            // 按换行符分割加密数据（支持多行数据）
            string[] array = encryptedData.Split('\n');
            List<byte> list = new List<byte>();
            string[] array2 = array;
            // 逐行解密并合并结果
            for (int i = 0; i < array2.Length; i++)
            {
                byte[] collection = DecryptToBytes(array2[i], key);
                list.AddRange(collection);
            }
            return Encoding.UTF8.GetString(list.ToArray());
        }
        catch (Exception)
        {
            // 解密失败返回空字符串
            return string.Empty;
        }
    }

    /// <summary>
    /// 将Base64字符串解密为字节数组
    /// </summary>
    /// <param name="data">
    /// Base64编码的加密数据
    /// </param>
    /// <param name="key">
    /// 解密密钥
    /// </param>
    /// <returns>
    /// 解密后的字节数组
    /// </returns>
    public static byte[] DecryptToBytes(string data, string key)
    {
        return Decrypt(Convert.FromBase64String(data), key);
    }

    /// <summary>
    /// AES加密内部实现
    /// </summary>
    /// <param name="decodeBytes">
    /// 要加密的字节数组
    /// </param>
    /// <param name="key">
    /// 加密密钥
    /// </param>
    /// <returns>
    /// 加密后的字节数组（包含IV）
    /// </returns>
    private static byte[] Encrypt(byte[] decodeBytes, string key)
    {
        // 创建AES实例
        using Aes aes = Aes.Create();
        // 设置密钥
        aes.Key = CheckKey(key);
        // 设置填充模式为PKCS7
        aes.Padding = PaddingMode.PKCS7;
        // 设置加密模式为CBC
        aes.Mode = CipherMode.CBC;
        // 初始化字节数组
        byte[] array = Array.Empty<byte>();
        // 生成初始化向量(IV)
        aes.GenerateIV();
        // 将IV添加到结果数组开头
        array = aes.IV;
        // 创建加密器
        using ICryptoTransform cryptoTransform = aes.CreateEncryptor();
        // 执行加密
        byte[] second = cryptoTransform.TransformFinalBlock(decodeBytes, 0, decodeBytes.Length);
        // 清除AES资源
        aes.Clear();
        // 合并IV和加密数据
        return array.Concat(second).ToArray();
    }

    /// <summary>
    /// AES解密内部实现
    /// </summary>
    /// <param name="encodeBytes">
    /// 加密后的字节数组（包含IV）
    /// </param>
    /// <param name="key">
    /// 解密密钥
    /// </param>
    /// <returns>
    /// 解密后的原始字节数组
    /// </returns>
    private static byte[] Decrypt(byte[] encodeBytes, string key)
    {
        // 创建AES实例
        using Aes aes = Aes.Create();
        // 设置密钥
        aes.Key = CheckKey(key);
        // 设置填充模式为PKCS7
        aes.Padding = PaddingMode.PKCS7;
        // 设置加密模式为CBC
        aes.Mode = CipherMode.CBC;
        // 提取IV（前16字节）
        byte[] array = new byte[16];
        // 提取加密数据（除IV外的部分）
        byte[] array2 = new byte[encodeBytes.Length - 16];
        // 复制IV
        Array.Copy(encodeBytes, 0, array, 0, 16);
        // 设置IV
        aes.IV = array;
        // 复制加密数据
        Array.Copy(encodeBytes, 16, array2, 0, array2.Length);
        encodeBytes = array2;
        // 创建解密器
        using ICryptoTransform cryptoTransform = aes.CreateDecryptor();
        // 执行解密
        byte[] result = cryptoTransform.TransformFinalBlock(encodeBytes, 0, encodeBytes.Length);
        // 清除AES资源
        aes.Clear();
        return result;
    }

    /// <summary>
    /// 检查并处理密钥，确保密钥长度为32字节（256位）
    /// </summary>
    /// <param name="key">
    /// 原始密钥字符串
    /// </param>
    /// <returns>
    /// 32字节的密钥数组
    /// </returns>
    private static byte[] CheckKey(string key)
    {
        // 创建32字节的密钥数组
        byte[] array = new byte[32];
        byte[] array2;
        try
        {
            // 尝试将密钥从Base64转换为字节数组
            array2 = Convert.FromBase64String(key);
        }
        catch (FormatException)
        {
            // 如果不是Base64格式，则使用UTF8编码
            array2 = new UTF8Encoding().GetBytes(key);
        }
        // 如果密钥长度小于32字节，复制并填充
        if (array2.Length < 32)
        {
            Array.Copy(array2, 0, array, 0, array2.Length);
        }
        // 如果密钥长度大于32字节，截取前32字节
        else if (array2.Length > 32)
        {
            Array.Copy(array2, 0, array, 0, 32);
        }
        // 如果密钥长度正好32字节，直接使用
        else
        {
            array = array2;
        }
        return array;
    }
}
