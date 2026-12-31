// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>
/// Centered date separator pill in the timeline.
/// </summary>
public sealed class DateSeparatorEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="DateSeparatorEntryViewModel"/>.</summary>
    public DateSeparatorEntryViewModel(string label) => this.Label = label;

    /// <summary>Localized date header text.</summary>
    public string Label { get; }
}
