// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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

    public ValueTask<VaultEntry?> ReadAsync()
        => ValueTask.FromResult(this.Local is not null
            ? this.Local with { Persistent = true }
            : this.SessionStore is null ? null : this.SessionStore with { Persistent = false });

    public ValueTask WriteAsync(VaultEntry entry)
    {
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

        return ValueTask.CompletedTask;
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

    public void SimulateRemovedByOtherTab()
    {
        this.Local = null;
        this.SessionStore = null;
        foreach (Action<bool> listener in _listeners.ToArray())
        {
            listener(true);
        }
    }

    private sealed class Subscription(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
