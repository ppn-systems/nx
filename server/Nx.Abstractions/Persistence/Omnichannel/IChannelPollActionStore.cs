// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>How a reservation of a poll act ended.</summary>
public enum ChannelPollReservationOutcome
{
    /// <summary>Row, command and audit row were written.</summary>
    Reserved,

    /// <summary>The same request of the same member was stored before; nothing was written.</summary>
    Duplicate,

    /// <summary>Another act on the poll, or another create in the group, is pending.</summary>
    Busy,

    /// <summary>A limit or a pause refuses it.</summary>
    Limited,

    /// <summary>The poll changed since the agent saw it.</summary>
    Stale,

    /// <summary>The account, conversation or poll is not there.</summary>
    NotFound,
}

/// <summary>What a reservation did.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Refusal">The refusal code, for <see cref="ChannelPollReservationOutcome.Limited"/>.</param>
public readonly record struct ChannelPollReservation(ChannelPollReservationOutcome Outcome, string? Refusal = null);

/// <summary>The ledger of votes, ends and creates of channel polls.</summary>
public interface IChannelPollActionStore
{
    /// <summary>
    /// Writes the row, its connector command and its audit row in one transaction behind a lock of the account, when no limit,
    /// pause or pending act stands against it and, for a vote, the poll still has <paramref name="expectedVersion"/>.
    /// </summary>
    Task<ChannelPollReservation> ReserveAsync(
        ChannelPollActionRecord row,
        ConnectorCommandRecord command,
        AuditLogEntry audit,
        int? expectedVersion,
        CancellationToken ct = default);

    /// <summary>The act a member asked for under a request id, or <see langword="null"/>.</summary>
    Task<ChannelPollActionRecord?> GetByClientRequestAsync(OrganizationId organizationId, MemberId memberId, Guid clientRequestId, CancellationToken ct = default);

    /// <summary>One act, or <see langword="null"/>.</summary>
    Task<ChannelPollActionRecord?> GetAsync(OrganizationId organizationId, Guid id, CancellationToken ct = default);

    /// <summary>Whether an act on the poll ended as unknown at or after <paramref name="since"/>.</summary>
    Task<bool> HasUnknownActAsync(OrganizationId organizationId, Guid conversationId, long pollSeq, DateTimeOffset since, CancellationToken ct = default);

    /// <summary>
    /// Notes that the act is about to leave, while it is still pending and was not noted before.
    /// </summary>
    /// <returns><see langword="false"/> when the caller must not act.</returns>
    Task<bool> MarkStartedAsync(OrganizationId organizationId, Guid id, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Stores how a pending act ended. A later clear answer (done, refused, blocked) replaces "unknown", and nothing else
    /// is replaced. A create that answered with a poll id names its member on the poll, under the conversation's lock.
    /// </summary>
    Task<bool> FinishAsync(
        OrganizationId organizationId,
        Guid id,
        ChannelPollActionStatus status,
        long? providerPollId,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Ends the pending acts older than <paramref name="createdBefore"/>, or the one of <paramref name="id"/>: "expired" when
    /// nothing left, otherwise "unknown". The same transaction ends their commands and overwrites what the commands held.
    /// </summary>
    /// <returns>How many acts ended.</returns>
    Task<int> ExpireAsync(OrganizationId organizationId, Guid? id, DateTimeOffset createdBefore, DateTimeOffset now, CancellationToken ct = default);
}
