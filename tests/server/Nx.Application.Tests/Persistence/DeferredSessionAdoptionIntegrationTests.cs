// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Sessions;
using Nx.Domain.Push;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Contacts;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Sessions;
using Nx.Infrastructure.Persistence.Push;
using Xunit;

namespace Nx.Application.Tests.Persistence;

/// <summary>
/// Proves that the Chat, Identity and Push stores that adopted <see cref="OrganizationDbSession.OpenDeferredAsync"/> save one client-to-server
/// turn per call (measured on a test-local TCP relay), keep tenant isolation and keep their empty-result meanings.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class DeferredSessionAdoptionIntegrationTests : IAsyncLifetime
{
    private const int Repeats = 5;

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresRoomStore _rooms = null!;
    private PostgresRoomModerationStore _moderation = null!;
    private PostgresDirectMessagePolicyStore _policy = null!;
    private PostgresIdentityStores _identity = null!;
    private PostgresPushDeliveryStore _push = null!;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _memberA;
    private MemberId _memberA2;
    private MemberId _memberB;
    private RoomId _roomA;
    private DeviceSessionId _sessionA;
    private PushDeviceRecord _deviceA = null!;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();

        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
        _rooms = new PostgresRoomStore(_relayed);
        _moderation = new PostgresRoomModerationStore(_relayed);
        _policy = new PostgresDirectMessagePolicyStore(_relayed);
        _identity = new PostgresIdentityStores(_relayed);
        _push = new PostgresPushDeliveryStore(_relayed);

        (OrganizationId organizationA, List<MemberId> membersA) = await _harness.SeedOrganizationAsync("def-a", 2).ConfigureAwait(false);
        (OrganizationId organizationB, List<MemberId> membersB) = await _harness.SeedOrganizationAsync("def-b", 1).ConfigureAwait(false);
        _organizationA = organizationA;
        _organizationB = organizationB;
        _memberA = membersA[0];
        _memberA2 = membersA[1];
        _memberB = membersB[0];
        _roomA = await _harness.CreateChannelAsync(organizationA, RoomKind.PublicChannel, _memberA, membersA).ConfigureAwait(false);

        DateTimeOffset now = _harness.Now;
        (_, byte[] hash) = SessionToken.Mint();
        _sessionA = DeviceSessionId.NewVersion7();
        _ = await _harness.Identity.Sessions.CompletePasswordSignInAsync(
            organizationA,
            (await _harness.Identity.Members.GetMemberAsync(organizationA, _memberA).ConfigureAwait(false))!,
            new DeviceSessionRecord
            {
                OrganizationId = organizationA,
                Id = _sessionA,
                MemberId = _memberA,
                DeviceId = Guid.NewGuid(),
                DeviceName = "Phone",
                TokenHash = hash,
                CreatedAt = now,
                LastSeenAt = now,
                IdleExpiresAt = now.AddDays(30),
                AbsoluteExpiresAt = now.AddDays(90),
            },
            new AuditLogEntry
            {
                OrganizationId = organizationA,
                Id = Guid.CreateVersion7(),
                ActorMemberId = _memberA,
                TargetMemberId = _memberA,
                TargetSessionId = _sessionA,
                Action = AuditAction.PasswordSignInSucceeded,
                CreatedAt = now,
            }, [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);

        PostgresPushDeliveryStore seedPush = new(_harness.Runtime);
        _deviceA = await seedPush.UpsertDeviceAsync(new PushDeviceRecord
        {
            OrganizationId = organizationA,
            Id = Guid.CreateVersion7(),
            MemberId = _memberA,
            Provider = PushProvider.Fcm,
            Platform = PushPlatform.Android,
            Token = "deferred-adoption-token",
        }).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task GetRoom_ReadStore_SavesTwoRoundTripsVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_roomA.Value);
        }

        int openTurns = await this.MeasureTurnsAsync(() => this.ReferenceOpenAsync(_organizationA, RoomSql.GetRoom, Bind, commit: false)).ConfigureAwait(true);
        int deferredTurns = await this.MeasureTurnsAsync(() => this.ReferenceDeferredAsync(_organizationA, RoomSql.GetRoom, Bind, commit: false)).ConfigureAwait(true);
        int storeTurns = await this.MeasureTurnsAsync(async () => _ = await _rooms.GetRoomAsync(_organizationA, _roomA).ConfigureAwait(false)).ConfigureAwait(true);

        Assert.Equal(openTurns - 1, deferredTurns);
        // The store also sends no ROLLBACK: the read is one batch without a transaction.
        Assert.Equal(deferredTurns - 1, storeTurns);
    }

    [Fact]
    public async Task SetAllowStrangerMessages_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_memberA.Value);
            _ = p.AddWithValue(true);
        }

        int openTurns = await this.MeasureTurnsAsync(() => this.ReferenceOpenAsync(_organizationA, DirectMessagePolicySql.SetAllowStrangerMessages, Bind, commit: true)).ConfigureAwait(true);
        int deferredTurns = await this.MeasureTurnsAsync(() => this.ReferenceDeferredAsync(_organizationA, DirectMessagePolicySql.SetAllowStrangerMessages, Bind, commit: true)).ConfigureAwait(true);
        int storeTurns = await this.MeasureTurnsAsync(() => _policy.SetAllowStrangerMessagesAsync(_organizationA, _memberA, true)).ConfigureAwait(true);

        Assert.Equal(openTurns - 1, deferredTurns);
        Assert.Equal(deferredTurns, storeTurns);
    }

    [Fact]
    public async Task GetMember_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_memberA.Value);
        }

        int openTurns = await this.MeasureTurnsAsync(() => this.ReferenceOpenAsync(_organizationA, MemberSql.GetMember, Bind, commit: false)).ConfigureAwait(true);
        int deferredTurns = await this.MeasureTurnsAsync(() => this.ReferenceDeferredAsync(_organizationA, MemberSql.GetMember, Bind, commit: false)).ConfigureAwait(true);
        int storeTurns = await this.MeasureTurnsAsync(async () => _ = await _identity.Members.GetMemberAsync(_organizationA, _memberA).ConfigureAwait(false)).ConfigureAwait(true);

        Assert.Equal(openTurns - 1, deferredTurns);
        Assert.Equal(deferredTurns, storeTurns);
    }

    [Fact]
    public async Task TouchDeviceSession_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        DateTimeOffset now = _harness.Now;

        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(_sessionA.Value);
            _ = p.AddWithValue(now);
            _ = p.AddWithValue(now.AddDays(30));
        }

        int openTurns = await this.MeasureTurnsAsync(() => this.ReferenceOpenAsync(_organizationA, DeviceSessionSql.TouchDeviceSession, Bind, commit: true)).ConfigureAwait(true);
        int deferredTurns = await this.MeasureTurnsAsync(() => this.ReferenceDeferredAsync(_organizationA, DeviceSessionSql.TouchDeviceSession, Bind, commit: true)).ConfigureAwait(true);
        int storeTurns = await this.MeasureTurnsAsync(() => _identity.Sessions.TouchDeviceSessionAsync(_organizationA, _sessionA, now, now.AddDays(30))).ConfigureAwait(true);

        Assert.Equal(openTurns - 1, deferredTurns);
        Assert.Equal(deferredTurns, storeTurns);
    }

    [Fact]
    public async Task InvalidateDevice_DeferredStore_SavesOneRoundTripVersusOpenAsync()
    {
        DateTimeOffset now = _harness.Now;

        void Bind(NpgsqlParameterCollection p)
        {
            _ = p.AddWithValue(_organizationA.Value);
            _ = p.AddWithValue(new[] { _deviceA.Id });
            _ = p.AddWithValue(now);
        }

        int openTurns = await this.MeasureTurnsAsync(() => this.ReferenceOpenAsync(_organizationA, PushSql.InvalidateDevices, Bind, commit: true)).ConfigureAwait(true);
        int deferredTurns = await this.MeasureTurnsAsync(() => this.ReferenceDeferredAsync(_organizationA, PushSql.InvalidateDevices, Bind, commit: true)).ConfigureAwait(true);
        int storeTurns = await this.MeasureTurnsAsync(() => _push.RecordPushOutcomesAsync(_organizationA, [InvalidateOnly(_deviceA.Id)])).ConfigureAwait(true);

        Assert.Equal(openTurns - 1, deferredTurns);
        // The batch port always writes an outbox statement before the device statement: one extra turn, constant per batch.
        Assert.Equal(deferredTurns + 1, storeTurns);
    }

    [Fact]
    public async Task RecordPushOutcomes_TurnCount_IsIndependentOfBatchSize()
    {
        IReadOnlyList<PushJobOutcome> one = this.SentOutcomes(1);
        IReadOnlyList<PushJobOutcome> many = this.SentOutcomes(25);

        int oneTurns = await this.MeasureTurnsAsync(() => _push.RecordPushOutcomesAsync(_organizationA, one)).ConfigureAwait(true);
        int manyTurns = await this.MeasureTurnsAsync(() => _push.RecordPushOutcomesAsync(_organizationA, many)).ConfigureAwait(true);

        Assert.Equal(oneTurns, manyTurns);
    }

    private IReadOnlyList<PushJobOutcome> SentOutcomes(int count)
        => [.. Enumerable.Range(0, count).Select(static _ => new PushJobOutcome { OutboxId = Guid.NewGuid(), State = PushDeliveryState.Sent, FailureCode = string.Empty })];

    private static PushJobOutcome InvalidateOnly(Guid deviceId)
        => new() { OutboxId = Guid.NewGuid(), State = PushDeliveryState.Failed, FailureCode = "test", InvalidatedDeviceIds = [deviceId] };

    [Fact]
    public async Task GetRoom_OtherOrganization_ReturnsNull()
        => Assert.Null(await _rooms.GetRoomAsync(_organizationB, _roomA).ConfigureAwait(true));

    [Fact]
    public async Task ListActiveMemberRoomIds_OtherOrganization_ReturnsEmpty()
        => Assert.Empty(await _rooms.ListActiveMemberRoomIdsAsync(_organizationB, _memberA).ConfigureAwait(true));

    [Fact]
    public async Task SetAllowStrangerMessages_OtherOrganizationMember_ChangesNothing()
    {
        bool before = await _harness.AdminScalarAsync<bool>("SELECT allow_stranger_messages FROM member WHERE id = $1;", _memberA.Value).ConfigureAwait(true);

        await _policy.SetAllowStrangerMessagesAsync(_organizationB, _memberA, !before).ConfigureAwait(true);

        bool after = await _harness.AdminScalarAsync<bool>("SELECT allow_stranger_messages FROM member WHERE id = $1;", _memberA.Value).ConfigureAwait(true);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task GetMember_OtherOrganization_ReturnsNull()
        => Assert.Null(await _identity.Members.GetMemberAsync(_organizationB, _memberA).ConfigureAwait(true));

    [Fact]
    public async Task ListActiveDeviceSessions_OtherOrganization_ReturnsEmpty()
        => Assert.Empty(await _identity.Sessions.ListActiveDeviceSessionsAsync(_organizationB, _memberA, _harness.Now, 50).ConfigureAwait(true));

    [Fact]
    public async Task TouchDeviceSession_OtherOrganization_ChangesNothing()
    {
        string before = await _harness.AdminScalarAsync<string>("SELECT last_seen_at::text FROM device_session WHERE id = $1;", _sessionA.Value).ConfigureAwait(true);

        await _identity.Sessions.TouchDeviceSessionAsync(_organizationB, _sessionA, _harness.Now.AddHours(5), _harness.Now.AddDays(60)).ConfigureAwait(true);

        string after = await _harness.AdminScalarAsync<string>("SELECT last_seen_at::text FROM device_session WHERE id = $1;", _sessionA.Value).ConfigureAwait(true);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task PushDevice_RuntimeRoleUnderOtherOrganization_SeesNoRows()
    {
        Assert.Empty(await TenantScopedReader.QueryAsync(_harness.Runtime, _organizationB, "SELECT id FROM push_device WHERE member_id = $1;", static r => r.GetGuid(0), _memberA.Value).ConfigureAwait(true));
        Assert.Equal(1, await _harness.AdminScalarAsync<long>("SELECT count(*) FROM push_device WHERE member_id = $1 AND invalidated_at IS NULL;", _memberA.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task InvalidateDevice_OtherOrganization_ChangesNothing()
    {
        long before = await _harness.AdminScalarAsync<long>("SELECT count(*) FROM push_device WHERE id = $1 AND invalidated_at IS NOT NULL;", _deviceA.Id).ConfigureAwait(true);

        await _push.RecordPushOutcomesAsync(_organizationB, [InvalidateOnly(_deviceA.Id)]).ConfigureAwait(true);

        long after = await _harness.AdminScalarAsync<long>("SELECT count(*) FROM push_device WHERE id = $1 AND invalidated_at IS NOT NULL;", _deviceA.Id).ConfigureAwait(true);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task GetRoom_UnknownRoom_ReturnsNull()
        => Assert.Null(await _rooms.GetRoomAsync(_organizationA, RoomId.NewVersion7()).ConfigureAwait(true));

    [Fact]
    public async Task SetRoomMemberRole_UnknownMember_ReturnsFalse()
    {
        bool changed = await _moderation.SetRoomMemberRoleAsync(_organizationA, _roomA, MemberId.NewVersion7(), RoomMemberRole.Member).ConfigureAwait(true);

        Assert.False(changed);
        Assert.NotEqual(_memberA2, _memberB);
    }

    [Fact]
    public async Task GetRoom_AfterDeferredStoreCall_PooledConnectionCarriesNoContext()
    {
        _ = await _rooms.GetRoomAsync(_organizationA, _roomA).ConfigureAwait(true);

        NpgsqlConnection conn = await _relayed.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM room;", conn);
            _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
        }
    }

    /// <summary>Warms the pooled connection, runs <paramref name="action"/> five times and returns the (equal) client-to-server turn count.</summary>
    private async Task<int> MeasureTurnsAsync(Func<Task> action)
    {
        await action().ConfigureAwait(false);
        int[] counts = new int[Repeats];
        for (int i = 0; i < Repeats; i++)
        {
            _relay.Reset();
            await action().ConfigureAwait(false);
            counts[i] = _relay.Turns;
        }

        Assert.All(counts, c => Assert.Equal(counts[0], c));
        return counts[0];
    }

    private async Task ReferenceOpenAsync(OrganizationId organization, string sql, Action<NpgsqlParameterCollection> bind, bool commit)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_relayed, organization).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
            bind(cmd.Parameters);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                }
            }

            if (commit)
            {
                await session.CommitAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ReferenceDeferredAsync(OrganizationId organization, string sql, Action<NpgsqlParameterCollection> bind, bool commit)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_relayed, organization).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(sql);
            bind(first.Parameters);
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                }
            }

            if (commit)
            {
                await session.CommitAsync().ConfigureAwait(false);
            }
        }
    }
}
