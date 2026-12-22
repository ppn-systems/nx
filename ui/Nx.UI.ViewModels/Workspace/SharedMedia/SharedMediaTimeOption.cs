// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>One entry of the shared-media Time filter dropdown.</summary>
/// <param name="Range">Time window the option selects.</param>
/// <param name="Label">Localized label.</param>
public sealed record SharedMediaTimeOption(SharedMediaTimeRange Range, string Label);
