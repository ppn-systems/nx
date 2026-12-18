// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel;

/// <summary>Immutable copy of one omnichannel conversation tag.</summary>
public sealed record OmniTagSnapshot(
    Guid TagId,
    string Name,
    uint ColorArgb,
    int SortOrder,
    bool IsArchived);

/// <summary>Client outcome of <c>ListTags</c>.</summary>
public sealed record ListOmniTagsOutcome(OpStatus Status, IReadOnlyList<OmniTagSnapshot> Tags)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>UpsertTag</c>.</summary>
public sealed record UpsertOmniTagOutcome(OpStatus Status, Guid TagId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
