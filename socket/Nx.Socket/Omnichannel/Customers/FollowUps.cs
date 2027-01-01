// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FollowUps;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>Immutable copy of a follow-up.</summary>
/// <param name="FollowUpId">Follow-up identifier.</param>
/// <param name="ContactId">Contact it belongs to.</param>
/// <param name="ConversationId">Conversation it was made in.</param>
/// <param name="Kind">What the agent means to do.</param>
/// <param name="Note">The agent's note; empty when there is none.</param>
/// <param name="DueAtUnixMs">When it is due.</param>
/// <param name="MemberId">Member it is for.</param>
/// <param name="CreatedByMemberId">Member who made it.</param>
/// <param name="CreatedAtUnixMs">When it was made.</param>
/// <param name="Version">Version to send back with a finish or a cancel.</param>
/// <param name="DoneAtUnixMs">When it was finished; 0 = open.</param>
/// <param name="DoneByMemberId">Member who finished it; empty = open.</param>
public sealed record FollowUpSnapshot(
    Guid FollowUpId,
    Guid ContactId,
    Guid ConversationId,
    FollowUpKind Kind,
    string Note,
    long DueAtUnixMs,
    Guid MemberId,
    Guid CreatedByMemberId,
    long CreatedAtUnixMs,
    int Version,
    long DoneAtUnixMs,
    Guid DoneByMemberId);

/// <summary>A follow-up to set: its kind, note, due instant and member (empty = the caller).</summary>
/// <param name="Kind">What the agent means to do.</param>
/// <param name="Note">Note, at most 200 characters; empty = none.</param>
/// <param name="DueAtUnixMs">An instant in Unix milliseconds, from now to two years ahead.</param>
/// <param name="MemberId">Member it is for; <see cref="Guid.Empty"/> = the caller.</param>
public sealed record FollowUpDraft(FollowUpKind Kind, string Note, long DueAtUnixMs, Guid MemberId = default);

/// <summary>Client outcome of <c>GetFollowUps</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Open">The open follow-up, when there is one.</param>
/// <param name="Finished">The latest finished ones.</param>
public sealed record GetFollowUpsOutcome(OpStatus Status, FollowUpSnapshot? Open, IReadOnlyList<FollowUpSnapshot> Finished)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of a set (the follow-up that was made) or a finish (the open one now).</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Open">The open follow-up of the customer, when there is one.</param>
public sealed record FollowUpOutcome(OpStatus Status, FollowUpSnapshot? Open)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>The open follow-up of a contact changed.</summary>
/// <param name="ContactId">Contact identifier.</param>
/// <param name="Open">The open follow-up now; <see langword="null"/> when there is none.</param>
public sealed record FollowUpChange(Guid ContactId, FollowUpSnapshot? Open);
