// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Tests.Session;

/// <summary>Vault with one slot per selected server, the scope read at call time (mirrors <c>BrowserSessionVault</c>).</summary>
internal sealed class ScopedInMemoryVault(ServerSelection selection) : ISessionVault
{
    private readonly Dictionary<string, VaultEntry> _entries = new(StringComparer.Ordinal);
    private Guid _deviceId;

    public int ReadCount { get; private set; }

    public void Put(string scope, VaultEntry entry) => _entries[scope] = entry;

    public VaultEntry? Peek(string scope) => _entries.TryGetValue(scope, out VaultEntry? entry) ? entry : null;

    public ValueTask<VaultEntry?> ReadAsync()
    {
        this.ReadCount++;
        return ValueTask.FromResult(this.Peek(selection.HostKey));
    }

    public ValueTask<bool> WriteAsync(VaultEntry entry)
    {
        _entries[selection.HostKey] = entry;
        return ValueTask.FromResult(true);
    }

    public ValueTask ClearAsync()
    {
        _ = _entries.Remove(selection.HostKey);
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

    public IDisposable SubscribeChanges(Action<bool> entryRemoved) => new Noop();

    private sealed class Noop : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
