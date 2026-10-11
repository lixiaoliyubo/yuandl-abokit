// JWT 校验：参考预言机
//
// 转录自旧工程 `ViewModels/Pages/Encoding/JwtCheckPageViewModel.cs` 的四段关键逻辑：
//   · UpdateValue()      —— `ReadJwtToken` + `JsonConvert.SerializeObject(.., Indented)`
//   · ValidateToken()    —— SymmetricSecurityKey + ValidateLifetime
//   · GenerateToken()    —— SecurityTokenDescriptor + ClaimsIdentity
//   · GetRequiredKeyLength()
//
// 见 Oracle.csproj 顶部关于「转录而非原样编译」的说明。
//
// 用法：dotnet run --project tools/oracle-jwt -- <fixtures.json> <outputs.json>

using System.Text;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

string fixturesPath = args.Length > 0 ? args[0] : "fixtures.json";
string outputPath = args.Length > 1 ? args[1] : "outputs.json";

// —— verify 模式：用真正的 .NET 去验「前端生成/产出的令牌」
//    用法：oracle-jwt verify <payload.json>
//    payload.json = [{ "name": ..., "token": ..., "secret": ..., "expected": true }]
if (args.Length >= 2 && args[0] == "verify")
{
    JArray payload = JArray.Parse(File.ReadAllText(args[1], Encoding.UTF8));
    int ok = 0;
    int bad = 0;
    foreach (JObject item in payload)
    {
        string itemName = item.Value<string>("name")!;
        string itemToken = item.Value<string>("token")!;
        string itemSecret = item.Value<string>("secret")!;
        bool expected = item.Value<bool?>("expected") ?? true;
        bool actual = ValidateToken(itemToken, itemSecret, out string itemError);
        if (actual == expected)
        {
            ok++;
        }
        else
        {
            bad++;
            Console.WriteLine($"  ✗ {itemName}: 期望 {expected}，.NET 得到 {actual} —— {itemError}");
        }
    }
    Console.WriteLine($"DOTNET_VERIFY ok={ok} bad={bad}");
    Environment.Exit(bad == 0 ? 0 : 1);
}

JArray fixtures = JArray.Parse(File.ReadAllText(fixturesPath, Encoding.UTF8));

var records = new List<Dictionary<string, object>>();

foreach (JObject fixture in fixtures)
{
    string name = fixture.Value<string>("name")!;
    string kind = fixture.Value<string>("kind") ?? "parse";

    var record = new Dictionary<string, object>
    {
        ["fixture"] = name,
        ["kind"] = kind,
    };

    if (kind == "algorithms")
    {
        // 旧 VM 构造函数里那份 `Signalgs` 清单（顺序照抄），附所需密钥长度
        string[] list =
        [
            SecurityAlgorithms.Aes128KW,
            SecurityAlgorithms.Aes256KW,
            SecurityAlgorithms.RsaPKCS1,
            SecurityAlgorithms.RsaOAEP,
            SecurityAlgorithms.Sha256,
            SecurityAlgorithms.Sha384,
            SecurityAlgorithms.Sha512,
            SecurityAlgorithms.EcdsaSha256,
            SecurityAlgorithms.EcdsaSha384,
            SecurityAlgorithms.EcdsaSha512,
            SecurityAlgorithms.HmacSha256,
            SecurityAlgorithms.HmacSha384,
            SecurityAlgorithms.HmacSha512,
            SecurityAlgorithms.RsaSha256,
            SecurityAlgorithms.RsaSha384,
            SecurityAlgorithms.RsaSha512,
            SecurityAlgorithms.RsaSsaPssSha256,
            SecurityAlgorithms.RsaSsaPssSha384,
            SecurityAlgorithms.RsaSsaPssSha512,
            SecurityAlgorithms.Aes128CbcHmacSha256,
            SecurityAlgorithms.Aes192CbcHmacSha384,
            SecurityAlgorithms.Aes256CbcHmacSha512,
        ];
        record["algorithms"] = list;
        record["requiredKeyLengths"] = list.ToDictionary(x => x, x => GetRequiredKeyLength(x));
        records.Add(record);
        continue;
    }

    if (kind == "create")
    {
        // —— GenerateToken() 的转录 ——
        string payloadJson = fixture.Value<string>("payload")!;
        string secret = fixture.Value<string>("secret")!;
        string alg = fixture.Value<string>("alg") ?? SecurityAlgorithms.HmacSha256;

        record["secret"] = secret;
        record["alg"] = alg;
        record["payload"] = payloadJson;
        record["requiredKeyLength"] = GetRequiredKeyLength(alg);
        record["secretKeyOk"] = secret.Length >= GetRequiredKeyLength(alg);

        try
        {
            string token = GenerateToken(payloadJson, secret, alg);
            record["ok"] = true;
            record["token"] = token;

            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
            record["header"] = JsonConvert.SerializeObject(jwt.Header, Formatting.Indented);
            // exp 取的是 DateTime.UtcNow.AddHours(1)，逐字节不可比 → 单独拿出来，其余声明比对
            var claims = new Dictionary<string, object>();
            foreach (var pair in jwt.Payload)
            {
                if (pair.Key == "exp")
                {
                    continue;
                }
                claims[pair.Key] = pair.Value;
            }
            record["claims"] = JsonConvert.SerializeObject(claims, Formatting.Indented);
            record["hasExp"] = jwt.Payload.ContainsKey("exp");
            record["signatureValid"] = ValidateToken(token, secret, out string createValidError);
            record["signatureValidError"] = createValidError;
        }
        catch (Exception ex)
        {
            record["ok"] = false;
            record["error"] = ex.Message;
        }

        records.Add(record);
        continue;
    }

    // —— parse / validate 模式 ——
    string token2 = fixture.Value<string>("token") ?? "";
    string secret2 = fixture.Value<string>("secret") ?? "";

    record["token"] = token2;
    record["secret"] = secret2;

    try
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token2);

        // —— UpdateValue() 的转录 ——
        record["ok"] = true;
        record["header"] = JsonConvert.SerializeObject(jwt.Header, Formatting.Indented);
        record["payload"] = JsonConvert.SerializeObject(jwt.Payload, Formatting.Indented);
        record["typ"] = jwt.Header.Typ ?? "";
        record["alg"] = jwt.Header.Alg ?? "";
        record["rawSignature"] = jwt.RawSignature ?? "";
        record["parts"] = (token2.Split('.')).Length;

        if (!string.IsNullOrEmpty(secret2))
        {
            record["valid"] = ValidateToken(token2, secret2, out string validError);
            record["validError"] = validError;
        }
    }
    catch (Exception ex)
    {
        record["ok"] = false;
        record["error"] = ex.GetType().Name + ": " + ex.Message;
    }

    records.Add(record);
}

File.WriteAllText(outputPath, JsonConvert.SerializeObject(records, Formatting.Indented), new UTF8Encoding(false));
Console.WriteLine($"已写出 {records.Count} 条基准记录 → {outputPath}");

// ============================ 以下为旧 VM 逻辑的转录 ============================

static bool ValidateToken(string token, string secretKey, out string error)
{
    SymmetricSecurityKey key = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(secretKey));
    var tokenHandler = new JwtSecurityTokenHandler();
    try
    {
        tokenHandler.ValidateToken(token, new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = key
        }, out SecurityToken validatedToken);
        error = "";
        return true;
    }
    catch (Exception ex)
    {
        error = ex.GetType().Name + ": " + ex.Message;
        return false;
    }
}

static string GenerateToken(string payloadJson, string secretKey, string alg)
{
    SymmetricSecurityKey key = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(secretKey));
    SigningCredentials creds = new SigningCredentials(key, alg);

    var tokenDescriptor = new SecurityTokenDescriptor
    {
        Subject = new ClaimsIdentity(),
        Expires = DateTime.UtcNow.AddHours(1),
        SigningCredentials = creds
    };
    foreach (var item in JsonConvert.DeserializeObject<Dictionary<string, string>>(payloadJson) ?? new Dictionary<string, string>())
    {
        tokenDescriptor.Subject.AddClaim(new Claim(item.Key, item.Value));
    }
    var tokenHandler = new JwtSecurityTokenHandler();
    var token = tokenHandler.CreateToken(tokenDescriptor);
    return tokenHandler.WriteToken(token);
}

/// <summary>GetRequiredKeyLength 的转录（原文把 2048 当"字节"，照抄）。</summary>
static int GetRequiredKeyLength(string algorithm)
{
    return algorithm switch
    {
        SecurityAlgorithms.HmacSha256 => 32,
        SecurityAlgorithms.HmacSha384 => 48,
        SecurityAlgorithms.HmacSha512 => 64,
        SecurityAlgorithms.Aes128KW => 16,
        SecurityAlgorithms.Aes256KW => 32,
        SecurityAlgorithms.Aes128CbcHmacSha256 => 32,
        SecurityAlgorithms.Aes192CbcHmacSha384 => 48,
        SecurityAlgorithms.Aes256CbcHmacSha512 => 64,
        SecurityAlgorithms.RsaSha256 => 2048,
        SecurityAlgorithms.RsaSha384 => 2048,
        SecurityAlgorithms.RsaSha512 => 2048,
        SecurityAlgorithms.RsaSsaPssSha256 => 2048,
        SecurityAlgorithms.RsaSsaPssSha384 => 2048,
        SecurityAlgorithms.RsaSsaPssSha512 => 2048,
        SecurityAlgorithms.EcdsaSha256 => 32,
        SecurityAlgorithms.EcdsaSha384 => 48,
        SecurityAlgorithms.EcdsaSha512 => 66,
        SecurityAlgorithms.Sha256 => 32,
        SecurityAlgorithms.Sha384 => 48,
        SecurityAlgorithms.Sha512 => 64,
        SecurityAlgorithms.RsaPKCS1 => 2048,
        SecurityAlgorithms.RsaOAEP => 2048,
        _ => 32
    };
}
