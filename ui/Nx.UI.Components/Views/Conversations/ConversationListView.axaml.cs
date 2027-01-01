// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Filters;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;

namespace Nx.UI.Components.Views.Conversations;

/// <summary>
/// Sidebar conversation list with Zalo-style search, quick actions, 2-tab filter bar, and label filter flyout.
/// </summary>
public sealed partial class ConversationListView : UserControl
{
    private WorkspaceViewModel? _workspace;
    private ConversationLabelManagerViewModel? _labels;
    private ConversationLabelManagerViewModel? _tags;
    private BrowseGroupsDialogViewModel? _browse;
    private OverseeViewModel? _oversee;
    private SmoothWheelScrollBehavior? _smoothScroll;
    private ScrollViewer? _scrollViewer;
    private readonly SectionEntrance _entrance;
    private readonly FilterSheetButton _inboxFilter;
    private WorkspaceNavigationViewModel? _layout;

    // Below this width the words and counts of the filter line don't fit side by side on a phone.
    private const double NarrowLine = 350;

    /// <summary>Initializes a new <see cref="ConversationListView"/>.</summary>
    public ConversationListView()
    {
        this.InitializeComponent();
        _entrance = new SectionEntrance(this, showsConversation: false);
        ConversationsListBox.TemplateApplied += this.OnListTemplateApplied;
        InboxFilterButton.Flyout!.Closed += (_, _) => _workspace?.ConversationList.Inbox.ClosePanel();
        _inboxFilter = new(InboxFilterButton, FilterSheetKind.Inbox);
        _smoothScroll = new SmoothWheelScrollBehavior(ConversationsListBox);
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.DataContextChanged += this.OnDataContextChanged;
        this.SizeChanged += (_, e) => FilterLine.Classes.Set("narrow", e.NewSize.Width < NarrowLine);
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        => _smoothScroll ??= new SmoothWheelScrollBehavior(ConversationsListBox);

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _smoothScroll?.Detach();
        _smoothScroll = null;
    }

    private void OnLayoutChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.IsCompactLayout), StringComparison.Ordinal))
        {
            _inboxFilter.Follow(_workspace);
        }
    }

    private void OnListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        ScrollViewer? scrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer")
            ?? ConversationsListBox.FindDescendantOfType<ScrollViewer>();
        _scrollViewer = scrollViewer;
        _smoothScroll?.SetScrollViewer(scrollViewer);
        this.ReadOnAtTheEnd();
    }

    // The filtered inbox reads its next page when the end of the list comes near.
    private void ReadOnAtTheEnd()
        => _scrollViewer?.SetValue(ScrollEndBehavior.CommandProperty, _workspace?.ConversationList.Inbox.LoadMoreCommand);

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _labels?.PropertyChanged -= this.OnLabelsPropertyChanged;

        if (_workspace is not null)
        {
            _workspace.Navigation.PropertyChanging -= this.OnNavigationChanging;
            _workspace.Navigation.ListPositionRequested -= this.OnListPositionRequested;
            _workspace.Navigation.NextFrame = null;
        }

        _workspace = this.DataContext as WorkspaceViewModel;
        if (_workspace is not null)
        {
            _workspace.Navigation.PropertyChanging += this.OnNavigationChanging;
            _workspace.Navigation.ListPositionRequested += this.OnListPositionRequested;
            _workspace.Navigation.NextFrame = NextFrameAsync;
        }

        _entrance.Follow(_workspace);
        _layout?.PropertyChanged -= this.OnLayoutChanged;
        _layout = _workspace?.Navigation;
        _layout?.PropertyChanged += this.OnLayoutChanged;
        _inboxFilter.Follow(_workspace);
        _labels = _workspace?.ConversationList.Labels;
        _labels?.PropertyChanged += this.OnLabelsPropertyChanged;
        _tags?.PropertyChanged -= this.OnLabelsPropertyChanged;
        _tags = _workspace?.ConversationList.OmnichannelLabels;
        _tags?.PropertyChanged += this.OnLabelsPropertyChanged;
        this.ReadOnAtTheEnd();

        _browse?.PropertyChanged -= this.OnBrowsePropertyChanged;
        _browse = _workspace?.BrowseGroupsDialog;
        _browse?.PropertyChanged += this.OnBrowsePropertyChanged;

        _oversee?.Listed -= this.OnOverseeListed;
        _oversee = _workspace?.Oversee;
        _oversee?.Listed += this.OnOverseeListed;
    }

    // The overseen rooms stand after the member's own: opening them goes to the end of the list, then back up to the
    // first of them where they do not all fit. Once layout has run: a row added just now has no place to scroll to yet.
    private void OnOverseeListed()
    {
        if (_workspace!.ConversationList.Conversations.FirstOrDefault(static c => c.IsOverseeReadOnly) is { } first)
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    _scrollViewer?.ScrollToEnd();
                    ConversationsListBox.UpdateLayout();
                    ConversationsListBox.ScrollIntoView(first);
                },
                DispatcherPriority.Background);
        }
    }

    // Below layout and render: what waits for this runs when they are done.
    private static Task NextFrameAsync()
        => Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background).GetTask();

    private void OnNavigationChanging(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.ActiveSection), StringComparison.Ordinal)
            && _workspace?.Navigation is { ActiveSection: WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel } navigation
            && _scrollViewer is not null)
        {
            navigation.KeepListPosition(_scrollViewer.Offset.Y);
        }
    }

    private void OnListPositionRequested(double position)
    {
        if (_scrollViewer is null)
        {
            return;
        }

        _smoothScroll?.Cancel();
        // The rows of the section first: an offset is cut to what the list holds. The top is always there.
        if (position > 0)
        {
            ConversationsListBox.UpdateLayout();
        }

        _scrollViewer.Offset = _scrollViewer.Offset.WithY(position);
        // Selecting the row posted a scroll to it: the list goes where it was also after that.
        ScrollViewer list = _scrollViewer;
        Dispatcher.UIThread.Post(() => list.Offset = list.Offset.WithY(position), DispatcherPriority.Input);
    }

    private void OnBrowsePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(BrowseGroupsDialogViewModel.IsOpen), StringComparison.Ordinal)
            && _browse?.IsOpen == true)
        {
            MobileListPlusButton.Flyout?.Hide();
            ConversationMoreButton.Flyout?.Hide();
        }
    }

    private void OnLabelsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(ConversationLabelManagerViewModel.IsDialogOpen), StringComparison.Ordinal)
            && sender is ConversationLabelManagerViewModel { IsDialogOpen: true })
        {
            InboxFilterButton.Flyout?.Hide();
            LabelsFilterButton.Flyout?.Hide();
            ConversationMoreButton.Flyout?.Hide();
            _workspace?.FilterSheet.CloseCommand.Execute(null);
        }
    }
}
