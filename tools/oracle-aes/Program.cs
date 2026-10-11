// AES 加解密：参考预言机
//
// 基准 = 旧工程 `Yuandl.Common/Helper/AesHelper.cs`（原样 Compile Include，见 Oracle.csproj）。
//
// 用法：
//   AesOracle emit   <fixtures.json> <outputs.json>
//       读 fixtures（[{ "name", "plaintext" }]），用旧实现加密，写
//       [{ "name", "plaintext", "cipher" }]。
//
//   AesOracle verify <outputs.json> <Yuandl.Common.dll>
//       用反射加载新实现，逐条做双向互操作校验：
//         · 旧密文 → 新解密 == 原文
//         · 新加密 → 旧解密 == 原文
//       另附：密文长度一致、空串早返回、脏密文吞异常、自定义密钥路径。
//       输出 OK/BAD 计数并以退出码表达结果。

using System.Reflection;
using System.Text;
using System.Text.Json;
using Yuandl.Common.Helper;

if (args.Length < 3)
{
    Console.Error.WriteLine("用法：AesOracle emit <fixtures.json> <outputs.json>");
    Console.Error.WriteLine("   或：AesOracle verify <outputs.json> <Yuandl.Common.dll>");
    return 2;
}

switch (args[0])
{
    case "emit":
        return Emit(args[1], args[2]);
    case "verify":
        return Verify(args[1], args[2]);
    default:
        Console.Error.WriteLine($"未知模式：{args[0]}");
        return 2;
}

// —— 用旧实现加密，产出基准 ——
static int Emit(string fixturesPath, string outputPath)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(fixturesPath, Encoding.UTF8));
    var records = new List<Dictionary<string, object>>();

    foreach (JsonElement fixture in doc.RootElement.EnumerateArray())
    {
        string name = fixture.GetProperty("name").GetString()!;
        string plaintext = fixture.GetProperty("plaintext").GetString()!;

        records.Add(new Dictionary<string, object>
        {
            ["name"] = name,
            ["plaintext"] = plaintext,
            ["cipher"] = AesHelper.EncryptData(plaintext) ?? string.Empty,
        });
    }

    File.WriteAllText(
        outputPath,
        JsonSerializer.Serialize(records, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }),
        new UTF8Encoding(false));

    Console.WriteLine($"EMIT {records.Count}");
    return 0;
}

// —— 用新实现做双向互操作校验 ——
static int Verify(string outputsPath, string newDllPath)
{
    Assembly newAssembly = Assembly.LoadFrom(Path.GetFullPath(newDllPath));
    Type newType = newAssembly.GetType("Yuandl.Common.Helper.AesHelper", throwOnError: true)!;

    MethodInfo newEncrypt1 = newType.GetMethod("EncryptData", [typeof(string)])!;
    MethodInfo newEncrypt2 = newType.GetMethod("EncryptData", [typeof(string), typeof(string)])!;
    MethodInfo newDecrypt1 = newType.GetMethod("DecryptData", [typeof(string)])!;
    MethodInfo newDecrypt2 = newType.GetMethod("DecryptData", [typeof(string), typeof(string)])!;

    // 注：C# 不允许同名的本地函数重载，带密钥的版本另起名
    string NewEncrypt(string plaintext) => (string)newEncrypt1.Invoke(null, [plaintext])!;
    string NewEncryptKeyed(string plaintext, string key) => (string)newEncrypt2.Invoke(null, [plaintext, key])!;
    string NewDecrypt(string cipher) => (string)newDecrypt1.Invoke(null, [cipher])!;
    string NewDecryptKeyed(string cipher, string key) => (string)newDecrypt2.Invoke(null, [cipher, key])!;

    int ok = 0;
    int bad = 0;

    void Check(string label, string expected, string actual)
    {
        if (expected == actual)
        {
            ok++;
        }
        else
        {
            bad++;
            Console.WriteLine($"  ✗ {label}");
            Console.WriteLine($"      期望：{Show(expected)}");
            Console.WriteLine($"      实际：{Show(actual)}");
        }
    }

    using var doc = JsonDocument.Parse(File.ReadAllText(outputsPath, Encoding.UTF8));
    foreach (JsonElement item in doc.RootElement.EnumerateArray())
    {
        string name = item.GetProperty("name").GetString()!;
        string plaintext = item.GetProperty("plaintext").GetString()!;
        string oldCipher = item.GetProperty("cipher").GetString()!;

        // ① 旧加密 → 新解密
        Check($"{name} · 旧密文→新解密", plaintext, NewDecrypt(oldCipher));

        // ② 新加密 → 旧解密
        string newCipher = NewEncrypt(plaintext);
        Check($"{name} · 新密文→旧解密", plaintext, AesHelper.DecryptData(newCipher) ?? string.Empty);

        // ③ 两侧密文长度应一致（随机 IV 使密文逐字节不同，但长度确定）
        Check($"{name} · 密文长度一致", oldCipher.Length.ToString(), newCipher.Length.ToString());
    }

    // ④ 早返回语义（空输入 → 空串，不加解密）
    Check("空串·新加密", string.Empty, NewEncrypt(string.Empty));
    Check("空串·新解密", string.Empty, NewDecrypt(string.Empty));

    // ⑤ 脏密文 → 两侧都吞异常返回空串（旧实现 catch 分支）
    Check("脏密文·新解密吞异常", AesHelper.DecryptData("!!!not-base64!!!") ?? string.Empty, NewDecrypt("!!!not-base64!!!"));

    // ⑥ 自定义密钥路径：覆盖 CheckKey 的三种分支
    //    · BASE64_32   —— 合法 Base64 且解出 32 字节 → 走「正好 32 字节」分支
    //    · NONBASE64   —— 含 '-'，Base64 解码抛 FormatException → 走 UTF-8 分支（23 字节 → 补 0）
    //    · SHORT_UTF8  —— 短中文，Base64 解码失败 → UTF-8 分支（多字节）
    //    · LONG        —— 合法 Base64 且解出 >32 字节 → 走「截断」分支
    string[] keys =
    [
        "MIIEvQIBADANBgkqhkiG9w0BAQEFAASC",
        "my-secret-key",
        "短密钥",
        "YWJjZGVmZ2hpamtsbW5vcHFyc3R1dnd4eXphYmNkZWZnaGlqa2xtbm9wcXJzdHV2d3h5eg==",
    ];
    string[] keyNames = ["默认","非Base64","中文短","超长Base64"];

    string customPlain = "{\"Server\":\"localhost\",\"Port\":3306,\"Password\":\"p@ss 中文\"}";
    for (int i = 0; i < keys.Length; i++)
    {
        string key = keys[i];
        string label = $"{keyNames[i]}（{key[..Math.Min(12, key.Length)]}…）";

        string oldC = AesHelper.EncryptData(customPlain, key) ?? string.Empty;
        Check($"{label} · 旧加密→新解密", customPlain, NewDecryptKeyed(oldC, key));

        string newC = NewEncryptKeyed(customPlain, key);
        Check($"{label} · 新加密→旧解密", customPlain, AesHelper.DecryptData(newC, key) ?? string.Empty);
    }

    // ⑦ 空密钥 → 两侧都回落到默认密钥（能互通即证明回落一致）
    string fallbackCipher = AesHelper.EncryptData(customPlain, string.Empty) ?? string.Empty;
    Check("空密钥回落默认·旧加密→新解密", customPlain, NewDecryptKeyed(fallbackCipher, string.Empty));

    Console.WriteLine($"AES_INTEROP ok={ok} bad={bad}");
    return bad == 0 ? 0 : 1;
}

static string Show(string value) =>
    value.Length <= 80 ? value : value[..77] + "...";
