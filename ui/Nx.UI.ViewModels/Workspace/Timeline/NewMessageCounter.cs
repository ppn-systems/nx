// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.ComponentModel;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Where the reader is and how many messages arrived below them.</summary>
internal sealed partial class NewMessageCounter : ObservableObject
{
    /// <summary>True when the timeline viewport is near the bottom.</summary>
    [ObservableProperty]
    public partial bool IsAtBottom { get; set; } = true;

    /// <summary>Messages of others received while the reader was scrolled up.</summary>
    [ObservableProperty]
    public partial int Count { get; set; }

    /// <summary>Records the scroll position; reaching the bottom clears the count.</summary>
    public void UpdateScroll(bool isAtBottom)
    {
        this.IsAtBottom = isAtBottom;
        if (isAtBottom)
        {
            this.Count = 0;
        }
    }

    /// <summary>Records an arrived message; true when the view should follow it to the bottom.</summary>
    public bool Arrive(bool isMine)
    {
        if (!this.IsAtBottom && !isMine)
        {
            this.Count++;
        }

        return this.IsAtBottom;
    }
}
