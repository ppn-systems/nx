// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Opens a PostgreSQL connection + transaction and pins <c>nx.organization_id</c> transaction-locally
/// so PostgreSQL <c>FORCE ROW LEVEL SECURITY</c> enforces tenant isolation at the database boundary.
/// </summary>
internal sealed class OrganizationDbSession : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;
    private bool _committed;
    private bool _disposed;

    private OrganizationDbSession(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public NpgsqlConnection Connection => _connection;

    public NpgsqlTransaction Transaction => _transaction;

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
            using NpgsqlCommand cmd = new(IdentitySql.SetTenantOrganizationContext, connection, transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value.ToString("D"));
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return new OrganizationDbSession(connection, transaction);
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

    public async Task CommitAsync(CancellationToken ct = default)
    {
        await _transaction.CommitAsync(ct).ConfigureAwait(false);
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
            if (!_committed)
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
            await _transaction.DisposeAsync().ConfigureAwait(false);
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
