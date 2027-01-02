// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>Hover actions of one message: quote, forward and the more menu.</summary>
public sealed partial class MessageActionsBar : StackPanel
{
    /// <summary>Initializes a new <see cref="MessageActionsBar"/>.</summary>
    public MessageActionsBar()
    {
        this.InitializeComponent();
        Flyout menu = (Flyout)MoreButton.Flyout!;
        // The menu belongs to the message it was opened on. The list is made for an open menu only, never for a row
        // that scrolls by.
        Guid openedOn = default;
        menu.Opening += (_, _) =>
        {
            MessageEntryViewModel? row = this.DataContext as MessageEntryViewModel;
            openedOn = row?.MessageId ?? default;
            this.ShowMenuActions(row);
        };
        this.DataContextChanged += (_, _) =>
        {
            if (!menu.IsOpen)
            {
                return;
            }

            if (this.DataContext is MessageEntryViewModel { HasMessageActions: true } row && row.MessageId == openedOn)
            {
                this.ShowMenuActions(row);
            }
            else
            {
                menu.Hide();
            }
        };
        menu.Closed += (_, _) =>
        {
            this.ShowMenuActions(null);
            TouchActions.IsVisible = false;
            MenuCard.Classes.Set("touch", false);
        };

        // A plain Flyout stays open when a child button runs its command; close it once the item is picked.
        ((Control)menu.Content!).AddHandler(
            Button.ClickEvent,
            (_, _) => Dispatcher.UIThread.Post(menu.Hide),
            RoutingStrategies.Bubble,
            handledEventsToo: true);
    }

    private void ShowMenuActions(MessageEntryViewModel? row)
        => MessageMenuItemView.Show(MenuActions, MenuTakeAway, row, onPhone: false);

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(StackPanel);

    /// <summary>
    /// Opens the menu at <paramref name="anchor"/> with what the hover buttons offer a pointer, with targets large
    /// enough for a finger when <paramref name="byFinger"/> is set; in a narrow layout the sheet opens instead. False
    /// when the message has no actions.
    /// </summary>
    public bool ShowBubbleMenu(Control anchor, bool byFinger)
    {
        if (this.DataContext is not MessageEntryViewModel { HasMessageActions: true } row)
        {
            return false;
        }

        // A narrow layout has a sheet, which the workspace hosts over everything, in place of a menu beside the bubble.
        if (anchor.GetVisualAncestors().OfType<Control>().Select(static c => c.DataContext).OfType<WorkspaceViewModel>().FirstOrDefault()
            is { Navigation.IsCompactLayout: true } workspace)
        {
            workspace.MessageTimeline.ActionSheet.Open(row);
            return true;
        }

        FlyoutBase menu = MoreButton.Flyout!;
        // A platform may follow a hold with its own context request.
        if (!menu.IsOpen)
        {
            TouchActions.IsVisible = true;
            MenuCard.Classes.Set("touch", byFinger);
            menu.ShowAt(anchor);
        }

        return true;
    }

    /// <summary>Side of the more button the menu opens toward.</summary>
    public PlacementMode MenuPlacement
    {
        get => ((Flyout)MoreButton.Flyout!).Placement;
        set => ((Flyout)MoreButton.Flyout!).Placement = value;
    }
}
