// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Npgsql;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Application.Tests;

public sealed class PostgresDataSourceFactoryTests
{
    private const string Base = "Host=h;Username=u;Password=p";

    [Fact]
    public void BuildConnectionString_DefaultOptions_SetsMaxAutoPrepare64AndMinUsages5()
    {
        NpgsqlConnectionStringBuilder csb = new(PostgresDataSourceFactory.BuildConnectionString(Base, PostgresDataSourceOptions.Default));

        Assert.Equal(64, csb.MaxAutoPrepare);
        Assert.Equal(5, csb.AutoPrepareMinUsages);
    }

    [Fact]
    public void BuildConnectionString_DisabledOptions_SetsMaxAutoPrepareZero()
    {
        NpgsqlConnectionStringBuilder csb = new(PostgresDataSourceFactory.BuildConnectionString(Base, PostgresDataSourceOptions.Disabled));

        Assert.Equal(0, csb.MaxAutoPrepare);
    }

    [Fact]
    public void BuildConnectionString_MaxAutoPrepareInConnectionString_KeepsConnectionStringValue()
    {
        NpgsqlConnectionStringBuilder csb = new(
            PostgresDataSourceFactory.BuildConnectionString(Base + ";Max Auto Prepare=0", PostgresDataSourceOptions.Default));

        Assert.Equal(0, csb.MaxAutoPrepare);
        Assert.Equal(5, csb.AutoPrepareMinUsages);
    }

    [Fact]
    public void BuildConnectionString_AnyOptions_PreservesHostUsernameAndPassword()
    {
        NpgsqlConnectionStringBuilder csb = new(PostgresDataSourceFactory.BuildConnectionString(Base, PostgresDataSourceOptions.Disabled));

        Assert.Equal("h", csb.Host);
        Assert.Equal("u", csb.Username);
        Assert.Equal("p", csb.Password);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1025)]
    public void MaxAutoPrepare_OutOfRange_ThrowsArgumentOutOfRange(int value)
        => _ = Assert.Throws<ArgumentOutOfRangeException>(() => new PostgresDataSourceOptions { MaxAutoPrepare = value });
}
