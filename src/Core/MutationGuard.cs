using System;

namespace Wtm.Core;

// WindInput writes must check both the live trial lease and a persisted recovery journal
// while holding the same session mutex. TrialRoom itself and local-only transactions
// can take SwitchGate directly: recovery must be allowed to act on its own journal.
internal sealed class MutationGuard(Manager session)
{
    internal bool HasTrialOrRecovery =>
        session.Room.Original != null || session.GetPref(TrialRoom.JournalKey) != null;

    private bool HasLocalTrial => HasTrialOrRecovery || session.GetPref("trial") != null;

    internal void RequireIdleBatch()
    {
        if (HasLocalTrial) throw new InvalidOperationException("请先退出临时试打。");
    }

    // Also used for cheap preflight and to recheck just before a destructive operation
    // after a potentially slow export, download or validation.
    internal void Check()
    {
        SwitchGate.RequireNoTrialLease();
        if (HasLocalTrial) throw new InvalidOperationException("请先退出试打或恢复上次试打设置。");
    }

    // Called inside Run after final validation. Import, removal and rollback can
    // change files even if WindInput times out or the confirmation later fails.
    internal string ChangeInstallation(string key, Action write)
    {
        bool cleared;
        try { write(); }
        finally { cleared = session.Media.InvalidatePreviews(key); }
        return cleared ? "" : "预览缓存未清理，请手动刷新。";
    }

    internal T Run<T>(Func<T> action) => SwitchGate.Enter(() =>
    {
        Check();
        return action();
    });
}
