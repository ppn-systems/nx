// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Deals;

/// <summary>Who works with pipelines, as far as their rights go.</summary>
/// <param name="MemberId">The member.</param>
/// <param name="ManagesAll">They may assign conversations: every pipeline is theirs to use and to change.</param>
/// <param name="OwnsPipelines">They may make and change pipelines of their own.</param>
public readonly record struct DealActor(Guid MemberId, bool ManagesAll, bool OwnsPipelines)
{
    /// <summary>Whether they may change a pipeline owned by <paramref name="ownerMemberId"/>, empty for a shared one, and its steps.</summary>
    public bool MayChange(Guid ownerMemberId) => this.ManagesAll || (this.OwnsPipelines && ownerMemberId == this.MemberId);
}

/// <summary>One pipeline with its steps, as one member sees it.</summary>
public sealed record DealPipelineRecord
{
    /// <summary>Gets the pipeline id.</summary>
    public Guid Id { get; init; }

    /// <summary>Gets the name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the display order.</summary>
    public int SortOrder { get; init; }

    /// <summary>Gets a value indicating whether the pipeline is archived.</summary>
    public bool Archived { get; init; }

    /// <summary>Gets the member it belongs to; empty for a shared one.</summary>
    public Guid OwnerMemberId { get; init; }

    /// <summary>Gets a value indicating whether every member may use a shared one.</summary>
    public bool ForEverybody { get; init; }

    /// <summary>Gets who else may use it; empty when the reader may not change it.</summary>
    public IReadOnlyList<Guid> MemberIds { get; init; } = [];

    /// <summary>Gets a value indicating whether deals the system opens start here.</summary>
    public bool IsDefault { get; init; }

    /// <summary>Gets a value indicating whether the reader may put a customer into it.</summary>
    public bool CanUse { get; init; }

    /// <summary>Gets a value indicating whether the reader may change it.</summary>
    public bool CanChange { get; init; }

    /// <summary>Gets its steps in display order, archived ones last.</summary>
    public IReadOnlyList<DealStageRecord> Stages { get; init; } = [];
}

/// <summary>Every step of an organization and which pipeline is the default, for the realtime event.</summary>
/// <param name="DefaultPipelineId">The default pipeline.</param>
/// <param name="Stages">Every step, archived ones included.</param>
public sealed record DealStageSet(Guid DefaultPipelineId, IReadOnlyList<DealStageRecord> Stages);

/// <summary>What a pipeline is to be.</summary>
/// <param name="PipelineId">The pipeline; empty creates.</param>
/// <param name="Name">Trimmed name.</param>
/// <param name="Personal">On creation: the actor's own.</param>
/// <param name="ForEverybody">Whether every member may use a shared one.</param>
/// <param name="MemberIds">Who may use a shared one that is not for everybody.</param>
public sealed record DealPipelineDraft(Guid PipelineId, string Name, bool Personal, bool ForEverybody, IReadOnlyList<Guid> MemberIds);

/// <summary>Outcome of a write of a pipeline.</summary>
public enum DealPipelineWriteStatus : byte
{
    /// <summary>Stored.</summary>
    Ok = 0,

    /// <summary>The pipeline is unknown.</summary>
    NotFound = 1,

    /// <summary>The actor may not make this change.</summary>
    Forbidden = 2,

    /// <summary>Another active pipeline of the same owner has the same folded name.</summary>
    NameConflict = 3,

    /// <summary>The organization, or the owner, already has the most active pipelines.</summary>
    LimitReached = 4,

    /// <summary>The default pipeline cannot be archived or restricted to members.</summary>
    IsDefault = 5,

    /// <summary>Open deals stand in the pipeline and no step to move them to was named.</summary>
    MoveTargetRequired = 6,

    /// <summary>The step to move to is not an active step of another active pipeline, a member is unknown, or a default that is not a shared pipeline for everybody.</summary>
    Invalid = 7,
}
