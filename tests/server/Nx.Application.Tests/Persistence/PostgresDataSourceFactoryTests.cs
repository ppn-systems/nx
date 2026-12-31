// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Npgsql;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Application.Tests.Persistence;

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

    [Fact]
    public void BuildConnectionString_GivenOptions_AddsJitOffUnlessTheyNameJit()
    {
        Assert.Equal("-c jit_above_cost=5 -c jit=off", OptionsFor(";Options='-c jit_above_cost=5'"));
        Assert.Equal("-c jit=on", OptionsFor(";Options='-c jit=on'"));
        Assert.Equal("--JIT=on", OptionsFor(";Options='--JIT=on'"));
        Assert.Equal("-c search_path=nx -c jit=off", OptionsFor(string.Empty, "-c search_path=nx"));
        Assert.Equal("-c jit=off", OptionsFor(";Options='-c jit=off'", "-c search_path=nx"));
    }

    [Fact]
    public void BuildConnectionString_NoAutoPrepare_AddsNoStartupOption()
    {
        Assert.Equal("-c jit=off", OptionsFor(string.Empty));
        Assert.Null(OptionsFor(";Max Auto Prepare=0"));
    }

    private static string? OptionsFor(string keys, string? environmentOptions = null)
        => new NpgsqlConnectionStringBuilder(
            PostgresDataSourceFactory.BuildConnectionString(Base + keys, PostgresDataSourceOptions.Default, environmentOptions)).Options;

    [Theory]
    [InlineData(-1)]
    [InlineData(1025)]
    public void MaxAutoPrepare_OutOfRange_ThrowsArgumentOutOfRange(int value)
        => _ = Assert.Throws<ArgumentOutOfRangeException>(() => new PostgresDataSourceOptions { MaxAutoPrepare = value });
}
