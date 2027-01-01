// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;

namespace Nx.UI.Core.Omnichannel;

/// <summary>One step of the organization's deals.</summary>
/// <param name="StageId">Step identifier.</param>
/// <param name="Name">Name the organization gave it.</param>
/// <param name="ColorArgb">Colour the organization gave it.</param>
/// <param name="SortOrder">Place among the steps.</param>
/// <param name="IsArchived">An archived step takes no new deal.</param>
public sealed record CustomerDealStage(Guid StageId, string Name, uint ColorArgb, int SortOrder, bool IsArchived);

/// <summary>One pipeline of deals: an order of steps of its own.</summary>
/// <param name="PipelineId">Pipeline identifier.</param>
/// <param name="Name">Name of the pipeline.</param>
/// <param name="SortOrder">Place among those of the same owner.</param>
/// <param name="IsArchived">An archived pipeline takes no new deal; its steps are not archived themselves.</param>
/// <param name="OwnerMemberId">Member it belongs to; <see cref="Guid.Empty"/> = a shared one.</param>
/// <param name="IsDefault">Whether deals start here when nothing else is said.</param>
/// <param name="CanUse">Whether the member may put a customer into it.</param>
/// <param name="Stages">Its steps.</param>
public sealed record CustomerPipeline(
    Guid PipelineId,
    string Name,
    int SortOrder,
    bool IsArchived,
    Guid OwnerMemberId,
    bool IsDefault,
    bool CanUse,
    IReadOnlyList<CustomerDealStage> Stages);

/// <summary>One deal of a customer.</summary>
/// <param name="DealId">Deal identifier.</param>
/// <param name="ContactId">Customer it belongs to.</param>
/// <param name="StageId">Step it stands on.</param>
/// <param name="Need">What the customer needs; empty when nobody wrote it.</param>
/// <param name="Amount">Whole đồng; <see langword="null"/> when none was entered.</param>
/// <param name="Outcome">Open, won or lost.</param>
/// <param name="LostReason">Why it was lost.</param>
/// <param name="ClosedAtUtc">When it was closed; <see langword="null"/> while open.</param>
/// <param name="Version">Version every write of the deal names.</param>
public sealed record CustomerDeal(
    Guid DealId,
    Guid ContactId,
    Guid StageId,
    string Need,
    long? Amount,
    DealOutcome Outcome,
    DealLostReason LostReason,
    DateTimeOffset? ClosedAtUtc,
    long Version);

/// <summary>The next or a finished task of an agent about a customer.</summary>
/// <param name="TaskId">Task identifier.</param>
/// <param name="ContactId">Customer it belongs to.</param>
/// <param name="ConversationId">Conversation it was made in.</param>
/// <param name="Kind">What the agent means to do.</param>
/// <param name="Note">The agent's note; empty when there is none.</param>
/// <param name="DueAtUtc">When it is due.</param>
/// <param name="Version">Version a finish names.</param>
/// <param name="DoneAtUtc">When it was finished; <see langword="null"/> while open.</param>
public sealed record CustomerTask(
    Guid TaskId,
    Guid ContactId,
    Guid ConversationId,
    FollowUpKind Kind,
    string Note,
    DateTimeOffset DueAtUtc,
    int Version,
    DateTimeOffset? DoneAtUtc)
{
    /// <summary>Member the task is for; <see cref="Guid.Empty"/> when not known.</summary>
    public Guid MemberId { get; init; }
}

/// <summary>A task to set.</summary>
/// <param name="Kind">What the agent means to do.</param>
/// <param name="Note">Note; empty when there is none.</param>
/// <param name="DueAtUtc">When it is due.</param>
/// <param name="MemberId">Member it is for; <see cref="Guid.Empty"/> = the caller.</param>
public sealed record CustomerTaskDraft(FollowUpKind Kind, string Note, DateTimeOffset DueAtUtc, Guid MemberId);

/// <summary>The answer to one write of a deal.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Deal">The deal the server holds, also with a refusal that names it.</param>
public sealed record CustomerDealWriteOutcome(OpStatus Status, CustomerDeal? Deal);

/// <summary>The answer to a set or a finish of a task.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Open">The open task of the customer now.</param>
public sealed record CustomerTaskWriteOutcome(OpStatus Status, CustomerTask? Open);

/// <summary>The deals of a customer: the open one, if any, then closed ones newest first.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Deals">The deals.</param>
public sealed record CustomerDeals(OpStatus Status, IReadOnlyList<CustomerDeal> Deals);

/// <summary>The tasks of a customer.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Open">The open task.</param>
/// <param name="Finished">The latest finished ones.</param>
public sealed record CustomerTasks(OpStatus Status, CustomerTask? Open, IReadOnlyList<CustomerTask> Finished);
