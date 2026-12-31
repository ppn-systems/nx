// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Timeline;

namespace Nx.UI.Components.Views.Shell;

/// <summary>
/// The content of the app ends where the on-screen keyboard begins, on every screen. The platform only says where the
/// keyboard is; nothing is said on a desktop, so nothing changes there.
/// </summary>
public sealed partial class AppShellView
{
    private Rect _keyboard;

    /// <summary>
    /// Takes the area the on-screen keyboard covers, in the coordinates of this view, which fills its window; the empty
    /// rectangle when there is none.
    /// </summary>
    public void CoverWithKeyboard(Rect keyboard)
    {
        _keyboard = keyboard;
        this.ApplyKeyboardLift();
    }

    // Measured from the view and its safe area only, neither of which the lift changes.
    private void ApplyKeyboardLift()
    {
        double lift = KeyboardLift.Of(this.Bounds.Height - this.Padding.Bottom, this.Bounds.Height, _keyboard);
        if (Math.Abs(lift - ShellContent.Margin.Bottom) < 0.5)
        {
            return;
        }

        // Asked before the layout changes: afterwards the list no longer stands at its end.
        foreach (Visual visual in this.GetVisualDescendants())
        {
            if (visual is ConversationTimelineView conversation)
            {
                conversation.HoldTheEnd();
            }
        }

        ShellContent.Margin = new Thickness(0, 0, 0, lift);
        if (lift > 0)
        {
            this.ShowFocusedFieldOnceLaidOut();
        }
    }

    // A field in a scrolling page can now be below the part that is left.
    private void ShowFocusedFieldOnceLaidOut()
        => Dispatcher.UIThread.Post(this.ShowFocusedField, DispatcherPriority.Background);

    private void ShowFocusedField()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox field && this.IsVisualAncestorOf(field))
        {
            field.BringIntoView();
        }
    }
}
