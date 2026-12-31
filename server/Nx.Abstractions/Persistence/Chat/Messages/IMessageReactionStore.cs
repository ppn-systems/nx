// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Sequenced persistence of per-member message reactions. An effective change consumes one room sequence and sets the message modification sequence.
/// </summary>
public interface IMessageReactionStore
{
    /// <summary>Sets or replaces the actor's single reaction on a message.</summary>
    Task<MessageReactionResult> SetReactionAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string canonicalEmoji,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Removes the actor's reaction from a message; no reaction is a no-op.</summary>
    Task<MessageReactionResult> RemoveReactionAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
