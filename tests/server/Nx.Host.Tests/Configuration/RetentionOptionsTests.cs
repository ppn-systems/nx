// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Retention;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class RetentionOptionsTests
{
    [Fact]
    public void Defaults_AreTheCoordinatorValues_AndClearedHistoryPurgeIsOff()
    {
        RetentionOptions o = RetentionOptions.Parse(null, null, null, null, null, null, null);

        Assert.True(o.Enabled);
        Assert.Equal(TimeSpan.FromMinutes(60), o.Interval);
        Assert.Equal(500, o.BatchSize);
        Assert.Equal(TimeSpan.FromHours(1), o.ExpiredMessageGrace);
        Assert.Equal(TimeSpan.FromDays(365), o.SignInRecordRetention);
        Assert.Equal(TimeSpan.FromDays(730), o.AuditRetention);
        Assert.False(o.PurgeClearedHistory);
        Assert.Equal(RetentionPolicy.Defaults, o.ToPolicy());
    }

    [Fact]
    public void EveryVariable_IsParsed()
    {
        RetentionOptions o = RetentionOptions.Parse("false", "15", "100", "120", "90", "3650", "true");

        Assert.False(o.Enabled);
        Assert.Equal(TimeSpan.FromMinutes(15), o.Interval);
        Assert.Equal(100, o.BatchSize);
        Assert.Equal(TimeSpan.FromHours(2), o.ExpiredMessageGrace);
        Assert.Equal(TimeSpan.FromDays(90), o.SignInRecordRetention);
        Assert.Equal(TimeSpan.FromDays(3650), o.AuditRetention);
        Assert.True(o.PurgeClearedHistory);
    }

    [Theory]
    [InlineData("89")]
    [InlineData("3651")]
    [InlineData("abc")]
    public void AuditDays_OutOfRange_Throws_NamingTheVariableButNotTheValue(string raw)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => RetentionOptions.Parse(null, null, null, null, null, raw, null));

        Assert.Contains(RetentionOptions.AuditDaysVariable, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(raw, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SignInDays_89_Throws()
        => _ = Assert.Throws<InvalidOperationException>(() => RetentionOptions.Parse(null, null, null, null, "89", null, null));

    [Fact]
    public void Grace_8Days_Throws()
        => _ = Assert.Throws<InvalidOperationException>(() => RetentionOptions.Parse(null, null, null, (8 * 24 * 60).ToString(System.Globalization.CultureInfo.InvariantCulture), null, null, null));

    [Fact]
    public void Enabled_NotABool_Throws()
        => _ = Assert.Throws<InvalidOperationException>(() => RetentionOptions.Parse("yes", null, null, null, null, null, null));

    [Theory]
    [InlineData("4", null)]
    [InlineData("1441", null)]
    [InlineData(null, "49")]
    [InlineData(null, "5001")]
    public void IntervalAndBatchSize_OutOfRange_Throw(string? interval, string? batch)
        => _ = Assert.Throws<InvalidOperationException>(() => RetentionOptions.Parse(null, interval, batch, null, null, null, null));
}
