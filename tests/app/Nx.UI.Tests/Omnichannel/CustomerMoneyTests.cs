// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>How an amount is written in full and in short, and what a few typed digits suggest.</summary>
public sealed class CustomerMoneyTests
{
    [Theory]
    [InlineData(0, "0\u00A0₫")]
    [InlineData(999_999, "999.999\u00A0₫")]
    [InlineData(45_000_000, "45.000.000\u00A0₫")]
    [InlineData(9_999_999_999_999, "9.999.999.999.999\u00A0₫")]
    public void TheFullForm_HasEveryDigitAndTheSign(long amount, string expected)
        => Assert.Equal(expected, CustomerCareText.Money(amount));

    [Theory]
    [InlineData(0, "0\u00A0₫", "0\u00A0₫")]
    [InlineData(850_000, "850.000\u00A0₫", "850.000\u00A0₫")]
    [InlineData(999_999, "999.999\u00A0₫", "999.999\u00A0₫")]
    [InlineData(1_000_000, "1\u00A0triệu", "1M\u00A0₫")]
    [InlineData(45_000_000, "45\u00A0triệu", "45M\u00A0₫")]
    [InlineData(1_250_000, "1,25\u00A0triệu", "1.25M\u00A0₫")]
    [InlineData(1_234_567, "1.234.567\u00A0₫", "1.234.567\u00A0₫")]
    [InlineData(999_999_999, "999.999.999\u00A0₫", "999.999.999\u00A0₫")]
    [InlineData(1_000_000_000, "1\u00A0tỷ", "1B\u00A0₫")]
    [InlineData(1_250_000_000, "1,25\u00A0tỷ", "1.25B\u00A0₫")]
    [InlineData(1_255_000_000, "1.255.000.000\u00A0₫", "1.255.000.000\u00A0₫")]
    [InlineData(1_234_000_000_000, "1.234\u00A0tỷ", "1,234B\u00A0₫")]
    [InlineData(9_999_999_999_999, "9.999.999.999.999\u00A0₫", "9.999.999.999.999\u00A0₫")]
    public void TheShortForm_NeverSaysAnotherValue(long amount, string vietnamese, string english)
    {
        LocalizationService loc = new();

        Assert.Equal(vietnamese, CustomerCareText.ShortMoney(amount, loc));
        loc.Locale = AppLocale.English;
        Assert.Equal(english, CustomerCareText.ShortMoney(amount, loc));
    }

    [Theory]
    [InlineData(null, new long[0])]
    [InlineData("", new long[0])]
    [InlineData("0", new long[0])]
    [InlineData("5", new long[] { 500_000, 5_000_000, 50_000_000 })]
    [InlineData("45", new long[] { 450_000, 4_500_000, 45_000_000 })]
    [InlineData("100", new long[] { 100_000, 1_000_000, 10_000_000 })]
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
