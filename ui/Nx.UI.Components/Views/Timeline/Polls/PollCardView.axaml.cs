// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;

namespace Nx.UI.Components.Views.Timeline.Polls;

/// <summary>
/// The poll of a message row: options, counts, the member's choice and who voted. It keeps the keyboard focus on the
/// same option when the row is built again for a new state of the poll.
/// </summary>
public partial class PollCardView : UserControl
{
    // As wide as a phone bubble allows and never wider than this, so a change of the counts moves nothing.
    private const double CardWidth = 340;

    private PollCardViewModel? _followed;

    /// <summary>Creates the view.</summary>
    public PollCardView()
    {
        this.InitializeComponent();
        this.AddHandler(GotFocusEvent, this.OnOptionGotFocus);
        this.AddHandler(LostFocusEvent, this.OnOptionLostFocus);
    }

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
        this.Follow(this.DataContext as PollCardViewModel);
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
            this.Follow(this.DataContext as PollCardViewModel);
        }
    }

    private void Follow(PollCardViewModel? card)
    {
        _followed?.VoteState.Changed -= this.OnVoteChanged;
        _followed = card;
        if (card is null)
        {
            return;
        }

        card.VoteState.Changed += this.OnVoteChanged;
        card.Refresh();
        if (card.VoteState.FocusedOption is not null)
        {
            Dispatcher.UIThread.Post(this.RestoreFocus, DispatcherPriority.Loaded);
        }
    }

    private void OnVoteChanged() => _followed?.Refresh();

    private void OnOptionGotFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { DataContext: PollOptionViewModel option } && _followed is { } card)
        {
            card.VoteState.FocusedOption = option.Index;
        }
    }

    // A button that left the tree lost the focus with its row; one still here lost it to where the member went.
    private void OnOptionLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { DataContext: PollOptionViewModel } button
            && TopLevel.GetTopLevel(button) is not null
            && _followed is { } card
            && card.Options.Contains(button.DataContext))
        {
            card.VoteState.FocusedOption = null;
        }
    }

    // Only when nothing else took the focus meanwhile.
    private void RestoreFocus()
    {
        if (_followed?.VoteState.FocusedOption is not { } index
            || TopLevel.GetTopLevel(this) is not { } window
            || (window.FocusManager?.GetFocusedElement() is Control held && held.IsAttachedToVisualTree() && held is not TopLevel))
        {
            return;
        }

        _ = this.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.DataContext is PollOptionViewModel option && option.Index == index)?
            .Focus(NavigationMethod.Tab);
    }
}
