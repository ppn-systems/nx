// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.Services;

/// <summary>
/// Build identifier of the running portal (<c>nx-build</c> meta tag; <c>dev</c> for local builds).
/// </summary>
internal sealed class BuildInfo
{
    /// <summary>Gets or sets the build id.</summary>
    public string Id { get; set; } = "dev";
}
