// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Views.Timeline.Dialogs;

/// <summary>The sheet of actions on one message, at the foot of a narrow layout.</summary>
public sealed partial class MessageActionSheetView : UserControl
{
    /// <summary>Initializes a new <see cref="MessageActionSheetView"/>.</summary>
    public MessageActionSheetView()
    {
        this.InitializeComponent();
        SheetItems.AddHandler(Button.ClickEvent, this.OnItemClicked);

        // The sheet's row is set when it opens and taken when it closes.
        SheetItems.DataContextChanged += (_, _)
            => MessageMenuItemView.Show(SheetMenuActions, SheetMenuTakeAway, SheetItems.DataContext as MessageEntryViewModel, onPhone: true);
    }

    // The sheet goes first and the item runs after it: while a dialog is shown, what the item opens or focuses, the
    // composer for a reply, cannot take the focus.
    private void OnItemClicked(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button item)
        {
            return;
        }

        // Read before the sheet closes: a closed sheet has no row to take them from.
        ICommand? command = item.Command;
        object? parameter = item.CommandParameter;
        e.Handled = true;
        ((ViewModels.Workspace.WorkspaceViewModel)this.DataContext!).MessageTimeline.ActionSheet.CloseCommand.Execute(null);
        if (command?.CanExecute(parameter) == true)
        {
            command.Execute(parameter);
        }
    }
}
