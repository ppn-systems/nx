// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>Immutable copy of one step of the deals.</summary>
public sealed record DealStageSnapshot(
    Guid StageId,
    string Name,
    uint ColorArgb,
    int SortOrder,
    bool IsArchived,
    Guid PipelineId);

/// <summary>Immutable copy of one pipeline of deals.</summary>
/// <param name="PipelineId">Pipeline identifier.</param>
/// <param name="Name">Pipeline name.</param>
/// <param name="SortOrder">Display order.</param>
/// <param name="IsArchived">Whether it is archived.</param>
/// <param name="OwnerMemberId">Member it belongs to; empty = a shared one.</param>
/// <param name="ForEverybody">Whether every member may use a shared one.</param>
/// <param name="MemberIds">Who else may use it; empty when the caller may not change it.</param>
/// <param name="IsDefault">Whether deals the system opens start here.</param>
/// <param name="CanUse">Whether the caller may put a customer into it.</param>
/// <param name="CanChange">Whether the caller may change it and its steps.</param>
/// <param name="Stages">Its steps in display order, archived ones last.</param>
public sealed record DealPipelineSnapshot(
    Guid PipelineId,
    string Name,
    int SortOrder,
    bool IsArchived,
    Guid OwnerMemberId,
    bool ForEverybody,
    IReadOnlyList<Guid> MemberIds,
    bool IsDefault,
    bool CanUse,
    bool CanChange,
    IReadOnlyList<DealStageSnapshot> Stages);

/// <summary>What a pipeline is to be.</summary>
/// <param name="PipelineId">Pipeline to change; empty creates.</param>
/// <param name="Name">Pipeline name.</param>
/// <param name="Personal">On creation: the caller's own instead of a shared one.</param>
/// <param name="ForEverybody">Whether every member may use a shared one.</param>
/// <param name="MemberIds">Who may use a shared one that is not for everybody.</param>
public sealed record DealPipelineDraft(
    Guid PipelineId,
    string Name,
    bool Personal,
    bool ForEverybody,
    IReadOnlyList<Guid> MemberIds);

/// <summary>Client outcome of <c>ListDealPipelines</c>.</summary>
public sealed record ListDealPipelinesOutcome(OpStatus Status, IReadOnlyList<DealPipelineSnapshot> Pipelines)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>UpsertDealPipeline</c>.</summary>
public sealed record UpsertDealPipelineOutcome(OpStatus Status, Guid PipelineId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Immutable copy of one deal.</summary>
/// <param name="DealId">Deal identifier.</param>
/// <param name="ContactId">Contact the deal belongs to.</param>
/// <param name="StageId">Step the deal stands on.</param>
/// <param name="Need">What the customer needs.</param>
/// <param name="Amount">Amount in whole đồng; <see langword="null"/> when none was entered.</param>
/// <param name="Outcome">Open, won or lost.</param>
/// <param name="LostReason">Why the deal was lost.</param>
/// <param name="OpenedByMemberId">Member who opened it; <see cref="Guid.Empty"/> = the system.</param>
/// <param name="ChannelAccountId">Channel account the deal began on.</param>
/// <param name="OpenedAtUnixMs">When it was opened.</param>
/// <param name="ChangedAtUnixMs">When it was last changed.</param>
/// <param name="ClosedAtUnixMs">When it was closed; 0 while open.</param>
/// <param name="ClosedByMemberId">Member who closed it.</param>
/// <param name="Version">Version every write of the deal names.</param>
public sealed record DealSnapshot(
    Guid DealId,
    Guid ContactId,
    Guid StageId,
    string Need,
    long? Amount,
    DealOutcome Outcome,
    DealLostReason LostReason,
    Guid OpenedByMemberId,
    Guid ChannelAccountId,
    long OpenedAtUnixMs,
    long ChangedAtUnixMs,
    long ClosedAtUnixMs,
    Guid ClosedByMemberId,
    long Version);

/// <summary>Client outcome of <c>ListDealStages</c>.</summary>
public sealed record ListDealStagesOutcome(OpStatus Status, IReadOnlyList<DealStageSnapshot> Stages)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>UpsertDealStage</c>.</summary>
public sealed record UpsertDealStageOutcome(OpStatus Status, Guid StageId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>GetContactDeals</c>: the open deal, if any, then closed deals newest first.</summary>
public sealed record ContactDealsOutcome(OpStatus Status, IReadOnlyList<DealSnapshot> Deals)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of one write of a deal.</summary>
/// <param name="Status"><see cref="OpStatus.Stale"/> when the write was based on an older version.</param>
/// <param name="Deal">
/// The deal after the write; when the write was refused as stale, the current deal; when it was refused because the contact
/// already has an open deal, that one; otherwise <see langword="null"/>.
/// </param>
public sealed record DealWriteOutcome(OpStatus Status, DealSnapshot? Deal)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
