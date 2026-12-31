// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Nx.UI.Components.Behaviors;

/// <summary>
/// A menu built from buttons in a flyout. A plain flyout stays open when one of its buttons runs its command, so it
/// would lie over the dialog or the page that the button opens.
/// </summary>
public static class MenuBehavior
{
    /// <summary>
    /// Set on the content of a flyout to close it when any of its buttons is pressed, or on one button to close it for
    /// that one. Not for what a member ticks several of.
    /// </summary>
    public static readonly AttachedProperty<bool> ClosesOnChoiceProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("ClosesOnChoice", typeof(MenuBehavior));

    static MenuBehavior()
        => _ = ClosesOnChoiceProperty.Changed.AddClassHandler<Control>(static (menu, e) =>
        {
            menu.RemoveHandler(Button.ClickEvent, OnChosen);
            if (e.NewValue is true)
            {
                menu.AddHandler(Button.ClickEvent, OnChosen, RoutingStrategies.Bubble, handledEventsToo: true);
            }
        });

    /// <summary>Sets <see cref="ClosesOnChoiceProperty"/>.</summary>
    public static void SetClosesOnChoice(Control element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        _ = element.SetValue(ClosesOnChoiceProperty, value);
    }

    // The click comes before the button's command: the command still runs, and what it opens finds the focus on the
    // button of the menu, which is where the focus goes back to. The menu itself goes after the command.
    private static void OnChosen(object? sender, RoutedEventArgs e)
    {
        Visual? node = sender as Visual;
        while (node is not null and not (OverlayPopupHost or PopupRoot))
        {
            node = node.GetVisualParent();
        }

        if ((node as StyledElement)?.Parent is not Popup popup)
        {
            return;
        }

        Button? opener = popup.PlacementTarget as Button;
        _ = opener?.Focus();
        Dispatcher.UIThread.Post(() =>
        {
            if (opener?.Flyout is { } flyout)
            {
                flyout.Hide();
            }
            else
            {
                popup.IsOpen = false;
            }
        });
    }
}
