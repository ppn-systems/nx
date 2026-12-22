// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Shell;

internal sealed class IdleLockMonitor
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeout;
    private DateTimeOffset _lastActivityUtc;

    public IdleLockMonitor(TimeProvider time, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        _timeout = timeout ?? TimeSpan.FromMinutes(5);
        _lastActivityUtc = time.GetUtcNow();
    }

    public void RecordActivity() => _lastActivityUtc = _time.GetUtcNow();

    public bool ShouldLock(bool lockOnIdle, bool isAlreadyLocked, bool hasAuthenticatedWorkspace)
        => lockOnIdle
            && !isAlreadyLocked
            && hasAuthenticatedWorkspace
            && (_time.GetUtcNow() - _lastActivityUtc) >= _timeout;
}
