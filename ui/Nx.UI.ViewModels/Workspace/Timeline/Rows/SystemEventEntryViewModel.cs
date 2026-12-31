// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>
/// Centered system event chip inside a room timeline.
/// </summary>
public sealed class SystemEventEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="SystemEventEntryViewModel"/>.</summary>
    public SystemEventEntryViewModel(string text, string timestampText)
    {
        this.Text = text;
        this.TimestampText = timestampText;
        this.AccessibleName = text + " · " + timestampText;
    }

    /// <summary>System event description.</summary>
    public string Text { get; }

    /// <summary>Formatted clock time.</summary>
    public string TimestampText { get; }

    /// <summary>The line as a screen reader says it.</summary>
    public string AccessibleName { get; }
}
