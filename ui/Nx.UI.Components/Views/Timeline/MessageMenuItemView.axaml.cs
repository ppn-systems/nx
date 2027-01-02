// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>One line of the menu of a message, in the menu beside a bubble and in the sheet of a phone.</summary>
public sealed partial class MessageMenuItemView : Button
{
    /// <summary>Initializes a new <see cref="MessageMenuItemView"/>.</summary>
    public MessageMenuItemView() => this.InitializeComponent();

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>
    /// Shows the menu of <paramref name="row"/>, or nothing without one: what takes something away goes to
    /// <paramref name="takeAway"/>, which stands below the rule. A line that stays keeps its button, so that the focus of
    /// the keyboard stays on it when the row changes under an open menu.
    /// </summary>
    internal static void Show(Panel actions, Panel takeAway, MessageEntryViewModel? row, bool onPhone)
    {
        IReadOnlyList<MessageMenuAction> menu = row?.BuildMenuActions() ?? [];
        Fill(actions, menu.Where(static action => !action.IsDanger), onPhone);
        Fill(takeAway, menu.Where(static action => action.IsDanger), onPhone);
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        // The name and the picture are the kind's, which a button keeps for life.
        if (this.Name is not null || this.DataContext is not MessageMenuAction action)
        {
            return;
        }

        (string name, string icon) = action.Kind switch
        {
            MessageMenuActionKind.Copy => ("CopyMessageTextButton", "Nx.Icon.Copy"),
            MessageMenuActionKind.Pin => ("PinMessageButton", "Nx.Icon.Pin"),
            MessageMenuActionKind.Edit => ("EditMessageButton", "Nx.Icon.Edit"),
            MessageMenuActionKind.Star => ("StarMessageButton", "Nx.Icon.Star"),
            MessageMenuActionKind.Details => ("MessageDetailsButton", "Nx.Icon.Info"),
            MessageMenuActionKind.Recall => ("RecallMessageButton", "Nx.Icon.Undo"),
            MessageMenuActionKind.Delete => ("DeleteForMeButton", "Nx.Icon.Trash"),
            _ => throw new InvalidOperationException(action.Kind.ToString()),
        };
        this.Name = name;
        this.Classes.Set("danger", action.IsDanger);
        _ = ItemIcon.Bind(PathIcon.DataProperty, ItemIcon.GetResourceObservable(icon));
    }

    // Both the panel and the list are in the order of the kinds.
    private static void Fill(Panel panel, IEnumerable<MessageMenuAction> actions, bool onPhone)
    {
        int at = 0;
        foreach (MessageMenuAction action in actions)
        {
            while (at < panel.Children.Count && KindOf(panel.Children[at]) < action.Kind)
            {
                panel.Children.RemoveAt(at);
            }

            if (at < panel.Children.Count && KindOf(panel.Children[at]) == action.Kind)
            {
                panel.Children[at].DataContext = action;
            }
            else
            {
                MessageMenuItemView item = new() { DataContext = action };
                item.Classes.Set("sheet-row", onPhone);
                panel.Children.Insert(at, item);
            }

            at++;
        }

        panel.Children.RemoveRange(at, panel.Children.Count - at);
    }

    private static MessageMenuActionKind KindOf(Control item) => ((MessageMenuAction)item.DataContext!).Kind;
}
