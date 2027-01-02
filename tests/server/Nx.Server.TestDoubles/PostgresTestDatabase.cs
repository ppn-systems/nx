// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Persistence;

namespace Nx.Server.TestDoubles;

/// <summary>
/// Per-test-case PostgreSQL database on the process-wide <c>PostgresTestCluster</c>: a clone of the migrated template, or
/// an empty database when constructed with <c>empty: true</c>. Drop-in for the former per-test Testcontainers container
/// (<see cref="StartAsync"/>, <see cref="GetConnectionString"/>, <see cref="DisposeAsync"/>). A clone needs no set-up:
/// it is migrated and the <c>nx_runtime</c> login exists.
/// </summary>
public sealed class PostgresTestDatabase
{
    private static readonly TimeSpan s_lockWaitLimit = TimeSpan.FromSeconds(60);

    private readonly bool _empty;
    private readonly string _label;
    private readonly Lock _sources = new();
    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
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

    /// <summary>
    /// Gets the connection string of this test's database for the <c>nx_runtime</c> login, which row-level security
    /// applies to.
    /// </summary>
    public string GetRuntimeConnectionString()
        => new NpgsqlConnectionStringBuilder(this.GetConnectionString())
        {
            Username = PostgresTestCluster.RuntimeUser,
            Password = PostgresTestCluster.RuntimePassword,
        }.ConnectionString;

    /// <summary>
    /// Gets the data source of the superuser, which row-level security does not apply to: for seeding and for reading
    /// what was stored.
    /// </summary>
    public NpgsqlDataSource Admin
    {
        get
        {
            lock (_sources)
            {
                return _admin ??= PostgresDataSourceFactory.Create(this.GetConnectionString());
            }
        }
    }

    /// <summary>Gets the data source of the <c>nx_runtime</c> login, for the code under test.</summary>
    public NpgsqlDataSource Runtime
    {
        get
        {
            lock (_sources)
            {
                return _runtime ??= PostgresDataSourceFactory.Create(this.GetRuntimeConnectionString());
            }
        }
    }

    /// <summary>Runs <paramref name="sql"/> as the superuser.</summary>
    public async Task ExecAsync(string sql, params (string Name, object Value)[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        NpgsqlCommand command = this.CreateCommand(sql, args);
        await using (command.ConfigureAwait(false))
        {
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Reads the one value of <paramref name="sql"/> as the superuser.</summary>
    public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        NpgsqlCommand command = this.CreateCommand(sql, args);
        await using (command.ConfigureAwait(false))
        {
            return (T)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    /// <summary>Reads the number that a <c>SELECT count(*)</c> answers, as the superuser.</summary>
    public Task<long> CountAsync(string sql, params (string Name, object Value)[] args)
        => this.ScalarAsync<long>(sql, args);

    /// <summary>
    /// Waits until <paramref name="count"/> sessions of this database wait for a lock, or until
    /// <paramref name="operation"/> has ended, which the caller then tells apart. Throws <see cref="TimeoutException"/>
    /// after 60 seconds.
    /// </summary>
    /// <param name="count">Fewest sessions that must be waiting.</param>
    /// <param name="operation">The operation expected to wait, if the wait should end when it does.</param>
    /// <param name="runtimeOnly">Count only the sessions of the <c>nx_runtime</c> login.</param>
    public async Task WaitForLockWaitersAsync(long count = 1, Task? operation = null, bool runtimeOnly = false)
    {
        string sql = "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'"
            + (runtimeOnly ? $" AND usename = '{PostgresTestCluster.RuntimeUser}'" : string.Empty);
        Stopwatch waited = Stopwatch.StartNew();
        while (operation?.IsCompleted != true && await this.CountAsync(sql).ConfigureAwait(false) < count)
        {
            if (waited.Elapsed > s_lockWaitLimit)
            {
                throw new TimeoutException($"Fewer than {count} sessions are waiting for a lock.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        }
    }

    /// <summary>Closes the data sources and drops this test's database.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
            _runtime = null;
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
            _admin = null;
        }

        if (_name is not null)
        {
            string name = _name;
            _name = null;
            await PostgresTestCluster.DropDatabaseAsync(name).ConfigureAwait(false);
        }
    }

    private NpgsqlCommand CreateCommand(string sql, (string Name, object Value)[] args)
    {
        NpgsqlCommand command = this.Admin.CreateCommand(sql);
        foreach ((string name, object value) in args)
        {
            _ = command.Parameters.AddWithValue(name, value);
        }

        return command;
    }
}
