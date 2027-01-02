// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>
/// A connection that is always there, local data that is open and nothing that arrives by itself: what the app's
/// session has when nothing happens to it.
/// </summary>
public sealed partial class FakeWorkspaceSession :
    ISessionConnectionWorkspaceSession,
    ILocalDataWorkspaceSession,
    IConnectionCheckWorkspaceSession,
    IPushRegistrationWorkspaceSession,
    IRateLimitWorkspaceSession,
    IRoomMembersWorkspaceSession,
    IMemberNameWorkspaceSession,
    ICustomerAccessWorkspaceSession
{
    /// <inheritdoc />
    public WorkspaceConnectionState ConnectionState => WorkspaceConnectionState.Connected;

    /// <inheritdoc />
    public event Action<WorkspaceConnectionState>? ConnectionStateChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action? SessionEnded
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public Task ForgetTokenAsync(CancellationToken ct = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;

    /// <inheritdoc />
    public bool IsLocalDataOpen => true;

    /// <inheritdoc />
    public bool HasAuthenticatedConnection => true;

    /// <inheritdoc />
    public Task<bool> OpenLocalDataAsync(CancellationToken ct = default) => Task.FromResult(true);

    /// <inheritdoc />
    public long? ConnectionProofs => null;

    /// <inheritdoc />
    public void CheckConnectionNow()
    {
    }

    /// <inheritdoc />
    public Task UnregisterPushAsync(CancellationToken ct = default) => Task.CompletedTask;

    /// <inheritdoc />
    public event Action? RateLimited
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<Guid>? RoomMembersChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public async Task<(bool Answered, IReadOnlyList<ConversationMemberItem> Members)> ReloadMembersAsync(Guid roomId, CancellationToken ct = default)
        => (true, await this.LoadMembersAsync(roomId, ct).ConfigureAwait(false));

    /// <inheritdoc />
    public event Action? MemberNamesChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public ChatMessageItem WithMemberName(ChatMessageItem message) => message;

    /// <inheritdoc />
    public ConversationRoomItem WithMemberName(ConversationRoomItem room) => room;

    /// <inheritdoc />
    public ConversationMemberItem WithMemberName(ConversationMemberItem member) => member;

    /// <inheritdoc />
    public bool IsCustomerAccessWithheld => false;

    /// <inheritdoc />
    public event Action<bool>? CustomerAccessChanged
    {
        add { }
        remove { }
    }
}
