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

    /// <summary>As in the browser: cancelling ends the wait while the body goes on holding the lock.</summary>
    public bool Abandonable { get; set; }

    /// <summary>Runs once, between the end of the next body and the caller getting its result.</summary>
    public Func<Task>? AfterNextBody { get; set; }

    /// <summary>The body of the last abandonable call.</summary>
    public Task Body { get; private set; } = Task.CompletedTask;

    public async Task<T> RunExclusiveAsync<T>(string name, Func<Task<T>> body, CancellationToken ct = default)
    {
        Assert.Equal(AdminSession.LockName, name);
        this.Entered++;
        this.IsHeld = true;
        try
        {
            this.OnEnter?.Invoke();
            if (!this.Abandonable)
            {
                return await body().ConfigureAwait(false);
            }

            Task<T> running = body();
            this.Body = running;
            T result = await running.WaitAsync(ct).ConfigureAwait(false);
            Func<Task>? after = this.AfterNextBody;
            this.AfterNextBody = null;
            if (after is not null)
            {
                await after().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }

            return result;
        }
        finally
        {
            this.IsHeld = false;
        }
    }
}
