// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class DataSubjectOptionsTests
{
    [Fact]
    public void Defaults_AreAsDocumented()
    {
        DataSubjectOptions o = DataSubjectOptions.Parse(null, null, null, null);

        Assert.Equal(15, o.DueDays);
        Assert.Equal(7, o.ExportTtlDays);
        Assert.Equal(536870912L, o.ExportMaxBytes);
        Assert.Equal(TimeSpan.FromSeconds(10), o.PollInterval);
        Assert.Equal(new Nx.Domain.Identity.DataSubjects.DataSubjectSettings(15, 7, 536870912L), o.ToSettings());
    }

    [Fact]
    public void EveryVariable_IsParsed()
    {
        DataSubjectOptions o = DataSubjectOptions.Parse("30", "14", "1048576", "60");

        Assert.Equal(30, o.DueDays);
        Assert.Equal(14, o.ExportTtlDays);
        Assert.Equal(1048576L, o.ExportMaxBytes);
        Assert.Equal(TimeSpan.FromMinutes(1), o.PollInterval);
    }

    [Theory]
    [InlineData("0", null, null, null, DataSubjectOptions.DueDaysVariable)]
    [InlineData("91", null, null, null, DataSubjectOptions.DueDaysVariable)]
    [InlineData(null, "0", null, null, DataSubjectOptions.ExportTtlDaysVariable)]
    [InlineData(null, "31", null, null, DataSubjectOptions.ExportTtlDaysVariable)]
    [InlineData(null, null, "1048575", null, DataSubjectOptions.ExportMaxBytesVariable)]
    [InlineData(null, null, "4294967297", null, DataSubjectOptions.ExportMaxBytesVariable)]
    [InlineData(null, null, null, "1", DataSubjectOptions.PollSecondsVariable)]
    [InlineData(null, null, null, "301", DataSubjectOptions.PollSecondsVariable)]
    [InlineData("abc", null, null, null, DataSubjectOptions.DueDaysVariable)]
    public void OutOfRange_Throws(string? due, string? ttl, string? max, string? poll, string variable)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => DataSubjectOptions.Parse(due, ttl, max, poll));

        Assert.Contains(variable, ex.Message, StringComparison.Ordinal);
    }
}
