// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Timeline;

/// <summary>
/// Centered date separator pill in the timeline.
/// </summary>
public sealed class DateSeparatorEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="DateSeparatorEntryViewModel"/>.</summary>
    public DateSeparatorEntryViewModel(string entryKey, string label)
        : base(entryKey) => this.Label = label;

    /// <summary>Localized date header text.</summary>
    public string Label { get; }
}
