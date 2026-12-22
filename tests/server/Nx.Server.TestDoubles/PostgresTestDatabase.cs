// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;

namespace Nx.Server.TestDoubles;

/// <summary>
/// Per-test-case PostgreSQL database on the process-wide <c>PostgresTestCluster</c>: a clone of the migrated template, or
/// an empty database when constructed with <c>empty: true</c>. Drop-in for the former per-test Testcontainers container
/// (<see cref="StartAsync"/>, <see cref="GetConnectionString"/>, <see cref="DisposeAsync"/>).
/// </summary>
public sealed class PostgresTestDatabase
{
    private readonly bool _empty;
    private readonly string _label;
    private string? _name;
    private string? _connectionString;

    /// <summary>Initializes a handle; nothing is created until <see cref="StartAsync"/>.</summary>
    public PostgresTestDatabase(bool empty = false, string label = "db")
    {
        _empty = empty;
        _label = label;
    }

    /// <summary>Gets the database name once started.</summary>
    public string DatabaseName => _name ?? throw new InvalidOperationException("The test database has not been started.");

    /// <summary>
    /// Starts the shared server on first use and creates this test's database. Throws <see cref="InvalidOperationException"/>
    /// when no server can be reached; it never skips or swallows the failure.
    /// </summary>
    public async Task StartAsync()
    {
        (string name, string connectionString) = await PostgresTestCluster.CreateDatabaseAsync(_label, _empty).ConfigureAwait(false);
        _name = name;
        _connectionString = connectionString;
    }

    /// <summary>Gets the superuser connection string of this test's database.</summary>
    public string GetConnectionString()
        => _connectionString ?? throw new InvalidOperationException("The test database has not been started.");

    /// <summary>Drops this test's database.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_name is not null)
        {
            string name = _name;
            _name = null;
            await PostgresTestCluster.DropDatabaseAsync(name).ConfigureAwait(false);
        }
    }
}
