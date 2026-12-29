// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Updates;

namespace Nx.Install.Domain;

/// <summary>Installable release package discovered from a release catalog.</summary>
public sealed record ReleasePackage(
    string Version,
    string Channel,
    bool IsPrerelease,
    string ReleaseNotesUrl,
    ReleaseArtifactEntry Artifact);
