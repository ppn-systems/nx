// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Domain;

/// <summary>User-confirmed interactive installation choices selected before download begins.</summary>
public sealed record InstallSelection(
    string TargetVersion,
    string InstallDir,
    bool MachineScope);
