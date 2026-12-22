// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Abstractions;
using Xunit;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Tests;

internal sealed class RecordingLock : ICrossTabLock
{
    public int Entered { get; private set; }

    public bool IsHeld { get; private set; }

    public Action? OnEnter { get; set; }

    public async Task<T> RunExclusiveAsync<T>(string name, Func<Task<T>> body, CancellationToken ct = default)
    {
        Assert.Equal(AdminSession.LockName, name);
        this.Entered++;
        this.IsHeld = true;
        try
        {
            this.OnEnter?.Invoke();
            return await body().ConfigureAwait(false);
        }
        finally
        {
            this.IsHeld = false;
        }
    }
}
