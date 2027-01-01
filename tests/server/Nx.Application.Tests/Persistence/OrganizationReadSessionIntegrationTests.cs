// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Application.Tests.Persistence;

/// <summary>
/// The pin of a read session lives only as long as its one batch: whatever happens to the batch, the next user of the connection has
/// no organization. The pool holds one connection and does not reset it on return, so a setting that outlived the batch would stay.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class OrganizationReadSessionIntegrationTests : IAsyncLifetime
{
    private const string CountRooms = "SELECT count(*) FROM room";

    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(30);

    private SendPathHarness _harness = null!;
    private NpgsqlDataSource _one = null!;
    private OrganizationId _organization;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);
        NpgsqlConnectionStringBuilder single = new(_harness.RuntimeConnectionString)
        {
            MaxPoolSize = 1,
            MinPoolSize = 1,
            NoResetOnClose = true,
        };
        _one = PostgresDataSourceFactory.Create(single.ConnectionString);

        (_organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("pin", 2).ConfigureAwait(false);
        _ = await _harness.CreateChannelAsync(_organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_one is not null)
        {
            await _one.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Read_SeesItsOrganization_AndLeavesNoPinBehind()
    {
        int backend = await this.BackendAsync().ConfigureAwait(true);

        object? seen = await this.ReadAsync(CountRooms, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1L, seen);
        await this.AssertUnpinnedAsync(backend).ConfigureAwait(true);
    }

    [Fact]
    public async Task FailedRead_LeavesNoPinBehind()
    {
        int backend = await this.BackendAsync().ConfigureAwait(true);

        PostgresException failure = await Assert
            .ThrowsAsync<PostgresException>(() => this.ReadAsync("SELECT 1 / (count(*) - count(*)) FROM room", CancellationToken.None))
            .ConfigureAwait(true);

        Assert.Equal(PostgresErrorCodes.DivisionByZero, failure.SqlState);
        await this.AssertUnpinnedAsync(backend).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReadCancelledMidway_LeavesNoPinBehind()
    {
        int backend = await this.BackendAsync().ConfigureAwait(true);
        using CancellationTokenSource cancel = new();

        Task<object?> read = this.ReadAsync("SELECT count(*) FROM room, pg_sleep(120)", cancel.Token);
        using (CancellationTokenSource bound = new(s_bound))
        {
            // The batch must be inside its query, past the pin, when it is cancelled.
            while (!await _harness.AdminScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pid = $1 AND wait_event = 'PgSleep')", backend).ConfigureAwait(true))
            {
                await Task.Delay(20, bound.Token).ConfigureAwait(true);
            }
        }

        await cancel.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(s_bound)).ConfigureAwait(true);
        await this.AssertUnpinnedAsync(backend).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReadSession_RefusesAnythingAfterItsBatch()
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_one, _organization).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            _ = session.CreateFirstCommand(CountRooms);
            _ = await session.ExecuteFirstScalarAsync().ConfigureAwait(true);

            _ = Assert.Throws<InvalidOperationException>(() => session.Connection);
            _ = Assert.Throws<InvalidOperationException>(() => session.Transaction);
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => session.CommitAsync()).ConfigureAwait(true);
        }
    }

    private async Task<object?> ReadAsync(string sql, CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_one, _organization, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            _ = session.CreateFirstCommand(sql);
            return await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<int> BackendAsync()
    {
        using NpgsqlCommand command = _one.CreateCommand("SELECT pg_backend_pid()");
        return (int)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    // The same server connection as the read's, with no organization set: the pin's setting is back to empty and row-level
    // security refuses the query (the policy cannot read an empty organization id), so no row comes back.
    private async Task AssertUnpinnedAsync(int backend)
    {
        Assert.Equal(backend, await this.BackendAsync().ConfigureAwait(false));

        using NpgsqlCommand setting = _one.CreateCommand("SELECT coalesce(current_setting('nx.organization_id', true), '')");
        Assert.Equal(string.Empty, await setting.ExecuteScalarAsync().ConfigureAwait(false));

        using NpgsqlCommand rooms = _one.CreateCommand(CountRooms);
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(rooms.ExecuteScalarAsync).ConfigureAwait(false);
        Assert.Equal(PostgresErrorCodes.InvalidTextRepresentation, refused.SqlState);
    }
}
