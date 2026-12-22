// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Unread messages divider rendered above the first unread message in a room.
/// </summary>
public sealed class UnreadDividerEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="UnreadDividerEntryViewModel"/>.</summary>
    public UnreadDividerEntryViewModel(string label) => this.Label = label;

    /// <summary>Localized divider text.</summary>
    public string Label { get; }
}
