// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Tests;

internal sealed class InMemoryVault : ISessionVault
{
    private readonly List<Action<bool>> _listeners = [];
    private Guid _deviceId;

    public VaultEntry? Local { get; set; }

    public VaultEntry? SessionStore { get; set; }

    public int ClearCount { get; private set; }

    public bool FailWrites { get; set; }

    public int WriteCount { get; private set; }

    public ValueTask<VaultEntry?> ReadAsync()
        => ValueTask.FromResult(this.Local is not null
            ? this.Local with { Persistent = true }
            : this.SessionStore is null ? null : this.SessionStore with { Persistent = false });

    /// <summary>Runs once, while the next write is under way.</summary>
    public Func<Task>? DuringNextWrite { get; set; }

    /// <summary>Runs once, after the next write stored its entry.</summary>
    public Func<Task>? AfterNextWrite { get; set; }

    public async ValueTask<bool> WriteAsync(VaultEntry entry)
    {
        Func<Task>? during = this.DuringNextWrite;
        this.DuringNextWrite = null;
        if (during is not null)
        {
            await during().ConfigureAwait(false);
        }

        this.WriteCount++;
        if (this.FailWrites)
        {
            return false;
        }

        if (entry.Persistent)
        {
            this.Local = entry;
            this.SessionStore = null;
        }
        else
        {
            this.SessionStore = entry;
            this.Local = null;
        }

        Func<Task>? after = this.AfterNextWrite;
        this.AfterNextWrite = null;
        if (after is not null)
        {
            await after().ConfigureAwait(false);
        }

        return true;
    }

    public ValueTask ClearAsync()
    {
        this.ClearCount++;
        this.Local = null;
        this.SessionStore = null;
        return ValueTask.CompletedTask;
    }

    public ValueTask<Guid> GetOrCreateDeviceIdAsync()
    {
        if (_deviceId == Guid.Empty)
        {
            _deviceId = Guid.CreateVersion7();
        }

        return ValueTask.FromResult(_deviceId);
    }

    public IDisposable SubscribeChanges(Action<bool> entryRemoved)
    {
        _listeners.Add(entryRemoved);
        return new Subscription(() => _listeners.Remove(entryRemoved));
    }

    /// <summary>The removal event of another tab's sign-out, arriving after this tab wrote again.</summary>
    public void RaiseRemovedByOtherTab()
    {
        foreach (Action<bool> listener in _listeners.ToArray())
        {
            listener(true);
        }
    }

    public void SimulateRemovedByOtherTab()
    {
        this.Local = null;
        this.SessionStore = null;
        this.RaiseRemovedByOtherTab();
    }

    private sealed class Subscription(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
