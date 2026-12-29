// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// How the customers page was last looked at, kept in memory while the page is open so that coming back from a record
/// finds it again. It holds no customer.
/// </summary>
public sealed class CrmViewState
{
    /// <summary>Gets or sets a value indicating whether the list is shown rather than the board.</summary>
    public bool ShowsList { get; set; }

    /// <summary>Gets or sets the filters last used.</summary>
    public CrmQuery Query { get; set; } = new();

    /// <summary>Gets or sets the step shown where only one column fits.</summary>
    public Guid ShownStageId { get; set; }

    /// <summary>Gets or sets a value indicating whether the table of all customers was looked at last.</summary>
    public bool ShowsBook { get; set; }

    /// <summary>Gets or sets the filters and order of that table.</summary>
    public CustomerBookAddress Book { get; set; } = new();

    /// <summary>
    /// Gets or sets the conversation of the row opened from the table: a record finds no conversation on its own for a
    /// customer who is not in care. Ids only.
    /// </summary>
    public (Guid ContactId, Guid ConversationId) Opened { get; set; }

    /// <summary>Gets the address of the view looked at last.</summary>
    public string Address => this.ShowsBook ? this.Book.ToAddress() : this.Query.ToAddress();
}
