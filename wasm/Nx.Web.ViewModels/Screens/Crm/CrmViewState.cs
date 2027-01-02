// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>
/// How the customers page was last looked at, kept in memory while the page is open so that coming back from a record
/// finds it again. It holds no customer. Signing out, or another account, forgets it all.
/// </summary>
public sealed class CrmViewState
{
    private readonly AdminSession _session;
    private Guid _memberId;

    /// <summary>Initializes the state of the signed-in member.</summary>
    public CrmViewState(AdminSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _memberId = session.MemberId;
        session.Changed += this.OnSessionChanged;
    }

    /// <summary>Gets or sets a value indicating whether the list is shown rather than the board: the list behind the
    /// board's line of customers without a step.</summary>
    public bool ShowsList { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a customer was opened out of that list and not left for another page, so
    /// that coming back shows the list again.
    /// </summary>
    public bool ReturnsToList { get; set; }

    /// <summary>Gets or sets the filters last used.</summary>
    public CrmQuery Query { get; set; } = new();

    /// <summary>Gets or sets the step shown where only one column fits.</summary>
    public Guid ShownStageId { get; set; }

    /// <summary>Gets or sets the closing column shown where only one column fits; open means a step is.</summary>
    public DealOutcome ShownOutcome { get; set; }

    /// <summary>Gets or sets the pipeline last seen on the board, which a new deal is offered first. An id only.</summary>
    public Guid BoardPipelineId { get; set; }

    /// <summary>Gets or sets a value indicating whether the table of all customers was looked at last.</summary>
    public bool ShowsBook { get; set; }

    /// <summary>Gets or sets the filters and order of that table.</summary>
    public CustomerBookQuery Book { get; set; } = new();

    /// <summary>
    /// Gets or sets the address that table was last at, its page and size included. Ids, words and numbers only.
    /// </summary>
    public string BookAddress { get; set; } = new CustomerBookQuery().ToAddress();

    /// <summary>
    /// Gets or sets the conversation of the row opened from the table: a record finds no conversation on its own for a
    /// customer who is not in care. Ids only.
    /// </summary>
    public (Guid ContactId, Guid ConversationId) Opened { get; set; }

    /// <summary>Gets the address of the view looked at last.</summary>
    public string Address => this.ShowsBook ? this.BookAddress : this.Query.ToAddress();

    private void OnSessionChanged()
    {
        if (_session.MemberId == _memberId)
        {
            return;
        }

        _memberId = _session.MemberId;
        this.ShowsList = false;
        this.ReturnsToList = false;
        this.Query = new CrmQuery();
        this.ShownStageId = Guid.Empty;
        this.ShownOutcome = DealOutcome.Open;
        this.BoardPipelineId = Guid.Empty;
        this.ShowsBook = false;
        this.Book = new CustomerBookQuery();
        this.BookAddress = this.Book.ToAddress();
        this.Opened = default;
    }
}
