// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>One entry of the shared-media Time filter dropdown.</summary>
/// <param name="Range">Time window the option selects.</param>
/// <param name="Label">Localized label.</param>
public sealed record SharedMediaTimeOption(SharedMediaTimeRange Range, string Label);
