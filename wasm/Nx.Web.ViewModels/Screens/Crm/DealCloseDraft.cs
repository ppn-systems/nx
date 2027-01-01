// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>A card dropped on a closing column: nothing is sent and nothing moves until this is confirmed.</summary>
public sealed class DealCloseDraft
{
    /// <summary>Initializes the draft of <paramref name="deal"/>.</summary>
    public DealCloseDraft(string name, DealSnapshot deal, DealOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(deal);
        this.Name = name;
        this.Deal = deal;
        this.Outcome = outcome;
        this.AmountInput = CrmText.Amount(deal.Amount);
    }

    /// <summary>Gets the name of the customer.</summary>
    public string Name { get; }

    /// <summary>Gets or sets the deal as it was when the dialog opened, or as a refused write found it.</summary>
    public DealSnapshot Deal { get; set; }

    /// <summary>Gets won or lost.</summary>
    public DealOutcome Outcome { get; }

    /// <summary>Gets or sets the order value as typed.</summary>
    public string AmountInput { get; set; }

    /// <summary>Gets or sets why the customer did not buy.</summary>
    public DealLostReason Reason { get; set; }
}
