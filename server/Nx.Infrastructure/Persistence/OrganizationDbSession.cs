// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Opens a PostgreSQL connection and pins <c>nx.organization_id</c> transaction-locally
/// so PostgreSQL <c>FORCE ROW LEVEL SECURITY</c> enforces tenant isolation at the database boundary.
/// <para>
/// <see cref="OpenAsync"/> pins the context with its own command and returns a ready session.
/// <see cref="OpenDeferredAsync"/> defers the pin: the pin statement and the caller's first command travel
/// in one <see cref="NpgsqlBatch"/> inside the session transaction, so the first query costs no extra
/// round trip. <see cref="Connection"/> and <see cref="Transaction"/> of a deferred session throw until that
/// first command has succeeded (fail-closed: no tenant query can run before the pin is confirmed).
/// </para>
/// <para>
/// <see cref="OpenReadAsync"/> opens no explicit transaction, for a read that is one batch: PostgreSQL runs the pin and the query as
/// one implicit transaction and drops the pin when the batch ends. <see cref="Connection"/>, <see cref="Transaction"/> and
/// <see cref="CommitAsync"/> of such a session always throw, because anything sent after the batch would run without a tenant.
/// </para>
/// </summary>
internal sealed class OrganizationDbSession : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction? _transaction;
    private readonly string _organizationText;
    private NpgsqlBatch? _batch;
    private bool _contextPinned;
    private bool _committed;
    private bool _disposed;

    private OrganizationDbSession(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string organizationText,
        bool contextPinned)
    {
        _connection = connection;
        _transaction = transaction;
        _organizationText = organizationText;
        _contextPinned = contextPinned;
    }

    public NpgsqlConnection Connection
    {
        get
        {
            _ = this.RequireTransaction();
            return _connection;
        }
    }

    public NpgsqlTransaction Transaction => this.RequireTransaction();

    /// <summary>
    /// Creates a command in this session's transaction, with <paramref name="values"/> as its positional parameters in order;
    /// null is sent as SQL NULL.
    /// </summary>
    public NpgsqlCommand CreateCommand(string commandText, params ReadOnlySpan<object?> values)
    {
        NpgsqlCommand command = new(commandText, this.Connection, this.Transaction);
        foreach (object? value in values)
        {
            command.AddValue(value);
        }

        return command;
    }

    public static async Task<OrganizationDbSession> OpenAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        if (organizationId.IsEmpty)
        {
            throw new ArgumentException("OrganizationId cannot be empty when opening a tenant DB session.", nameof(organizationId));
        }

        NpgsqlConnection connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        NpgsqlTransaction? transaction = null;
        try
        {
            transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
            using NpgsqlCommand cmd = new(TenancySql.SetTenantOrganizationContext, connection, transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value.ToString("D"));
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return new OrganizationDbSession(connection, transaction, organizationId.Value.ToString("D"), contextPinned: true);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }

            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Opens a connection and transaction without pinning the tenant context. The pin is sent together with the
    /// first command created by <see cref="CreateFirstCommand"/>.
    /// </summary>
    public static Task<OrganizationDbSession> OpenDeferredAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        CancellationToken ct = default)
        => OpenUnpinnedAsync(dataSource, organizationId, inTransaction: true, ct);

    /// <summary>
    /// Opens a connection for a read that is one batch: the command created by <see cref="CreateFirstCommand"/>, with any added by
    /// <see cref="AddToFirstBatch"/>. The batch is sent without BEGIN and ROLLBACK. It must only read, because it commits by itself.
    /// </summary>
    public static Task<OrganizationDbSession> OpenReadAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        CancellationToken ct = default)
        => OpenUnpinnedAsync(dataSource, organizationId, inTransaction: false, ct);

    private static async Task<OrganizationDbSession> OpenUnpinnedAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        bool inTransaction,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        if (organizationId.IsEmpty)
        {
            throw new ArgumentException("OrganizationId cannot be empty when opening a tenant DB session.", nameof(organizationId));
        }

        NpgsqlConnection connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        NpgsqlTransaction? transaction = null;
        try
        {
            if (inTransaction)
            {
                transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
            }

            return new OrganizationDbSession(connection, transaction, organizationId.Value.ToString("D"), contextPinned: false);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }

            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Creates the batch holding the tenant pin (command 0) and <paramref name="commandText"/> (command 1) and returns
    /// command 1 so the caller can add parameters. Allowed once, on an unpinned deferred session.
    /// </summary>
    public NpgsqlBatchCommand CreateFirstCommand(string commandText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        if (_contextPinned || _batch is not null)
        {
            throw new InvalidOperationException("The first command can only be created once on an unpinned deferred session.");
        }

        NpgsqlBatch batch = new(_connection, _transaction);
        NpgsqlBatchCommand pin = new(TenancySql.SetTenantOrganizationContext);
        _ = pin.Parameters.AddWithValue(_organizationText);
        NpgsqlBatchCommand first = new(commandText);
        batch.BatchCommands.Add(pin);
        batch.BatchCommands.Add(first);
        _batch = batch;
        return first;
    }

    /// <summary>
    /// Adds a further command to the pending first batch, so that it shares the round trip. It still runs as its own statement,
    /// with its own READ COMMITTED snapshot; the reader reaches its result set with <c>NextResultAsync</c>.
    /// </summary>
    public NpgsqlBatchCommand AddToFirstBatch(string commandText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        if (_contextPinned || _batch is null)
        {
            throw new InvalidOperationException("A command can only be added to a pending first batch.");
        }

        NpgsqlBatchCommand next = new(commandText);
        _batch.BatchCommands.Add(next);
        return next;
    }

    /// <summary>Executes the pin and the first command; returns the reader positioned on the caller's result set.</summary>
    public async Task<NpgsqlDataReader> ExecuteFirstReaderAsync(CancellationToken ct = default)
        => await this.ExecuteFirstCoreAsync(ct).ConfigureAwait(false);

    /// <summary>Executes the pin and the first command; returns the first column of the first row, or <see langword="null"/>.</summary>
    public async Task<object?> ExecuteFirstScalarAsync(CancellationToken ct = default)
    {
        NpgsqlDataReader reader = await this.ExecuteFirstCoreAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return reader.GetValue(0);
        }
    }

    /// <summary>Executes the pin and the first command; returns the rows affected by the first command only.</summary>
    public async Task<int> ExecuteFirstNonQueryAsync(CancellationToken ct = default)
    {
        NpgsqlDataReader reader = await this.ExecuteFirstCoreAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.NextResultAsync(ct).ConfigureAwait(false))
            {
            }
        }

        return _batch!.BatchCommands[1].RecordsAffected;
    }

    private async Task<NpgsqlDataReader> ExecuteFirstCoreAsync(CancellationToken ct)
    {
        if (_contextPinned || _batch is null)
        {
            throw new InvalidOperationException("No pending first command on this session.");
        }

        NpgsqlDataReader? reader = null;
        try
        {
            reader = await _batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)
                || !string.Equals(reader.GetString(0), _organizationText, StringComparison.Ordinal)
                || await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                throw new InvalidOperationException("Tenant context pin was not confirmed by the database.");
            }

            // Advance to the caller's result set. A command that returns no result set (UPDATE/INSERT without
            // RETURNING) yields false here; the pin row above already proves the pin ran first in this
            // transaction and any failure of the caller's command would have thrown.
            _ = await reader.NextResultAsync(ct).ConfigureAwait(false);

            _contextPinned = true;
            return reader;
        }
        catch
        {
            if (reader is not null)
            {
                await reader.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
    }

    private NpgsqlTransaction RequireTransaction()
    {
        if (_transaction is null)
        {
            throw new InvalidOperationException("A read session has no transaction; only its one batch carries the tenant pin.");
        }

        if (!_contextPinned)
        {
            throw new InvalidOperationException("The tenant context is not pinned yet; run the first command through the session first.");
        }

        return _transaction;
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        NpgsqlTransaction transaction = _transaction ?? throw new InvalidOperationException("A read session has nothing to commit.");
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        _committed = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!_committed && _transaction is not null)
            {
                await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Ignore rollback errors on already-aborted/closed connections.
        }
        finally
        {
            _batch?.Dispose();
            if (_transaction is not null)
            {
                await _transaction.DisposeAsync().ConfigureAwait(false);
            }

            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
