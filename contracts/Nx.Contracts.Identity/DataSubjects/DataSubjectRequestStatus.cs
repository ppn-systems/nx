// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.DataSubjects;

/// <summary>Lifecycle state of a data-subject request.</summary>
public enum DataSubjectRequestStatus : byte
{
    /// <summary>Waiting for the worker.</summary>
    Queued = 1,

    /// <summary>Claimed by the worker.</summary>
    Running = 2,

    /// <summary>Export is ready or erasure is done.</summary>
    Completed = 3,

    /// <summary>Gave up after repeated failures.</summary>
    Failed = 4,

    /// <summary>The export object was deleted after its retention window.</summary>
    Expired = 5,

    /// <summary>Erasure refused because the organization is under legal hold.</summary>
    Blocked = 6,
}
