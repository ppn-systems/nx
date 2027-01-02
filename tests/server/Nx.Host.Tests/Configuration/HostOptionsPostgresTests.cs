// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class HostOptionsPostgresTests
{
    [Fact]
    public void ParsePostgresDataSourceOptions_Unset_UsesDefaults()
    {
        PostgresDataSourceOptions options = HostOptions.ParsePostgresDataSourceOptions(null, null);

        Assert.Equal(64, options.MaxAutoPrepare);
        Assert.Equal(5, options.AutoPrepareMinUsages);
    }

    [Fact]
    public void ParsePostgresDataSourceOptions_Zero_DisablesAutoPrepare()
    {
        PostgresDataSourceOptions options = HostOptions.ParsePostgresDataSourceOptions("0", null);

        Assert.Equal(0, options.MaxAutoPrepare);
        Assert.Equal(5, options.AutoPrepareMinUsages);
    }

    [Theory]
    [InlineData("abc", null, "NX_POSTGRES_MAX_AUTO_PREPARE")]
    [InlineData("-1", null, "NX_POSTGRES_MAX_AUTO_PREPARE")]
    [InlineData("1025", null, "NX_POSTGRES_MAX_AUTO_PREPARE")]
    [InlineData(null, "abc", "NX_POSTGRES_AUTO_PREPARE_MIN_USAGES")]
    [InlineData(null, "1", "NX_POSTGRES_AUTO_PREPARE_MIN_USAGES")]
    [InlineData(null, "1001", "NX_POSTGRES_AUTO_PREPARE_MIN_USAGES")]
    public void ParsePostgresDataSourceOptions_Invalid_StopsTheStartNamingTheVariable(string? max, string? minUsages, string variable)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => HostOptions.ParsePostgresDataSourceOptions(max, minUsages));

        Assert.Contains(variable, error.Message, StringComparison.Ordinal);
    }
}
