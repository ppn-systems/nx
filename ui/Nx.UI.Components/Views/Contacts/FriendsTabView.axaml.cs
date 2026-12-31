// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;

namespace Nx.UI.Components.Views.Contacts;

/// <summary>
/// Friends list tab of the contacts workspace.
/// </summary>
public sealed partial class FriendsTabView : UserControl
{
    private WorkspaceViewModel? _attachedVm;

    /// <summary>Initializes a new <see cref="FriendsTabView"/>.</summary>
    public FriendsTabView()
    {
        this.InitializeComponent();
        this.DataContextChanged += this.OnDataContextChanged;
        FriendsListBox.ContainerPrepared += OnFriendContainerPrepared;
        FriendsListBox.KeyDown += OnFriendsListKeyDown;
        AlphabetStrip.PointerPressed += this.OnStripPressed;
        AlphabetStrip.PointerMoved += this.OnStripMoved;
    }

    private static void OnFriendContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is ListBoxItem item)
        {
            item.Classes.Set("friend", item.DataContext is FriendContactItemViewModel);
        }
    }

    private static void OnFriendsListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter
            && !e.Handled
            && sender is ListBox { SelectedItem: FriendContactItemViewModel friend })
        {
            friend.OpenChatCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnStripPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Pointer.Capture(AlphabetStrip);
        this.JumpTo(e.GetPosition(AlphabetStrip).Y);
        e.Handled = true;
    }

    private void OnStripMoved(object? sender, PointerEventArgs e)
    {
        if (ReferenceEquals(e.Pointer.Captured, AlphabetStrip))
        {
            this.JumpTo(e.GetPosition(AlphabetStrip).Y);
            e.Handled = true;
        }
    }

    // The letter nearest to the finger.
    private void JumpTo(double y)
    {
        Button? nearest = AlphabetLetters.GetVisualDescendants().OfType<Button>()
            .MinBy(letter => Math.Abs((letter.TranslatePoint(new Point(0, letter.Bounds.Height / 2), AlphabetStrip)?.Y ?? double.MaxValue) - y));
        if (nearest?.CommandParameter is string text)
        {
            nearest.Command?.Execute(text);
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _attachedVm?.Contacts.Friends.ScrollToAlphaGroupRequested -= this.OnScrollToAlphaGroupRequested;

        _attachedVm = this.DataContext as WorkspaceViewModel;
        _attachedVm?.Contacts.Friends.ScrollToAlphaGroupRequested += this.OnScrollToAlphaGroupRequested;
    }

    private void OnScrollToAlphaGroupRequested(ContactAlphaGroupViewModel group)
        => Dispatcher.UIThread.Post(() =>
        {
            if (_attachedVm is null)
            {
                return;
            }

            ObservableRangeList<ContactListRowViewModel> rows = _attachedVm.Contacts.Friends.FriendRows;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] is ContactAlphaHeaderRowViewModel header
                    && string.Equals(header.Letter, group.Letter, StringComparison.Ordinal))
                {
                    FriendsListBox.ScrollIntoView(header);
                    break;
                }
            }
        }, DispatcherPriority.Background);
}
