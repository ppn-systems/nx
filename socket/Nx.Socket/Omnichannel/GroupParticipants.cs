// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel;

/// <summary>Client snapshot of one person who has written in a group conversation.</summary>
public sealed record GroupParticipantSnapshot(string ProviderUserId, string DisplayName, long LastMessageAtUnixMs);

/// <summary>Client outcome of <c>GetGroupParticipants</c>.</summary>
public sealed record GroupParticipantsOutcome(
    OpStatus Status,
    Guid ConversationId,
    int GroupMemberCount,
    bool Truncated,
    IReadOnlyList<GroupParticipantSnapshot> Participants)
{
    /// <summary>Gets a value indicating whether the read succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
