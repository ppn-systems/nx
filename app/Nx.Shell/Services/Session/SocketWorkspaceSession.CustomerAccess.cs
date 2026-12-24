// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Session;

/// <summary>What losing and getting back the right to read customer conversations does to what the session holds.</summary>
public sealed partial class SocketWorkspaceSession : ICustomerAccessWorkspaceSession
{
    private readonly Lock _customerAccessLock = new();

    /// <inheritdoc />
    public event Action<bool>? CustomerAccessChanged;

    /// <inheritdoc />
    public bool IsCustomerAccessWithheld => _store.IsWithheld;

    /// <summary>The removal from the local store that the latest loss started, for a test to wait on.</summary>
    internal Task CustomerPurge { get; private set; } = Task.CompletedTask;

    /// <param name="sent">A set the server sent; a descriptor that carries none says nothing.</param>
    private void ApplyCustomerAccess(OmnichannelPermissionSet sent)
    {
        bool withheld = !sent.CanRead;
        lock (_customerAccessLock)
        {
            if (withheld == _store.IsWithheld)
            {
                return;
            }

            if (withheld)
            {
                _store.Withhold(_channelRoomStore.Entries.Select(static p => p.Key));
                _channelRoomStore.Close();
                lock (_persistLock)
                {
                    // After the pushes already queued: one that is being written would otherwise land behind the removal.
                    this.CustomerPurge = _persistTail = this.PurgeAfterAsync(_persistTail);
                }
            }
            else
            {
                _store.Restore();
                _channelRoomStore.Open();
            }
        }

        this.CustomerAccessChanged?.Invoke(withheld);
    }

    private async Task PurgeAfterAsync(Task previous)
    {
        await previous.ConfigureAwait(false);
        await _store.PurgeAsync().ConfigureAwait(false);
    }
}
