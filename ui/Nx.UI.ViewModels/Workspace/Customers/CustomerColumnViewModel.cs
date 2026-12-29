// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One column of the board: the customers of one step, paged by themselves. The list is one more.</summary>
public sealed partial class CustomerColumnViewModel : ObservableObject
{
    internal CustomerColumnViewModel(Guid stageId) => this.StageId = stageId;

    /// <summary>The step; empty for the list without a step filter.</summary>
    public Guid StageId { get; internal set; }

    /// <summary>The cards, in the server's order.</summary>
    public ObservableRangeList<CustomerRowViewModel> Rows { get; } = [];

    /// <summary>Name of the step.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Colour of the step.</summary>
    [ObservableProperty]
    public partial uint ColorArgb { get; set; }

    /// <summary>How many customers stand on the step; empty until known.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>What a screen reader says.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;

    /// <summary>True for the step a phone shows.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    internal CustomerListKey? Next { get; set; }

    internal bool Reading { get; set; }

    internal bool LoadingMore { get; set; }

    internal bool Loaded { get; set; }

    internal OpStatus? Failure { get; set; }

    internal void StopReading()
    {
        this.Reading = false;
        this.LoadingMore = false;
    }

    internal void Forget()
    {
        this.StopReading();
        this.Loaded = false;
        this.Failure = null;
        this.Next = null;
        this.CountText = string.Empty;
    }
}

/// <summary>A card and the step it is to stand on.</summary>
/// <param name="Row">The card.</param>
/// <param name="StageId">The step.</param>
public sealed record CustomerMove(CustomerRowViewModel Row, Guid StageId);
