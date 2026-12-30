// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.ViewModels.Workspace.Conversations;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>A choice of the filter panel of the book, which also knows what it stands for.</summary>
public sealed class CustomerBookChoiceViewModel : InboxChoiceViewModel
{
    internal CustomerBookChoiceViewModel(Action choose, Guid id = default, uint colorArgb = 0)
        : base(choose)
    {
        this.Id = id;
        this.ColorArgb = colorArgb;
    }

    /// <summary>The step, tag, member or account it stands for; empty otherwise.</summary>
    public Guid Id { get; }

    /// <summary>Colour of a step; 0 without one.</summary>
    public uint ColorArgb { get; }

    /// <summary>True when a colour is shown.</summary>
    public bool HasColor => this.ColorArgb != 0;

    /// <summary>The pipeline named above this step, when the steps of several are offered; empty otherwise.</summary>
    public string GroupText
    {
        get;
        set
        {
            if (this.SetProperty(ref field, value))
            {
                this.OnPropertyChanged(nameof(this.HasGroup));
            }
        }
    } = string.Empty;

    /// <summary>True when <see cref="GroupText"/> is shown.</summary>
    public bool HasGroup => this.GroupText.Length > 0;
}
