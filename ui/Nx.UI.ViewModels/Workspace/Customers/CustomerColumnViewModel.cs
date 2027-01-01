// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>What heads a column of the board, and what a phone shows one of: a step, or a way a deal ends.</summary>
public abstract partial class CustomerBoardColumnViewModel : ObservableObject
{
    private protected CustomerBoardColumnViewModel()
    {
    }

    /// <summary>Name of the column.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Colour of the step; 0 for a closing column.</summary>
    [ObservableProperty]
    public partial uint ColorArgb { get; set; }

    /// <summary>How many stand in it; empty until known.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>What a screen reader says.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;

    /// <summary>True for the column a phone shows.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>What stands on screen while the column is read.</summary>
    public abstract CustomerRowsScreen Waiting { get; }

    internal bool IsReading { get; set; }

    internal bool IsLoadingMore { get; set; }

    internal bool IsLoaded { get; set; }

    internal OpStatus? Failure { get; set; }

    internal void StopReading()
    {
        this.IsReading = false;
        this.IsLoadingMore = false;
    }
}

/// <summary>One column of the board: the customers of one step, paged by themselves. The list is one more.</summary>
public sealed class CustomerColumnViewModel : CustomerBoardColumnViewModel
{
    internal CustomerColumnViewModel(Guid stageId, TimeProvider time, Action<Action> post)
    {
        this.StageId = stageId;
        this.Screen = new(time, post);
    }

    /// <summary>The cards on screen, and those of the question that is asked.</summary>
    public CustomerRowsScreen<CustomerRowViewModel> Screen { get; }

    /// <inheritdoc />
    public override CustomerRowsScreen Waiting => this.Screen;

    /// <summary>The stage; empty for the list without a step filter.</summary>
    public Guid StageId { get; internal set; }

    /// <summary>The cards, in the server's order.</summary>
    public ObservableRangeList<CustomerRowViewModel> Rows => this.Screen.Items;

    internal CustomerListKey? Next { get; set; }

    internal void Forget()
    {
        this.StopReading();
        this.IsLoaded = false;
        this.Failure = null;
        this.Next = null;
        this.CountText = string.Empty;
    }
}

/// <summary>A card and the stage it is to stand on.</summary>
/// <param name="Row">The card.</param>
/// <param name="StageId">The stage.</param>
public sealed record DealMoveRequest(CustomerRowViewModel Row, Guid StageId);

/// <summary>A card and the way its deal is to end.</summary>
/// <param name="Row">The card.</param>
/// <param name="Outcome">Won or lost.</param>
public sealed record DealCloseRequest(CustomerRowViewModel Row, DealOutcome Outcome);

/// <summary>A closed deal to open again, and the stage it was put on.</summary>
/// <param name="Card">The card of the closed deal.</param>
/// <param name="StageId">The stage; empty = wherever reopening puts it.</param>
public sealed record DealReopenRequest(CustomerDealCardViewModel Card, Guid StageId);
