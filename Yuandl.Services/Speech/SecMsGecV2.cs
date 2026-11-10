// 【模块】Yuandl.Services/Speech/SecMsGecV2.cs
// 【性质】纯算法（微软 Sec-MS-GEC v2 令牌，逐行移植自 edge-tts 官方 src/edge_tts/drm.py）
using System.Security.Cryptography;
using System.Text;

namespace Yuandl.Services.Speech;

/// <summary>
/// Sec-MS-GEC v2 令牌生成器。
/// </summary>
/// <remarks>
/// 🔴 <b>背景</b>：微软自 2026-10 起对 Edge「朗读」服务强制 v2 令牌校验，
/// 旧的纯 SHA256（v1）令牌在全球范围被 403 拒绝（握手返回 403 Forbidden，空响应体）。<br/>
/// v2 令牌 = <c>"{16 hex CS64}-{64 hex 修改版 SHA256}"</c>，两套哈希的常数都被微软刻意改过
/// （不能换成标准库实现），本文件逐行对齐 edge-tts 7.3.x 的 <c>drm.py</c>，
/// 含官方测试向量级别的移植校验（见测试工程 SecMsGecV2Tests 的对拍说明）。<br/>
/// 时间基：Unix 秒 → 加 Windows 纪元偏移 → 向下取整到 5 分钟 → 转 100ns tick →
/// 与 TrustedClientToken 拼接后进双哈希。
/// </remarks>
public static class SecMsGecV2
{
    /// <summary>
    /// Windows 纪元偏移（Unix 秒 → FILETIME 秒）。
    /// </summary>
    public const long WinEpoch = 11644473600;

    /// <summary>
    /// 32 位掩码（Python <c>_U32_MASK</c>）。
    /// </summary>
    private const uint Mask = 0xFFFFFFFF;

    /// <summary>
    /// 修改版 SHA256 的初始向量（标准 FIPS 180-4 IV）。
    /// </summary>
    private static readonly uint[] Sha256Initial =
    {
        0x6A09E667, 0xBB67AE85, 0x3C6EF372, 0xA54FF53A,
        0x510E527F, 0x9B05688C, 0x1F83D9AB, 0x5BE0CD19,
    };

    /// <summary>
    /// 修改版 SHA256 的工作状态起点（非标准）。
    /// </summary>
    private static readonly uint[] Sha256State =
    {
        0xFD9FBEA2, 0x91243CE7, 0xBE499094, 0xCD2E1E0A,
        0x6C006F49, 0x04BD35AB, 0xFEB0A7E4, 0x03EFFBD2,
    };

    /// <summary>
    /// 字 14~15 已知时的预计算调度表（用于首块初始化）。
    /// </summary>
    private static readonly uint[] Sha256Schedule =
    {
        0xEB24BF9E, 0x1558691F, 0xA0C09EE2, 0x0CFA32BA,
        0xA622EE8C, 0xD1DD9491, 0xC0DD25A0, 0xF9E70AB6,
        0xF0C31573, 0x7058CE4E, 0x7188E606, 0x00E5AB33,
        0xD258B060, 0x72766564,
    };

    /// <summary>
    /// 标准 SHA256 轮常数（K）。
    /// </summary>
    private static readonly uint[] Sha256RoundConstants =
    {
        0x428A2F98, 0x71374491, 0xB5C0FBCF, 0xE9B5DBA5,
        0x3956C25B, 0x59F111F1, 0x923F82A4, 0xAB1C5ED5,
        0xD807AA98, 0x12835B01, 0x243185BE, 0x550C7DC3,
        0x72BE5D74, 0x80DEB1FE, 0x9BDC06A7, 0xC19BF174,
        0xE49B69C1, 0xEFBE4786, 0x0FC19DC6, 0x240CA1CC,
        0x2DE92C6F, 0x4A7484AA, 0x5CB0A9DC, 0x76F988DA,
        0x983E5152, 0xA831C66D, 0xB00327C8, 0xBF597FC7,
        0xC6E00BF3, 0xD5A79147, 0x06CA6351, 0x14292967,
        0x27B70A85, 0x2E1B2138, 0x4D2C6DFC, 0x53380D13,
        0x650A7354, 0x766A0ABB, 0x81C2C92E, 0x92722C85,
        0xA2BFE8A1, 0xA81A664B, 0xC24B8B70, 0xC76C51A3,
        0xD192E819, 0xD6990624, 0xF40E3585, 0x106AA070,
        0x19A4C116, 0x1E376C08, 0x2748774C, 0x34B0BCB5,
        0x391C0CB3, 0x4ED8AA4A, 0x5B9CCA4F, 0x682E6FF3,
        0x748F82EE, 0x78A5636F, 0x84C87814, 0x8CC70208,
        0x90BEFFFA, 0xA4506CEB, 0xBEF9A3F7, 0xC67178F2,
    };

    /// <summary>
    /// 微软替换的第 15 个轮常数（索引 14 处：0x9BDC06A7 → 本值）。
    /// </summary>
    private const uint Sha256Adjustment = 0xC9DC06A7;

    /// <summary>
    /// σ₀ 扩展的额外异或常数（仅首块索引 29 处）。
    /// </summary>
    private const uint Sha256Sigma0Adjustment = 0x059C0B80;

    /// <summary>
    /// σ₁ 扩展的额外异或常数（仅首块索引 16 处）。
    /// </summary>
    private const uint Sha256Sigma1Adjustment = 0x000B92C0;

    /// <summary>
    /// CS64 系数对（系数, 偏移）。
    /// </summary>
    private static readonly (uint Coefficient, uint Offset)[] Cs64Coefficients =
    {
        (0xE82E91B1, 0xB32700D0),
        (0x44DE24C6, 0x88DFF51D),
        (0x3BEB65BC, 0x29514038),
        (0xC89C5933, 0xB328CBDF),
        (0x8D1EC211, 0xD405B4D5),
        (0x314EF5D5, 0x26E55F3C),
        (0xE92491B1, 0x607801C6),
        (0xF0A5B9D5, 0x82B2C1FB),
        (0x06064CF3, 0xFA51A3DA),
        (0xDA79FA60, 0x207CC464),
        (0xBED20560, 0x3C3C74F3),
        (0x89F9C9F8, 0xD2D14B61),
        (0x35FA38C6, 0xBB04A2C1),
        (0xCB49E3C6, 0xC5626167),
    };

    /// <summary>
    /// CS64 乘法因子。
    /// </summary>
    private const uint Cs64Factor = 0x82893933;

    /// <summary>
    /// CS64 首项调整常数。
    /// </summary>
    private const uint Cs64Adjustment0 = 0xF2F90B1A;

    /// <summary>
    /// CS64 首偏移调整常数。
    /// </summary>
    private const uint Cs64Adjustment1 = 0x0B1A0000;

    /// <summary>
    /// 32 位循环右移（Python 借 <c>* 0x100000001</c> 复制实现旋转，此处用标准移位拼接）。
    /// </summary>
    /// <param name="value">32 位值。</param>
    /// <param name="bits">右移位数（1~31）。</param>
    /// <returns>旋转后的值。</returns>
    private static uint Rotr(uint value, int bits) => (value >> bits) | (value << (32 - bits));

    /// <summary>
    /// 32 位循环左移 16 位（Python <c>_rol16</c>）。
    /// </summary>
    /// <param name="value">32 位值。</param>
    /// <returns>旋转后的值。</returns>
    private static uint Rol16(uint value) => (value << 16) | (value >> 16);

    /// <summary>
    /// SHA-256 小 σ₀（高位保留到求和再掩码，等价于先掩码）。
    /// </summary>
    /// <param name="value">32 位值。</param>
    /// <returns>σ₀ 结果。</returns>
    private static uint Sigma0(uint value) =>
        (value >> 7) ^ (value << 25) ^ (value >> 18) ^ (value << 14) ^ (value >> 3);

    /// <summary>
    /// SHA-256 小 σ₁。
    /// </summary>
    /// <param name="value">32 位值。</param>
    /// <returns>σ₁ 结果。</returns>
    private static uint Sigma1(uint value) =>
        (value >> 17) ^ (value << 15) ^ (value >> 19) ^ (value << 13) ^ (value >> 10);

    /// <summary>
    /// 扩展消息调度字 16~63。
    /// </summary>
    /// <param name="words">调度字数组（就地扩展）。</param>
    /// <param name="start">起始索引。</param>
    private static void ExpandSchedule(uint[] words, int start = 16)
    {
        for (int index = start; index < 64; index++)
        {
            uint x = words[index - 2];
            uint y = words[index - 15];
            words[index] = Sigma1(x) + words[index - 7] + Sigma0(y) + words[index - 16];
        }
    }

    /// <summary>
    /// 执行 SHA-256 轮压缩（<paramref name="firstRound"/> 起，使用 <paramref name="blockConstants"/>）。
    /// </summary>
    /// <param name="state">8 个工作寄存器。</param>
    /// <param name="words">64 个调度字。</param>
    /// <param name="firstRound">起始轮（首块为 14）。</param>
    /// <param name="blockConstants">轮常数（首块用调整过的第 15 个）。</param>
    /// <returns>压缩后的 8 个寄存器。</returns>
    private static uint[] Rounds(uint[] state, uint[] words, int firstRound, uint[] blockConstants)
    {
        uint a = state[0], b = state[1], c = state[2], d = state[3];
        uint e = state[4], f = state[5], g = state[6], h = state[7];

        for (int index = firstRound; index < 64; index++)
        {
            // Σ1(e) = ROTR6 ^ ROTR11 ^ ROTR25；Ch = g ^ (e & (f ^ g))
            uint sum1 = Rotr(e, 6) ^ Rotr(e, 11) ^ Rotr(e, 25);
            uint choose = g ^ (e & (f ^ g));
            ulong t1 = (ulong)h + sum1 + choose + blockConstants[index] + words[index];

            // Σ0(a) = ROTR2 ^ ROTR13 ^ ROTR22；Maj = (a & b) | (c & (a | b))
            uint sum0 = Rotr(a, 2) ^ Rotr(a, 13) ^ Rotr(a, 22);
            uint majority = (a & b) | (c & (a | b));
            ulong t2 = sum0 + majority;

            h = g;
            g = f;
            f = e;
            e = (uint)(d + t1);
            d = c;
            c = b;
            b = a;
            a = (uint)(t1 + t2);
        }

        return new[] { a, b, c, d, e, f, g, h };
    }

    /// <summary>
    /// 首块初始状态：以 7 字节盐为虚拟首块前缀，先压缩首块第 14~63 轮，
    /// 再叠加标准 IV 得到后续分块的起点（Python <c>_sha256_init</c>）。
    /// </summary>
    /// <param name="data">完整待哈希串（只取前 7 字节）。</param>
    /// <returns>8 个初始寄存器。</returns>
    private static uint[] InitFromSalt(byte[] data)
    {
        var words = new uint[64];

        // 虚拟首块：字 0~13 全零，字 14/15 为盐的 7 字节（大端）
        words[14] = (uint)((data[0] << 16) | (data[1] << 8) | data[2]);
        words[15] = (uint)((data[3] << 24) | (data[4] << 16) | (data[5] << 8) | data[6]);

        // 字 16~29：调度表值 + 调整过的 σ 项（索引 16 / 29 各带一个异或常数）
        for (int index = 16; index < 30; index++)
        {
            ulong value = Sha256Schedule[index - 16];
            if (index - 2 >= 14)
            {
                value += index == 16
                    ? Sigma1(words[index - 2]) ^ Sha256Sigma1Adjustment
                    : Sigma1(words[index - 2]);
            }

            if (index - 7 >= 14)
            {
                value += words[index - 7];
            }

            if (index - 15 >= 14)
            {
                value += index == 29
                    ? Sigma0(words[index - 15]) ^ Sha256Sigma0Adjustment
                    : Sigma0(words[index - 15]);
            }

            words[index] = (uint)value;
        }

        // 字 30：还原被调整常数"烘焙"掉的标准展开结果
        words[30] = (uint)(
            Sigma1(words[28]) + words[23] + Sigma0(words[15]) + words[14]
            + Sha256Adjustment - Sha256RoundConstants[14]);

        ExpandSchedule(words, 31);

        // 首块轮 14~63：第 15 个常数用调整值
        uint[] blockConstants = new uint[64];
        Array.Copy(Sha256RoundConstants, blockConstants, 64);
        blockConstants[14] = Sha256Adjustment;
        uint[] working = Rounds(Sha256State, words, 14, blockConstants);

        var result = new uint[8];
        for (int i = 0; i < 8; i++)
        {
            result[i] = Sha256Initial[i] + working[i];
        }

        return result;
    }

    /// <summary>
    /// 修改版 SHA256 摘要（Python <c>_sha256_digest</c>）。
    /// </summary>
    /// <param name="data">待哈希串（至少 7 字节）。</param>
    /// <returns>32 字节摘要。</returns>
    private static byte[] Sha256Digest(byte[] data)
    {
        long length = 57 + data.Length;
        int zeros = (int)(((55 - length) % 64 + 64) % 64);

        // 填充从第 7 字节开始（前 7 字节已烘焙进初始状态）
        byte[] padded = new byte[data.Length - 7 + 1 + zeros + 8];
        Array.Copy(data, 7, padded, 0, data.Length - 7);
        padded[data.Length - 7] = 0x80;
        ulong bits = (ulong)length * 8;
        for (int i = 0; i < 8; i++)
        {
            padded[padded.Length - 1 - i] = (byte)(bits >> (i * 8));
        }

        uint[] state = InitFromSalt(data);
        for (int offset = 0; offset < padded.Length; offset += 64)
        {
            var block = new uint[64];
            for (int i = 0; i < 16; i++)
            {
                block[i] = (uint)((padded[offset + (i * 4)] << 24) |
                    (padded[offset + (i * 4) + 1] << 16) |
                    (padded[offset + (i * 4) + 2] << 8) |
                    padded[offset + (i * 4) + 3]);
            }

            ExpandSchedule(block);
            uint[] working = Rounds(state, block, 0, Sha256RoundConstants);
            for (int i = 0; i < 8; i++)
            {
                state[i] += working[i];
            }
        }

        byte[] digest = new byte[32];
        for (int i = 0; i < 8; i++)
        {
            digest[i * 4] = (byte)(state[i] >> 24);
            digest[(i * 4) + 1] = (byte)(state[i] >> 16);
            digest[(i * 4) + 2] = (byte)(state[i] >> 8);
            digest[(i * 4) + 3] = (byte)state[i];
        }

        return digest;
    }

    /// <summary>
    /// CS64 摘要（Python <c>_cs64_digest</c>；心跳式乘法链）。
    /// </summary>
    /// <param name="data">原始待哈希串。</param>
    /// <param name="digest">修改版 SHA256 摘要。</param>
    /// <returns>两个 32 位字（打包时按小端写盘）。</returns>
    private static (uint Word0, uint Word1) Cs64Digest(byte[] data, byte[] digest)
    {
        uint keyA = BitConverter.ToUInt32(digest, 0) | 1;
        uint keyB = BitConverter.ToUInt32(digest, 4) | 1;
        uint factorA = keyA * Cs64Factor;
        uint factorB = keyB * Cs64Factor;

        var terms = new List<uint>();
        var offsets = new List<uint>();
        foreach ((uint coefficient, uint offset) in Cs64Coefficients)
        {
            terms.Add(coefficient * ((terms.Count % 2) == 0 ? factorA : factorB));
            offsets.Add(offset);
        }

        // 数据前补一个 0x00 字节，拆小端 32 位字，补齐偶数个
        byte[] padded = new byte[data.Length + 1];
        padded[0] = 0;
        Array.Copy(data, 0, padded, 1, data.Length);
        int wordCount = (padded.Length + 3) / 4;
        if ((wordCount % 2) != 0)
        {
            wordCount++;
        }

        for (int index = 0; index < wordCount; index++)
        {
            uint word = (uint)((index * 4 + 3 < padded.Length ? padded[index * 4 + 3] << 24 : 0) |
                (index * 4 + 2 < padded.Length ? padded[index * 4 + 2] << 16 : 0) |
                (index * 4 + 1 < padded.Length ? padded[index * 4 + 1] << 8 : 0) |
                (index * 4 < padded.Length ? padded[index * 4] : 0));
            terms.Add(word * ((index % 2) == 0 ? keyA : keyB));
            uint offset = Rol16(word) * (uint)((index % 2) == 0 ? 0xEF0569FB : 0xC31713DB);
            if (index == 0)
            {
                terms[^1] += Cs64Adjustment0 * factorA;
                offset += Cs64Adjustment1;
            }

            offsets.Add(offset);
        }

        uint swapAcc = 0;
        uint swapLast = 0;
        uint state = 0;
        uint acc = 0;
        for (int index = 0; index < terms.Count; index += 2)
        {
            uint x = terms[index];
            uint y = terms[index + 1];

            uint t = Rol16(offsets[index] + x);
            uint q = t * 0x76F50F34;
            swapAcc += Rol16(q) * 0xC3EFEA97 + q;
            t = Rol16(offsets[index + 1] + y);
            q = t * 0x1881CE3C;
            swapLast = Rol16(q) * 0x35BD1EC9 + q;
            swapAcc += swapLast;

            state = state * keyA + x;
            state = Rol16(state) * 0xCF98B111;
            state = Rol16(state) * 0x87085B9F;
            state = Rol16(state) * 0x12CEB96D;
            state = Rol16(state) * 0x257E1D83;
            acc += state;
            t = state * keyB + y;
            t = Rol16(t) * 0xA27416F5;
            t = Rol16(t) * 0xD38396FF;
            state = Rol16(Rol16(t) * 0x7C932B89) * 0xBFA49F69;
            acc += state;
        }

        return (swapLast ^ state, swapAcc ^ acc);
    }

    /// <summary>
    /// 生成 v2 令牌（可注入时间戳供测试对拍）。
    /// </summary>
    /// <param name="unixTimestamp">Unix 时间戳（秒）；为空取当前 UTC 时间。</param>
    /// <returns>形如 <c>{16 hex}-{64 hex}</c> 的令牌。</returns>
    public static string Generate(double? unixTimestamp = null)
    {
        double ticks = unixTimestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        ticks += WinEpoch;
        ticks -= ticks % 300;
        ticks *= 1e7; // 秒 → 100ns tick（Windows FILETIME 口径）
        byte[] payload = Encoding.ASCII.GetBytes($"{ticks:0}{TrustedToken}");
        byte[] digest = Sha256Digest(payload);
        (uint word0, uint word1) = Cs64Digest(payload, digest);
        byte[] cs64 = new byte[8];
        BitConverter.GetBytes(word0).CopyTo(cs64, 0);
        BitConverter.GetBytes(word1).CopyTo(cs64, 4);
        return $"{Convert.ToHexString(cs64)}-{Convert.ToHexString(digest)}";
    }

    /// <summary>
    /// Edge「朗读」扩展使用的一次性客户端令牌（公开常量，非机密）。
    /// </summary>
    public const string TrustedToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
}
