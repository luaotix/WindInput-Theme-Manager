using System;
using System.Threading;

namespace Wtm.Core;

// One writer per Windows session. TrialRoom holds a visible lease even before
// the first temporary change and while paused (when there is no journal).
internal static class SwitchGate
{
    internal sealed class Skipped(string message, bool retryOnInput = false) : InvalidOperationException(message)
    {
        internal bool RetryOnInput { get; } = retryOnInput;
    }
    private const string SessionGate = @"Local\WTM.ThemeSwitch.v1";
    private static string? _gate;
    private static string Name => Interlocked.CompareExchange(ref _gate, SessionGate, null) ?? SessionGate;

    // Isolate mock writers before the first gate use. The window test and its
    // command children share one scope. Real hosts always use the session gate.
    internal static void InitializeTestScope(Guid run)
    {
        if (run == Guid.Empty || Interlocked.CompareExchange(ref _gate, SessionGate + ".Test." + run.ToString("N"), null) != null)
            throw new InvalidOperationException("测试隔离标识无效或切换互斥已经初始化。");
    }
    public static T Enter<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, Name);
        try
        {
            if (!mutex.WaitOne(0)) throw new Skipped("正在处理另一次主题切换，请稍后再试。", retryOnInput: true);
        }
        catch (AbandonedMutexException) { /* ownership transferred, check the journal below */ }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    public static EventWaitHandle StartTrial()
    {
        var lease = new EventWaitHandle(false, EventResetMode.ManualReset, Name + ".Trial", out bool created);
        if (created) return lease;
        lease.Dispose();
        throw new InvalidOperationException("已有窗口正在试打。");
    }

    internal static void RequireNoTrialLease()
    {
        if (EventWaitHandle.TryOpenExisting(Name + ".Trial", out var lease))
        {
            lease.Dispose();
            throw new Skipped("正在试打，已暂停主题切换。", retryOnInput: true);
        }
    }
}
