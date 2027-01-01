// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>Immutable copy of one omnichannel conversation tag.</summary>
public sealed record TagSnapshot(
    Guid TagId,
    string Name,
    uint ColorArgb,
    int SortOrder,
    bool IsArchived);

/// <summary>Client outcome of <c>ListTags</c>.</summary>
public sealed record ListTagsOutcome(OpStatus Status, IReadOnlyList<TagSnapshot> Tags)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>UpsertTag</c>.</summary>
public sealed record UpsertTagOutcome(OpStatus Status, Guid TagId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
