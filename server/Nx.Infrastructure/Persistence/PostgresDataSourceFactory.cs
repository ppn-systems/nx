// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Data.Common;
using System.Text.RegularExpressions;
using Npgsql;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Builds a trimmed, Native AOT-safe singleton <see cref="NpgsqlDataSource"/> using <see cref="NpgsqlSlimDataSourceBuilder"/>.
/// </summary>
public static partial class PostgresDataSourceFactory
{
    /// <summary>Creates a configured <see cref="NpgsqlDataSource"/> for <paramref name="connectionString"/> with default auto-prepare settings.</summary>
    public static NpgsqlDataSource Create(string connectionString)
        => Create(connectionString, PostgresDataSourceOptions.Default);

    /// <summary>
    /// Creates a configured <see cref="NpgsqlDataSource"/>. Auto-prepare keys written in the connection string
    /// take precedence over <paramref name="options"/>. While statements are auto-prepared, connections start with
    /// <c>jit=off</c> unless the given <c>Options</c> name <c>jit</c>.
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
        => BuildConnectionString(connectionString, options, Environment.GetEnvironmentVariable("PGOPTIONS"));

    internal static string BuildConnectionString(string connectionString, PostgresDataSourceOptions options, string? environmentOptions)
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

        // Compiling a plan takes many times what a short statement does. No startup option without auto-prepare: that
        // is the setting for a transaction-mode pooler, which may refuse the connection because of one.
        if (csb.MaxAutoPrepare > 0)
        {
            // Npgsql reads PGOPTIONS only while Options is unset, so setting Options must carry it along.
            string startupOptions = csb.Options ?? environmentOptions ?? string.Empty;
            if (!JitSetting().IsMatch(startupOptions))
            {
                csb.Options = $"{startupOptions} -c jit=off".TrimStart();
            }
        }

        return csb.ConnectionString;
    }

    [GeneratedRegex(@"(-c\s*|--)jit\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JitSetting();
}
