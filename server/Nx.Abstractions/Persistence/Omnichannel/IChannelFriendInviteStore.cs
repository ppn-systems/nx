// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port of the answers to received friend requests. Every method takes <see cref="OrganizationId"/> first and
/// runs under forced row-level security. Locks are taken in the order conversation, ledger, card.
/// </summary>
public interface IChannelFriendInviteStore
{
    /// <summary>
    /// Reserves one answer: the card moves to accepting or declining and the ledger row, the connector command and the audit
    /// row are written with it, or nothing is.
    /// </summary>
    /// <param name="row">The ledger row of kind accept or decline; its conversation and sequence name the card.</param>
    /// <param name="command">The connector command; its id is the row's id.</param>
    /// <param name="audit">The audit row.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ChannelFriendAnswerReservation> ReserveAsync(
        ChannelFriendRequestRecord row,
        ConnectorCommandRecord command,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>Closes a waiting card whose last answer left a note, without asking the provider.</summary>
    Task<ChannelFriendAnswerReservation> DismissAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        AuditLogEntry audit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Marks the answer as being sent, once. The provider may be asked only on <see cref="ChannelFriendAnswerStart.Marked"/>.
    /// </summary>
    Task<ChannelFriendAnswerStart> MarkStartedAsync(OrganizationId organizationId, Guid requestId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Writes the outcome of an answer. The ledger row is written while it is pending, and after it expired only for a
    /// success or a block. The card changes only while it is open: a success closes it, anything else gives it back only when
    /// it still names this answer.
    /// </summary>
    Task RecordAsync(
        OrganizationId organizationId,
        Guid requestId,
        ChannelFriendAnswerOutcome outcome,
        string? errorCode,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Whether the person with this provider user id has an open card on the account.</summary>
    Task<bool> HasOpenCardAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, CancellationToken ct = default);
}
