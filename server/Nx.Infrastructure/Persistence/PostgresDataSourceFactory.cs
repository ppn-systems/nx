// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Data.Common;
using Npgsql;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Builds a trimmed, Native AOT-safe singleton <see cref="NpgsqlDataSource"/> using <see cref="NpgsqlSlimDataSourceBuilder"/>.
/// </summary>
public static class PostgresDataSourceFactory
{
    /// <summary>Creates a configured <see cref="NpgsqlDataSource"/> for <paramref name="connectionString"/> with default auto-prepare settings.</summary>
    public static NpgsqlDataSource Create(string connectionString)
        => Create(connectionString, PostgresDataSourceOptions.Default);

    /// <summary>
    /// Creates a configured <see cref="NpgsqlDataSource"/>. Auto-prepare keys written in the connection string
    /// take precedence over <paramref name="options"/>.
    /// </summary>
    public static NpgsqlDataSource Create(string connectionString, PostgresDataSourceOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(options);

        NpgsqlSlimDataSourceBuilder builder = new(BuildConnectionString(connectionString, options));
        _ = builder.EnableTransportSecurity()
            .EnableArrays()
            .EnableJsonTypes()
            .EnableFullTextSearch();

        return builder.Build();
    }

    internal static string BuildConnectionString(string connectionString, PostgresDataSourceOptions options)
    {
        NpgsqlConnectionStringBuilder csb = new(connectionString);

        // NpgsqlConnectionStringBuilder.ContainsKey returns true for every known keyword (verified against
        // Npgsql 10.0.3), so explicit keys are detected on the plain builder, which tracks only keys that were set.
        DbConnectionStringBuilder given = new() { ConnectionString = csb.ConnectionString };
        if (!given.ContainsKey("Max Auto Prepare"))
        {
            csb.MaxAutoPrepare = options.MaxAutoPrepare;
        }

        if (!given.ContainsKey("Auto Prepare Min Usages"))
        {
            csb.AutoPrepareMinUsages = options.AutoPrepareMinUsages;
        }

        return csb.ConnectionString;
    }
}
