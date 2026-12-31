// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;

namespace Nx.UI.Components.Views.Timeline.Polls;

/// <summary>The card of a poll of a platform's group: what was last read, and the button that reads it again.</summary>
public partial class ChannelPollCardView : UserControl
{
    // As wide as the poll card of the internal rooms.
    private const double CardWidth = 340;

    private ChannelPollCardViewModel? _followed;

    /// <summary>Creates the view.</summary>
    public ChannelPollCardView() => this.InitializeComponent();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = Math.Min(availableSize.Width, CardWidth);
        return base.MeasureOverride(availableSize.WithWidth(width)).WithWidth(width);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        this.Follow(this.DataContext as ChannelPollCardViewModel);
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        this.Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null)
        {
            this.Follow(this.DataContext as ChannelPollCardViewModel);
        }
    }

    private void Follow(ChannelPollCardViewModel? card)
    {
        _followed?.ReadState.Changed -= this.OnStateChanged;
        _followed?.ActState?.Changed -= this.OnStateChanged;
        _followed = card;
        if (card is not null)
        {
            card.ReadState.Changed += this.OnStateChanged;
            card.ActState?.Changed += this.OnStateChanged;
            card.Refresh();
        }
    }

    private void OnStateChanged() => _followed?.Refresh();
}
