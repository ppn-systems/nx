// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Deals;

/// <summary>Outcome of a write of the steps.</summary>
public enum DealStageWriteStatus : byte
{
    /// <summary>Stored.</summary>
    Ok = 0,

    /// <summary>A step is unknown.</summary>
    NotFound = 1,

    /// <summary>Another active step of the pipeline has the same folded name.</summary>
    NameConflict = 2,

    /// <summary>The pipeline already has the most active steps.</summary>
    LimitReached = 3,

    /// <summary>The last active step of a pipeline cannot be archived.</summary>
    LastStage = 4,

    /// <summary>Open deals stand on the step and no step to move them to was named.</summary>
    MoveTargetRequired = 5,

    /// <summary>The step to move to is not another active step, or a new order does not name every active step once.</summary>
    Invalid = 6,

    /// <summary>The actor may not change the pipeline of the step.</summary>
    Forbidden = 7,
}
