// 【模块】src/Yuandl.Services/Common/CancelableJobRegistry.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;

namespace Yuandl.Services.Common;

/// <summary>
/// 统一「可取消长任务」注册表 —— 同一域同时只允许一个任务，新任务自动取消旧任务。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有它</b>：磁盘占用扫描（DiskUsage）已经用「域内静态 CTS +
/// <c>Interlocked.Exchange</c>」实现了停止，重复文件 / 密钥扫描 /
/// 包体积分析 / 目录对比却都停不下来。四个域各自再写一遍静态字段与原子交换
/// 是纯重复 —— 抽出本注册表后，桥接层每个域只需三行：
/// <c>Begin(domain)</c> 拿 token → 服务层轮询 token → <see cref="Complete"/> 收尾，
/// 页面停止按钮直接 <c>Cancel(domain)</c>。
/// </para>
/// <para>
/// <b>并发约定</b>：每个域一个独立状态对象，<see cref="Begin"/> / <see cref="Cancel"/>
/// 都锁在域内 —— 不同域之间互不阻塞，同一域内「开始与停止并发点按」没有窗口。
/// </para>
/// <para>
/// 🔴 <b>旧 CTS 为什么先 Cancel 再 Dispose</b>：旧任务的线程只做
/// <c>ThrowIfCancellationRequested()</c> 轮询（不注册回调、不设定时器），
/// Cancel 之后再 Dispose 对轮询方是安全的 —— 令牌的取消状态在源释放后依然可读。
/// </para>
/// </remarks>
public sealed class CancelableJobRegistry
{
    /// <summary>
    /// 单个域的运行状态（每个域一把锁，互不影响）。
    /// </summary>
    private sealed class JobState
    {
        /// <summary>
        /// 当前任务的取消源（每次 <c>Begin</c> 换新实例）。
        /// </summary>
        public CancellationTokenSource Cts = new();

        /// <summary>
        /// 该域是否已有任务在跑（读写均在域锁内）。
        /// </summary>
        public bool Running;
    }

    private readonly ConcurrentDictionary<string, JobState> _jobs = new(StringComparer.Ordinal);

    /// <summary>
    /// 开始一个域的新任务：若旧任务还在跑则先取消，返回新任务的取消令牌。
    /// </summary>
    /// <param name="domain">域标识（如 <c>duplicate-scan</c>）。</param>
    /// <returns>新任务的取消令牌。</returns>
    public CancellationToken Begin(string domain)
    {
        JobState state = _jobs.GetOrAdd(domain, _ => new JobState());
        lock (state)
        {
            if (state.Running)
            {
                TryCancel(state.Cts);
            }
            CancellationTokenSource old = state.Cts;
            state.Cts = new CancellationTokenSource();
            state.Running = true;
            try
            {
                old.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // 已释放，忽略
            }
            return state.Cts.Token;
        }
    }

    /// <summary>
    /// 取消一个域的当前任务。幂等：没有任务或已停止时返回 <c>false</c>，调用方无需报错。
    /// </summary>
    /// <param name="domain">域标识。</param>
    /// <returns>是否真的发出了取消。</returns>
    public bool Cancel(string domain)
    {
        if (!_jobs.TryGetValue(domain, out JobState? state))
        {
            return false;
        }
        lock (state)
        {
            if (!state.Running)
            {
                return false;
            }
            TryCancel(state.Cts);
            return true;
        }
    }

    /// <summary>
    /// 查询一个域是否还有任务在跑。
    /// </summary>
    /// <param name="domain">域标识。</param>
    /// <returns>任务是否在运行。</returns>
    public bool IsRunning(string domain)
    {
        return _jobs.TryGetValue(domain, out JobState? state) &&
               Volatile.Read(ref state.Running);
    }

    /// <summary>
    /// 标记一个域的任务已结束（正常完成 / 失败 / 取消都要调，否则下一次 Begin 会误杀新任务的前驱状态）。
    /// </summary>
    /// <param name="domain">域标识。</param>
    public void Complete(string domain)
    {
        if (_jobs.TryGetValue(domain, out JobState? state))
        {
            lock (state)
            {
                state.Running = false;
            }
        }
    }

    /// <summary>
    /// 发出取消并吞掉「源已释放」异常——取消是尽力而为，失败不影响状态推进。
    /// </summary>
    /// <param name="cts">要取消的取消源。</param>
    private static void TryCancel(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放，忽略
        }
    }
}
