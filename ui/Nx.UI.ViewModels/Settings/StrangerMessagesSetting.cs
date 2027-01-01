// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Settings;

/// <summary>"Messages from strangers" of one account: the server's value, and the choice still being saved.</summary>
internal sealed class StrangerMessagesSetting(IContactWorkspaceSession session)
{
    private bool? _saved;
    private bool? _wanted;
    private int _choices;

    /// <summary>Raised when <see cref="Value"/> or <see cref="SaveFailed"/> changed.</summary>
    internal event Action? Changed;

    /// <summary>Value the switch shows; <see langword="null"/> while the server's value is not known.</summary>
    internal bool? Value => _wanted ?? _saved;

    /// <summary>True after the last choice was not saved.</summary>
    internal bool SaveFailed { get; private set; }

    /// <summary>Reads the server's value; nothing is sent back, and a later choice wins over a slow answer.</summary>
    internal async Task LoadAsync()
    {
        int choices = _choices;
        ContactsSnapshot snapshot = await SessionCallGuard
            .RunAsync(() => session.LoadContactsAsync(), ContactsSnapshot.Empty)
            .ConfigureAwait(true);

        // The session answers a refusal with the empty snapshot.
        if (snapshot is null || ReferenceEquals(snapshot, ContactsSnapshot.Empty) || choices != _choices || _wanted is not null)
        {
            return;
        }

        _saved = snapshot.AllowStrangerMessages;
        this.Changed?.Invoke();
    }

    /// <summary>Stores the member's choice. One call runs at a time, so an earlier answer never undoes a later choice.</summary>
    internal async Task ChooseAsync(bool chosen)
    {
        if (_saved is null)
        {
            return;
        }

        _choices++;
        this.SaveFailed = false;
        bool saving = _wanted is not null;
        _wanted = chosen;
        if (saving)
        {
            return;
        }

        try
        {
            while (_wanted is { } sent && sent != _saved)
            {
                OpStatus status = await SessionCallGuard
                    .RunAsync(() => session.SetStrangerMessagingPrivacyAsync(sent), OpStatus.Unavailable)
                    .ConfigureAwait(true);
                if (status == OpStatus.Ok)
                {
                    _saved = sent;
                    continue;
                }

                // A call that failed at once must not put the switch back while the binding is still writing it.
                await Task.Yield();
                if (_wanted == sent)
                {
                    this.SaveFailed = true;
                    break;
                }
            }
        }
        finally
        {
            _wanted = null;
            this.Changed?.Invoke();
        }
    }
}
