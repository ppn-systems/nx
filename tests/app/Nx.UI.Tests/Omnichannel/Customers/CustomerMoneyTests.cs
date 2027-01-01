// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>How an amount is written, and what a few typed digits suggest.</summary>
public sealed class CustomerMoneyTests
{
    [Theory]
    [InlineData(0, "0\u00A0₫")]
    [InlineData(999_999, "999.999\u00A0₫")]
    [InlineData(45_000_000, "45.000.000\u00A0₫")]
    [InlineData(9_999_999_999_999, "9.999.999.999.999\u00A0₫")]
    [InlineData(19_999_999_999_998, "19.999.999.999.998\u00A0₫")]
    public void TheFullForm_HasEveryDigitAndTheSign(long amount, string expected)
        => Assert.Equal(expected, CustomerCareText.Money(amount));

    [Theory]
    [InlineData(null, new long[0])]
    [InlineData("", new long[0])]
    [InlineData("0", new long[0])]
    [InlineData("5", new long[] { 500_000, 5_000_000, 50_000_000 })]
    [InlineData("45", new long[] { 450_000, 4_500_000, 45_000_000 })]
    [InlineData("100", new long[] { 100_000, 1_000_000, 10_000_000 })]
    [InlineData("10000", new long[] { 10_000_000, 100_000_000, 1_000_000_000 })]
    [InlineData("45.000", new long[] { 45_000_000, 450_000_000 })]
    [InlineData("999.999", new long[] { 999_999_000 })]
    public void AFewDigits_SuggestTheAmountsTheyMayMean(string? typed, long[] expected)
        => Assert.Equal(expected, CustomerCareText.Suggestions(typed));

    [Theory]
    [InlineData("1.000.000")]
    [InlineData("9.999.999.999.999")]
    public void FromSevenDigitsOn_NothingIsSuggested(string typed)
        => Assert.Empty(CustomerCareText.Suggestions(typed));
}
