// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Abstractions.Omnichannel;

/// <summary>A follow-up as a client asks for it; checked by the service.</summary>
/// <param name="Kind">What the agent means to do.</param>
/// <param name="Note">Note; empty = none.</param>
/// <param name="DueAtUnixMs">The due instant.</param>
/// <param name="MemberId">The member it is for; empty = the caller.</param>
public sealed record FollowUpRequest(FollowUpKind Kind, string Note, long DueAtUnixMs, Guid MemberId);

/// <summary>Outcome of a read.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Open">The open follow-up.</param>
/// <param name="Finished">The latest finished ones.</param>
public sealed record FollowUpListResult(OpStatus Status, FollowUpRecord? Open, IReadOnlyList<FollowUpRecord> Finished);

/// <summary>Outcome of a set or a finish.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Open">The open follow-up of the customer after the call.</param>
public sealed record FollowUpResult(OpStatus Status, FollowUpRecord? Open);

/// <summary>Follow-ups of customers: permission, visibility and publishing around <c>IFollowUpStore</c>.</summary>
public interface IFollowUpService
{
    /// <summary>Reads the follow-ups of a contact the caller may see.</summary>
    Task<FollowUpListResult> GetAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>Sets the follow-up of the customer of a conversation.</summary>
    Task<FollowUpResult> SetAsync(RequestContext context, Guid conversationId, FollowUpRequest request, CancellationToken ct = default);

    /// <summary>
    /// Sets the follow-up of a customer named alone. It is made in a conversation of theirs when they have one; without one it
    /// can only be for the member who added them or for one who may assign conversations.
    /// </summary>
    Task<FollowUpResult> SetForContactAsync(RequestContext context, Guid contactId, FollowUpRequest request, CancellationToken ct = default);

    /// <summary>Finishes a follow-up, optionally with the next one.</summary>
    Task<FollowUpResult> FinishAsync(RequestContext context, Guid followUpId, int version, FollowUpRequest? following, CancellationToken ct = default);

    /// <summary>Cancels a follow-up.</summary>
    Task<OpStatus> CancelAsync(RequestContext context, Guid followUpId, int version, CancellationToken ct = default);
}
