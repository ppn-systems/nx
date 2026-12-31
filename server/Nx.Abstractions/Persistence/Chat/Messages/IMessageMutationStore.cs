// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Segregated persistence port for editing and recalling room messages. Every effective mutation consumes exactly one room sequence and sets <c>mod_seq</c> to it.
/// </summary>
public interface IMessageMutationStore
{
    /// <summary>
    /// Replaces the body of the actor's own text message. Returns <see cref="MessageMutationStatus.PostForbidden"/> when, under the
    /// room lock, the room or the direct-message policy would refuse a new message from the actor.
    /// </summary>
    Task<MessageMutationResult> EditMessageAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string newBody,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Recalls a message: erases its content and leaves a tombstone row.</summary>
    Task<MessageMutationResult> RecallMessageAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool canRecallOwn,
        bool canRemoveOthers,
        TimeSpan authorWindow,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
