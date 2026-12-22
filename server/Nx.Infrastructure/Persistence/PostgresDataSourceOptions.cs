// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Tunable Npgsql automatic-preparation settings applied by <see cref="PostgresDataSourceFactory"/>.
/// Set <see cref="MaxAutoPrepare"/> to 0 when PostgreSQL is reached through a transaction-mode pooler.
/// </summary>
public sealed class PostgresDataSourceOptions
{
    private readonly int _maxAutoPrepare = 64;
    private readonly int _autoPrepareMinUsages = 5;

    /// <summary>Gets the default options: <c>Max Auto Prepare=64</c>, <c>Auto Prepare Min Usages=5</c>.</summary>
    public static PostgresDataSourceOptions Default { get; } = new();

    /// <summary>Gets options with automatic preparation switched off (<c>Max Auto Prepare=0</c>).</summary>
    public static PostgresDataSourceOptions Disabled { get; } = new() { MaxAutoPrepare = 0 };

    /// <summary>
    /// Gets the maximum number of automatically prepared statements per connection (0 disables preparation,
    /// range 0..1024). Set <c>MaxAutoPrepare</c> to 0 when PostgreSQL is reached through a transaction-mode pooler.
    /// </summary>
    public int MaxAutoPrepare
    {
        get => _maxAutoPrepare;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1024);
            _maxAutoPrepare = value;
        }
    }

    /// <summary>Gets the number of executions after which a statement is prepared (range 2..1000).</summary>
    public int AutoPrepareMinUsages
    {
        get => _autoPrepareMinUsages;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 2);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1000);
            _autoPrepareMinUsages = value;
        }
    }
}
