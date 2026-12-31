// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("5000")]
    public void ParsePostgresDataSourceOptions_Invalid_KeepsDefault(string raw)
    {
        PostgresDataSourceOptions options = HostOptions.ParsePostgresDataSourceOptions(raw, raw);

        Assert.Equal(64, options.MaxAutoPrepare);
        Assert.Equal(5, options.AutoPrepareMinUsages);
    }
}
