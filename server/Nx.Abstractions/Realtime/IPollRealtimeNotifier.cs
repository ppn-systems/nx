// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Realtime;

/// <summary>Pushes of a poll's counts. Best effort: a client that misses one asks for its polls again.</summary>
public interface IPollRealtimeNotifier
{
    /// <summary>Pushes the counts to the room, leaving out every member named in <paramref name="hiddenFrom"/>.</summary>
    Task PublishPollChangedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        PollRecord poll,
        MessageHiddenMembers hiddenFrom,
        CancellationToken ct = default);

    /// <summary>Pushes the voter's own choice to the voter's other connections.</summary>
    Task PublishOwnPollVoteAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        MessageId messageId,
        PollRecord poll,
        ulong excludeConnectionKey,
        CancellationToken ct = default);
}
