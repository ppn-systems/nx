// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Install.Domain;

/// <summary>Domain exception indicating that the version asked for by name is not among the offered releases.</summary>
internal sealed class ReleaseVersionNotFoundException(string version)
    : InvalidOperationException($"Release version '{version}' is not offered.")
{
    public string Version { get; } = version;
}
