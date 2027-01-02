// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>The customer conversations the session holds: their changes, who is assigned and the shared unread marker.</summary>
public interface ICustomerConversationWorkspaceSession
{
    /// <summary>Raised when an omnichannel conversation is created or changed by the server.</summary>
    event Action<ConversationRoomItem>? OmnichannelConversationChanged;

    /// <summary>
    /// Raised once for a conversation whose cached messages a background catch-up after a list sync changed.
    /// </summary>
    event Action<Guid>? OmnichannelMessagesCaughtUp;

    /// <summary>
    /// Raised when the server answered that a conversation no longer exists for the member. Absence from one page of
    /// the conversation list says nothing.
    /// </summary>
    event Action<Guid>? OmnichannelConversationGone;

    /// <summary>Sets or clears the shared manual-unread marker of an omnichannel conversation; the server re-checks the caller's right.</summary>
    Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default);

    /// <summary>
    /// Makes a conversation known that the loaded list may not hold. A held one is returned without a request; any other
    /// is asked for and then raised through <see cref="OmnichannelConversationChanged"/>. <see cref="OpStatus.NotFound"/>
    /// when it can no longer be seen, <see cref="OpStatus.Unavailable"/> without an answer; the room is set only with
    /// <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Replaces the list of organization agents assigned to an omnichannel customer conversation.</summary>
    Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);
}
