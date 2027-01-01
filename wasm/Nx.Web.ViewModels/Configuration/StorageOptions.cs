// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Configuration;

/// <summary>The one storage address the portal was deployed with.</summary>
public sealed record StorageOptions
{
    /// <summary>Gets the origin of that address (<c>https://host[:port]</c>), or empty when none is configured.</summary>
    public string Origin { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the configuration could not be read, so that the address is not known.</summary>
    public bool IsUnavailable { get; init; }
}
