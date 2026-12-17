// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Npgsql;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Builds a trimmed, Native AOT-safe singleton <see cref="NpgsqlDataSource"/> using <see cref="NpgsqlSlimDataSourceBuilder"/>.
/// </summary>
public static class PostgresDataSourceFactory
{
    /// <summary>Creates a configured <see cref="NpgsqlDataSource"/> for <paramref name="connectionString"/>.</summary>
    public static NpgsqlDataSource Create(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        NpgsqlSlimDataSourceBuilder builder = new(connectionString);
        _ = builder.EnableTransportSecurity()
            .EnableArrays()
            .EnableJsonTypes()
            .EnableFullTextSearch();

        return builder.Build();
    }
}
