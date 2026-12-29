// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.Socket.Omnichannel;

/// <summary>Immutable copy of one step of the deals.</summary>
public sealed record DealStageSnapshot(
    Guid StageId,
    string Name,
    uint ColorArgb,
    int SortOrder,
    bool IsArchived);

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
