// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Segregated persistence port for pinning and unpinning room messages.
/// </summary>
public interface IMessagePinStore
{
    /// <summary>Pins or unpins a message in <paramref name="roomId"/> and allocates a new <c>mod_seq</c>; <see langword="null"/> when there is no such message to pin.</summary>
    Task<MessagePinResult?> SetMessagePinnedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool isPinned,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
