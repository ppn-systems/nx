// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>The open follow-up of a contact and the latest finished ones.</summary>
/// <param name="Open">The open one, when there is one.</param>
/// <param name="Finished">The finished ones, the latest first.</param>
public sealed record FollowUpList(FollowUpRecord? Open, IReadOnlyList<FollowUpRecord> Finished);

/// <summary>Result of a follow-up write.</summary>
/// <param name="Status">
/// <see cref="OpStatus.Ok"/>, <see cref="OpStatus.NotFound"/> (unknown, of another organization, or an erased customer),
/// <see cref="OpStatus.Invalid"/> (a group conversation), <see cref="OpStatus.Stale"/> (no longer open at that version) or
/// <see cref="OpStatus.Conflict"/> (<see cref="IFollowUpStore.SetForContactAsync"/> only).
/// </param>
/// <param name="ContactId">The contact whose open follow-up this is about; empty for a refusal that found none.</param>
/// <param name="Open">The open follow-up after the call; after <see cref="OpStatus.Ok"/> or <see cref="OpStatus.Stale"/> only.</param>
public sealed record FollowUpWrite(OpStatus Status, Guid ContactId, FollowUpRecord? Open);

/// <summary>A follow-up whose time came.</summary>
/// <param name="Id">Follow-up id.</param>
/// <param name="DueAt">Its due time.</param>
public readonly record struct DueFollowUp(Guid Id, DateTimeOffset DueAt);

/// <summary>Persistence of follow-ups. Every operation is scoped by <see cref="OrganizationId"/> (fail-closed).</summary>
public interface IFollowUpStore
{
    /// <summary>Reads the open follow-up of a contact and at most <paramref name="finishedLimit"/> finished ones.</summary>
    Task<FollowUpList> ListAsync(OrganizationId organizationId, Guid contactId, int finishedLimit, CancellationToken ct = default);

    /// <summary>Reads a follow-up in any state; <see langword="null"/> when unknown.</summary>
    Task<FollowUpRecord?> GetAsync(OrganizationId organizationId, Guid followUpId, CancellationToken ct = default);

    /// <summary>
    /// Makes the open follow-up of the contact of a direct conversation and cancels the one that was open, in one
    /// transaction.
    /// </summary>
    Task<FollowUpWrite> SetAsync(
        OrganizationId organizationId,
        Guid conversationId,
        FollowUpInput input,
        MemberId createdBy,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Makes the open follow-up of a contact without any conversation and cancels the one that was open, in one
    /// transaction. <see cref="OpStatus.Conflict"/> when the contact has a conversation: the follow-up belongs in it.
    /// </summary>
    Task<FollowUpWrite> SetForContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        FollowUpInput input,
        MemberId createdBy,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Finishes an open follow-up at <paramref name="version"/> and, with <paramref name="following"/>, makes the next one in
    /// its conversation (or that of the finished one) and the same transaction. Nothing is written unless the status is <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<FollowUpWrite> FinishAsync(
        OrganizationId organizationId,
        Guid followUpId,
        int version,
        MemberId by,
        FollowUpInput? following,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Cancels an open follow-up at <paramref name="version"/>.</summary>
    Task<FollowUpWrite> CancelAsync(
        OrganizationId organizationId,
        Guid followUpId,
        int version,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// The open follow-ups due at <paramref name="now"/> that have not fired, oldest first, after
    /// <paramref name="after"/> when given.
    /// </summary>
    Task<IReadOnlyList<DueFollowUp>> ListDueAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        DueFollowUp? after,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Fires one due follow-up: stamps it and, in the same transaction, queues the push for its member. A member who is
    /// not active or may not see the conversation, or without one the contact, gets none. Returns the follow-up only when its member is to be told;
    /// <see langword="null"/> also when it is no longer open and due, so two passes fire it once.
    /// </summary>
    Task<FollowUpRecord?> FireAsync(OrganizationId organizationId, Guid followUpId, DateTimeOffset now, CancellationToken ct = default);
}
