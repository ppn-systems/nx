// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>One stage of the open deal as a button.</summary>
/// <param name="StageId">Stage identifier.</param>
/// <param name="Name">Stage name.</param>
/// <param name="ColorArgb">Stage colour.</param>
/// <param name="IsCurrent">The deal stands on it.</param>
/// <param name="AccessibleName">What a screen reader says.</param>
public sealed record CustomerStageRow(Guid StageId, string Name, uint ColorArgb, bool IsCurrent, string AccessibleName);

/// <summary>One closed deal or finished task.</summary>
/// <param name="Title">What happened and when.</param>
/// <param name="Detail">Need, reason, note or the amount of a lost deal.</param>
/// <param name="Deal">The closed deal that can be opened again.</param>
/// <param name="Amount">The amount of a won deal.</param>
/// <param name="AmountName">What a screen reader says for it.</param>
public sealed record CustomerHistoryRow(string Title, string Detail, CustomerDeal? Deal, string Amount = "", string AmountName = "")
{
    /// <summary>True when the deal can be opened again.</summary>
    public bool CanReopen => this.Deal is not null;

    /// <summary>True when there is a detail line.</summary>
    public bool HasDetail => this.Detail.Length > 0;

    /// <summary>True when the row shows an amount of its own.</summary>
    public bool HasAmount => this.Amount.Length > 0;
}

/// <summary>One suggested amount.</summary>
/// <param name="Value">The amount.</param>
/// <param name="Text">How the button shows it.</param>
/// <param name="AccessibleName">What a screen reader says.</param>
public sealed record CustomerAmountRow(long Value, string Text, string AccessibleName);

/// <summary>One choice of the task form: a kind, a time or a reason.</summary>
public sealed partial class CustomerChoice(object value, string label) : ObservableObject
{
    /// <summary>The value chosen.</summary>
    public object Value { get; } = value;

    /// <summary>Its text.</summary>
    public string Label { get; } = label;

    /// <summary>True for the chosen kind.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
