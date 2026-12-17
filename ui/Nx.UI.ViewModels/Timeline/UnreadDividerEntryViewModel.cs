// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Timeline;

/// <summary>
/// Unread messages divider rendered above the first unread message in a room.
/// </summary>
public sealed class UnreadDividerEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="UnreadDividerEntryViewModel"/>.</summary>
    public UnreadDividerEntryViewModel(string entryKey, string label)
        : base(entryKey) => this.Label = label;

    /// <summary>Localized divider text.</summary>
    public string Label { get; }
}
