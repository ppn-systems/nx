// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Which filters the sheet of a phone shows.</summary>
public enum FilterSheetKind
{
    /// <summary>The sheet is closed.</summary>
    None = 0,

    /// <summary>The filters of the customer inbox.</summary>
    Inbox = 1,

    /// <summary>The filters of the CRM's board and list.</summary>
    CustomerSteps = 2,

    /// <summary>The filters of the book of all customers.</summary>
    CustomerBook = 3,
}

/// <summary>
/// The sheet that holds a list's filters on a phone. It holds no choice of its own: each tap applies at once in the list's
/// view model, and closing it only closes. It goes when the screen under it changes.
/// </summary>
public sealed partial class FilterSheetViewModel : ObservableObject
{
    private readonly WorkspaceViewModel _workspace;

    internal FilterSheetViewModel(WorkspaceViewModel workspace)
    {
        _workspace = workspace;
        workspace.Navigation.PropertyChanged += this.OnNavigationChanged;
    }

    /// <summary>What the sheet shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    [NotifyPropertyChangedFor(nameof(IsInbox))]
    [NotifyPropertyChangedFor(nameof(IsCustomerSteps))]
    [NotifyPropertyChangedFor(nameof(IsCustomerBook))]
    public partial FilterSheetKind Kind { get; private set; }

    /// <summary>True while the sheet is on screen.</summary>
    public bool IsOpen => this.Kind != FilterSheetKind.None;

    /// <summary>True for the customer inbox's filters.</summary>
    public bool IsInbox => this.Kind == FilterSheetKind.Inbox;

    /// <summary>True for the filters of the CRM's board and list.</summary>
    public bool IsCustomerSteps => this.Kind == FilterSheetKind.CustomerSteps;

    /// <summary>True for the filters of the book.</summary>
    public bool IsCustomerBook => this.Kind == FilterSheetKind.CustomerBook;

    /// <summary>Opens the sheet with <paramref name="kind"/>.</summary>
    public void Open(FilterSheetKind kind) => this.Kind = kind;

    [RelayCommand]
    private void Close()
    {
        if (this.Kind == FilterSheetKind.Inbox)
        {
            _workspace.ConversationList.Inbox.ClosePanel();
        }

        this.Kind = FilterSheetKind.None;
    }

    // Takes every choice of the shown filters away; the sheet stays.
    [RelayCommand]
    private void Clear()
    {
        IRelayCommand? clear = this.Kind switch
        {
            FilterSheetKind.Inbox => _workspace.ConversationList.Inbox.ClearCommand,
            FilterSheetKind.CustomerSteps => _workspace.Customers.ClearFiltersCommand,
            FilterSheetKind.CustomerBook => _workspace.CustomerBook.ClearFiltersCommand,
            FilterSheetKind.None => null,
            _ => null,
        };
        clear?.Execute(null);
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        bool leaves = e.PropertyName switch
        {
            nameof(WorkspaceNavigationViewModel.ActiveSection) => true,
            nameof(WorkspaceNavigationViewModel.IsCompactLayout) => !_workspace.Navigation.IsCompactLayout,
            nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen) => _workspace.Navigation.IsMobileConversationOpen,
            nameof(WorkspaceNavigationViewModel.IsCustomerRecordOpen) => _workspace.Navigation.IsCustomerRecordOpen,
            _ => false,
        };
        if (leaves && this.IsOpen)
        {
            this.Close();
        }
    }
}
