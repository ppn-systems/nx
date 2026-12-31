// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.Shell.Services.Session;

/// <summary>What losing and getting back the right to read customer conversations does to what the session holds.</summary>
public sealed partial class SocketWorkspaceSession : ICustomerAccessWorkspaceSession
{
    private readonly Lock _customerAccessLock = new();

    // The latest removal left something behind; in memory only, a new session removes from the start.
    private volatile bool _purgeIncomplete;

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
                // The server saying it again is the time to try a removal once more that did not finish.
                if (withheld && _purgeIncomplete)
                {
                    this.StartPurge();
                }

                return;
            }

            if (withheld)
            {
                _store.Withhold(_channelRoomStore.Entries.Select(static p => p.Key));
                _channelRoomStore.Close();
                _inbox.ForgetAll();
                this.StartPurge();
            }
            else
            {
                _store.Restore();
                _channelRoomStore.Open();
            }

            _channelAccounts.ForgetListed();
        }

        this.CustomerAccessChanged?.Invoke(withheld);
    }

    private void StartPurge()
    {
        _purgeIncomplete = false;
        lock (_persistLock)
        {
            // After the pushes already queued: one that is being written would otherwise land behind the removal.
            this.CustomerPurge = _persistTail = this.PurgeAfterAsync(_persistTail);
        }
    }

    private async Task PurgeAfterAsync(Task previous)
    {
        await previous.ConfigureAwait(false);
        if (!await _store.PurgeAsync().ConfigureAwait(false))
        {
            _purgeIncomplete = true;
        }
    }
}
