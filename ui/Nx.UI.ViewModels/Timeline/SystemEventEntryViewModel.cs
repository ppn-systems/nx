// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Timeline;

/// <summary>
/// Centered system event chip inside a room timeline.
/// </summary>
public sealed class SystemEventEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="SystemEventEntryViewModel"/>.</summary>
    public SystemEventEntryViewModel(string entryKey, string text, string timestampText)
        : base(entryKey)
    {
        this.Text = text;
        this.TimestampText = timestampText;
    }

    /// <summary>System event description.</summary>
    public string Text { get; }

    /// <summary>Formatted clock time.</summary>
    public string TimestampText { get; }
}
