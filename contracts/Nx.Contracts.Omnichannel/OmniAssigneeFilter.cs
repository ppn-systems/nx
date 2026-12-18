// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Assignee criterion of a conversation query.
/// </summary>
public enum OmniAssigneeFilter : byte
{
    /// <summary>No assignee filter.</summary>
    Any = 0,
    /// <summary>Assigned to the caller.</summary>
    Me = 1,
    /// <summary>Not assigned to anyone.</summary>
    Unassigned = 2,
    /// <summary>Assigned to a specific member.</summary>
    Member = 3,
}
