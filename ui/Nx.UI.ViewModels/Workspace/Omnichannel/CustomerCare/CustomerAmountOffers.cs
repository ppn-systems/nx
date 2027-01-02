// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>
/// What a deal is closed with, on the care card and on the board: what typed digits may mean, and the reasons of a lost
/// one.
/// </summary>
internal sealed class CustomerAmountOffers(LocalizationService localization)
{
    /// <summary>How far ahead the reminder after "not now" is set.</summary>
    public const int NotNowFollowUpDays = 30;

    // A picked suggestion offers nothing further until the field changes.
    private string _picked = string.Empty;

    /// <summary>What the typed digits may mean, one tap each.</summary>
    public ObservableRangeList<CustomerAmountRow> Rows { get; } = [];

    /// <summary>Offers for what was typed: a stored amount the field was filled with suggests nothing.</summary>
    public void Show(string input, string filled)
    {
        if (input != _picked)
        {
            _picked = string.Empty;
        }

        bool typed = input != filled && input != _picked;
        List<CustomerAmountRow> rows = [.. (typed ? CustomerCareText.Suggestions(input) : [])
            .Select(v => new CustomerAmountRow(v, CustomerCareText.Money(v), this.Spoken(v)))];

        // Unchanged suggestions keep their buttons, and with them the keyboard focus.
        if (!rows.SequenceEqual(this.Rows))
        {
            this.Rows.ReplaceAll(rows);
        }
    }

    /// <summary>The text the field takes for a picked offer.</summary>
    public string Pick(CustomerAmountRow row) => _picked = CustomerCareText.Amount(row.Value);

    /// <summary>Forgets what was picked.</summary>
    public void Forget() => _picked = string.Empty;

    /// <summary>The number without the sign, then the word of the currency: said once.</summary>
    public string Spoken(long amount) => localization.Format(nameof(LocalizationService.CareAmountSpokenFormat), CustomerCareText.Amount(amount));

    /// <summary>The five reasons a deal is lost for.</summary>
    public IEnumerable<CustomerChoice> Reasons()
    {
        DealLostReason[] reasons =
            [DealLostReason.Price, DealLostReason.NotNow, DealLostReason.BoughtElsewhere, DealLostReason.NoAnswer, DealLostReason.Other];
        return reasons.Select(r => new CustomerChoice(r, CustomerCareText.Reason(r, localization)));
    }
}
