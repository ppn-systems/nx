// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Domain;

/// <summary>Structured progress update emitted by installer use cases.</summary>
public readonly record struct InstallProgress(string StatusText, double Progress, string DetailText = "");
