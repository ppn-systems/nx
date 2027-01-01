// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Server.TestDoubles.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Friends;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Friends;

[Trait("Category", "Integration")]
public sealed class ChannelFriendRequestStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresChannelFriendRequestStore? _store;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
            MaxPoolSize = 64,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _store = new PostgresChannelFriendRequestStore(_runtimeDataSource);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task TryReserve_ConcurrentRequests_NeverExceedTheCap()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("cap").ConfigureAwait(true);

        ChannelFriendReservation[] results = await Task
            .WhenAll(Enumerable.Range(0, 32).Select(_ => _store!.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Lookup), 30, s_now)))
            .ConfigureAwait(true);

        Assert.Equal(30, results.Count(static r => r == ChannelFriendReservation.Reserved));
        Assert.Equal(2, results.Count(static r => r == ChannelFriendReservation.DailyCapReached));
        Assert.Equal(30L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_friend_request WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserve_SameContactTwice_SecondIsCooldownActive()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("cool").ConfigureAwait(true);

        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.CooldownActive, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, s_now.AddHours(23)).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-2"), 30, s_now.AddHours(23)).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, s_now.AddHours(25)).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserve_UnknownAccount_IsAccountNotFound()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedAsync("unk").ConfigureAwait(true);

        Assert.Equal(
            ChannelFriendReservation.AccountNotFound,
            await _store!.TryReserveAsync(Row(organization, member, Guid.NewGuid(), ChannelFriendRequestKind.Lookup), 30, s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserve_OtherOrganization_CannotSeeOrCountRows()
    {
        (OrganizationId a, MemberId memberA, Guid accountA) = await this.SeedAsync("alpha").ConfigureAwait(true);
        (OrganizationId b, MemberId memberB, Guid accountB) = await this.SeedAsync("beta").ConfigureAwait(true);
        ChannelFriendRequestRecord rowA = Row(a, memberA, accountA, ChannelFriendRequestKind.Lookup);
        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(rowA, 1, s_now).ConfigureAwait(true));

        Assert.NotNull(await _store.GetAsync(a, rowA.Id).ConfigureAwait(true));
        Assert.Null(await _store.GetAsync(b, rowA.Id).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(b, memberB, accountB, ChannelFriendRequestKind.Lookup), 1, s_now).ConfigureAwait(true));

        // Account of another organization is unknown.
        Assert.Equal(ChannelFriendReservation.AccountNotFound, await _store.TryReserveAsync(Row(b, memberB, accountA, ChannelFriendRequestKind.Lookup), 30, s_now).ConfigureAwait(true));
        Assert.False(await _store.SetOutcomeAsync(b, rowA.Id, ChannelFriendRequestStatus.Failed, null, "x", s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetOutcome_OnlyMovesAPendingRow()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("out").ConfigureAwait(true);
        ChannelFriendRequestRecord row = Row(organization, member, account, ChannelFriendRequestKind.Lookup);
        _ = await _store!.TryReserveAsync(row, 30, s_now).ConfigureAwait(true);

        Assert.True(await _store.SetOutcomeAsync(organization, row.Id, ChannelFriendRequestStatus.Found, "uid-9", null, s_now.AddSeconds(1)).ConfigureAwait(true));
        Assert.False(await _store.SetOutcomeAsync(organization, row.Id, ChannelFriendRequestStatus.Failed, null, "late", s_now.AddSeconds(2)).ConfigureAwait(true));

        ChannelFriendRequestRecord? stored = await _store.GetAsync(organization, row.Id).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestStatus.Found, stored!.Status);
        Assert.Equal("uid-9", stored.ProviderUserId);
        Assert.Null(stored.ErrorCode);
    }

    [Fact]
    public async Task GetBlockStreak_CountsOnlyBlockedRowsInWindow()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("blk").ConfigureAwait(true);
        foreach ((ChannelFriendRequestStatus status, TimeSpan age) in new (ChannelFriendRequestStatus, TimeSpan)[]
        {
            (ChannelFriendRequestStatus.Blocked, TimeSpan.FromHours(1)),
            (ChannelFriendRequestStatus.Blocked, TimeSpan.FromMinutes(5)),
            (ChannelFriendRequestStatus.Blocked, TimeSpan.FromHours(30)),
            (ChannelFriendRequestStatus.Failed, TimeSpan.FromMinutes(1)),
        })
        {
            await this.ExecAsync(
                $"INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, requested_by_member_id, created_at, updated_at) VALUES ('{organization.Value}', '{Guid.NewGuid()}', '{account}', 2, {(int)status}, '{member.Value}', '{s_now - age:O}', '{s_now - age:O}');").ConfigureAwait(true);
        }

        ChannelFriendBlockStreak streak = await _store!.GetBlockStreakAsync(organization, account, s_now - TimeSpan.FromHours(24)).ConfigureAwait(true);

        Assert.Equal(2, streak.Count);
        Assert.Equal(s_now - TimeSpan.FromMinutes(5), streak.LastBlockedAt);
    }

    [Fact]
    public async Task ExpireStale_FailsOldPendingRows_AndClearsThePhoneInTheCommand_OnlyForThatOrganization()
    {
        (OrganizationId alpha, MemberId memberAlpha, Guid accountAlpha) = await this.SeedAsync("expa").ConfigureAwait(true);
        (OrganizationId beta, MemberId memberBeta, Guid accountBeta) = await this.SeedAsync("expb").ConfigureAwait(true);
        Guid staleAlpha = await this.SeedPendingAsync(alpha, memberAlpha, accountAlpha, s_now).ConfigureAwait(true);
        Guid freshAlpha = await this.SeedPendingAsync(alpha, memberAlpha, accountAlpha, s_now.AddSeconds(100)).ConfigureAwait(true);
        Guid staleBeta = await this.SeedPendingAsync(beta, memberBeta, accountBeta, s_now).ConfigureAwait(true);
        DateTimeOffset later = s_now.AddSeconds(120);

        int expired = await _store!
            .ExpireStaleAsync(alpha, accountAlpha, later, ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace)
            .ConfigureAwait(true);

        Assert.Equal(1, expired);
        ChannelFriendRequestRecord stale = (await _store.GetAsync(alpha, staleAlpha).ConfigureAwait(true))!;
        Assert.Equal(ChannelFriendRequestStatus.Failed, stale.Status);
        Assert.Equal("expired", stale.ErrorCode);
        Assert.Equal(ChannelFriendRequestStatus.Pending, (await _store.GetAsync(alpha, freshAlpha).ConfigureAwait(true))!.Status);
        Assert.Equal(ChannelFriendRequestStatus.Pending, await this.ReadAsAdminAsync(beta, staleBeta).ConfigureAwait(true));

        Assert.Equal((short)5, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE organization_id = '{alpha.Value}' AND id = '{staleAlpha}';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_connector_command WHERE organization_id = '{alpha.Value}' AND id = '{staleAlpha}' AND result::text LIKE '%84912345678%';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_connector_command WHERE organization_id = '{alpha.Value}' AND id = '{freshAlpha}' AND state = 1 AND result::text LIKE '%84912345678%';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_connector_command WHERE organization_id = '{beta.Value}' AND id = '{staleBeta}' AND state = 1 AND result::text LIKE '%84912345678%';").ConfigureAwait(true));

        // The organization-wide variant (no channel account filter, used by the Host sweep) expires the rest of that organization only.
        Guid secondAccount = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{alpha.Value}', '{secondAccount}', 1, 'Zalo two', 2, '{memberAlpha.Value}');").ConfigureAwait(true);
        Guid otherAccountStale = await this.SeedPendingAsync(alpha, memberAlpha, secondAccount, s_now).ConfigureAwait(true);
        int swept = await _store.ExpireStaleAsync(alpha, null, later.AddMinutes(5), ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace).ConfigureAwait(true);
        Assert.Equal(2, swept);
        Assert.Equal(ChannelFriendRequestStatus.Failed, (await _store.GetAsync(alpha, otherAccountStale).ConfigureAwait(true))!.Status);
        Assert.Equal(ChannelFriendRequestStatus.Failed, (await _store.GetAsync(alpha, freshAlpha).ConfigureAwait(true))!.Status);
        Assert.Equal(ChannelFriendRequestStatus.Pending, await this.ReadAsAdminAsync(beta, staleBeta).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_connector_command WHERE organization_id = '{alpha.Value}' AND result::text LIKE '%84912345678%';").ConfigureAwait(true));

        // The expired row still counts against the daily cap (fail-closed).
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(alpha, memberAlpha, accountAlpha, ChannelFriendRequestKind.Lookup), 3, later).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.DailyCapReached, await _store.TryReserveAsync(Row(alpha, memberAlpha, accountAlpha, ChannelFriendRequestKind.Lookup), 3, later).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserveUndo_OnASentRow_InsertsAPendingUndoRow_AndLeavesCapCountsUnchanged()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo1").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(organization, member, account, "uid-1", s_now).ConfigureAwait(true);
        ChannelFriendRequestRecord undo = UndoRow(organization, member, account, sent, "uid-1");

        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true));

        ChannelFriendRequestRecord stored = (await _store.GetAsync(organization, undo.Id).ConfigureAwait(true))!;
        Assert.Equal(ChannelFriendRequestKind.Undo, stored.Kind);
        Assert.Equal(ChannelFriendRequestStatus.Pending, stored.Status);
        Assert.Equal(sent, stored.RelatedRequestId);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_friend_request WHERE organization_id = '{organization.Value}' AND kind = 2;").ConfigureAwait(true));

        // The undo row neither consumes the send cap (cap 1 is already used by the send row) nor the lookup cap.
        Assert.Equal(ChannelFriendReservation.DailyCapReached, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-2"), 1, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Lookup), 1, s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserveUndo_ConcurrentRequests_ExactlyOneIsReserved()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo2").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(organization, member, account, "uid-1", s_now).ConfigureAwait(true);

        ChannelFriendReservation[] results = await Task
            .WhenAll(Enumerable.Range(0, 16).Select(_ => _store!.TryReserveUndoAsync(UndoRow(organization, member, account, sent, "uid-1"), s_now)))
            .ConfigureAwait(true);

        Assert.Equal(1, results.Count(static r => r == ChannelFriendReservation.Reserved));
        Assert.Equal(15, results.Count(static r => r == ChannelFriendReservation.TargetNotUndoable));
    }

    [Fact]
    public async Task TryReserveUndo_OnNonSentOrForeignRow_IsTargetNotUndoable()
    {
        (OrganizationId alpha, MemberId memberAlpha, Guid accountAlpha) = await this.SeedAsync("undo3a").ConfigureAwait(true);
        (OrganizationId beta, MemberId memberBeta, Guid accountBeta) = await this.SeedAsync("undo3b").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(alpha, memberAlpha, accountAlpha, "uid-1", s_now).ConfigureAwait(true);
        Guid pending = await this.SeedPendingAsync(alpha, memberAlpha, accountAlpha, s_now).ConfigureAwait(true);
        Guid secondAccount = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{alpha.Value}', '{secondAccount}', 1, 'Zalo two', 2, '{memberAlpha.Value}');").ConfigureAwait(true);

        // Other channel account of the same organization.
        Assert.Equal(ChannelFriendReservation.TargetNotUndoable, await _store!.TryReserveUndoAsync(UndoRow(alpha, memberAlpha, secondAccount, sent, "uid-1"), s_now).ConfigureAwait(true));

        // Wrong provider id.
        Assert.Equal(ChannelFriendReservation.TargetNotUndoable, await _store.TryReserveUndoAsync(UndoRow(alpha, memberAlpha, accountAlpha, sent, "uid-other"), s_now).ConfigureAwait(true));

        // A lookup row (kind 1, status pending) is not a sent request.
        Assert.Equal(ChannelFriendReservation.TargetNotUndoable, await _store.TryReserveUndoAsync(UndoRow(alpha, memberAlpha, accountAlpha, pending, "uid-1"), s_now).ConfigureAwait(true));

        // Unknown id.
        Assert.Equal(ChannelFriendReservation.TargetNotUndoable, await _store.TryReserveUndoAsync(UndoRow(alpha, memberAlpha, accountAlpha, Guid.NewGuid(), "uid-1"), s_now).ConfigureAwait(true));

        // Organization isolation: the send row of alpha is invisible to beta.
        Assert.Equal(ChannelFriendReservation.TargetNotUndoable, await _store.TryReserveUndoAsync(UndoRow(beta, memberBeta, accountBeta, sent, "uid-1"), s_now).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_friend_request WHERE kind = 3;").ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserve_WithKindUndo_Throws()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo4").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ArgumentException>(() => _store!.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Undo), 30, s_now)).ConfigureAwait(true);
    }

    [Fact]
    public async Task CompleteUndo_MovesBothRowsToWithdrawn_InOneStatement()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo5").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(organization, member, account, "uid-1", s_now).ConfigureAwait(true);
        ChannelFriendRequestRecord undo = UndoRow(organization, member, account, sent, "uid-1");
        _ = await _store!.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true);

        Assert.True(await _store.CompleteUndoAsync(organization, undo.Id, s_now.AddSeconds(5)).ConfigureAwait(true));

        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, (await _store.GetAsync(organization, undo.Id).ConfigureAwait(true))!.Status);
        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, (await _store.GetAsync(organization, sent).ConfigureAwait(true))!.Status);
        Assert.False(await _store.CompleteUndoAsync(organization, undo.Id, s_now.AddSeconds(6)).ConfigureAwait(true));
    }

    [Fact]
    public async Task CompleteUndo_OtherOrganization_ChangesNothing()
    {
        (OrganizationId alpha, MemberId memberAlpha, Guid accountAlpha) = await this.SeedAsync("undo6a").ConfigureAwait(true);
        (OrganizationId beta, _, _) = await this.SeedAsync("undo6b").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(alpha, memberAlpha, accountAlpha, "uid-1", s_now).ConfigureAwait(true);
        ChannelFriendRequestRecord undo = UndoRow(alpha, memberAlpha, accountAlpha, sent, "uid-1");
        _ = await _store!.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true);

        Assert.False(await _store.CompleteUndoAsync(beta, undo.Id, s_now).ConfigureAwait(true));

        Assert.Equal(ChannelFriendRequestStatus.Pending, await this.ReadAsAdminAsync(alpha, undo.Id).ConfigureAwait(true));
        Assert.Equal(ChannelFriendRequestStatus.Sent, await this.ReadAsAdminAsync(alpha, sent).ConfigureAwait(true));
    }

    [Fact]
    public async Task CompleteUndo_UndoRowExpiredWhileInFlight_StillWithdrawsTheSendRow()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo9").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(organization, member, account, "uid-1", s_now).ConfigureAwait(true);
        ChannelFriendRequestRecord undo = UndoRow(organization, member, account, sent, "uid-1");
        _ = await _store!.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true);
        Assert.Equal(1, await _store.ExpireStaleAsync(organization, account, s_now.AddHours(1), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)).ConfigureAwait(true));

        Assert.True(await _store.CompleteUndoAsync(organization, undo.Id, s_now.AddHours(1)).ConfigureAwait(true));

        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, await this.ReadAsAdminAsync(organization, sent).ConfigureAwait(true));
        ChannelFriendRequestRecord stored = (await _store.GetAsync(organization, undo.Id).ConfigureAwait(true))!;
        Assert.Equal(ChannelFriendRequestStatus.Failed, stored.Status);
        Assert.Equal("expired", stored.ErrorCode);
        Assert.False(await _store.CompleteUndoAsync(organization, undo.Id, s_now.AddHours(1)).ConfigureAwait(true));
    }

    [Fact]
    public async Task CompleteUndo_NonFailedRowWithExpiredErrorCode_DoesNotWithdraw()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo9b").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(organization, member, account, "uid-1", s_now).ConfigureAwait(true);
        ChannelFriendRequestRecord undo = UndoRow(organization, member, account, sent, "uid-1");
        _ = await _store!.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true);
        Assert.True(await _store.SetOutcomeAsync(organization, undo.Id, ChannelFriendRequestStatus.Withdrawn, null, "expired", s_now).ConfigureAwait(true));

        Assert.False(await _store.CompleteUndoAsync(organization, undo.Id, s_now.AddHours(1)).ConfigureAwait(true));

        Assert.Equal(ChannelFriendRequestStatus.Sent, await this.ReadAsAdminAsync(organization, sent).ConfigureAwait(true));
    }

    [Fact]
    public async Task CompleteUndo_ExpiredUndoRowOfAnotherOrganization_ChangesNothing()
    {
        (OrganizationId alpha, MemberId memberAlpha, Guid accountAlpha) = await this.SeedAsync("undo10a").ConfigureAwait(true);
        (OrganizationId beta, _, _) = await this.SeedAsync("undo10b").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(alpha, memberAlpha, accountAlpha, "uid-1", s_now).ConfigureAwait(true);
        ChannelFriendRequestRecord undo = UndoRow(alpha, memberAlpha, accountAlpha, sent, "uid-1");
        _ = await _store!.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true);
        Assert.Equal(1, await _store.ExpireStaleAsync(alpha, accountAlpha, s_now.AddHours(1), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)).ConfigureAwait(true));

        Assert.False(await _store.CompleteUndoAsync(beta, undo.Id, s_now.AddHours(1)).ConfigureAwait(true));

        Assert.Equal(ChannelFriendRequestStatus.Sent, await this.ReadAsAdminAsync(alpha, sent).ConfigureAwait(true));
        Assert.Equal(ChannelFriendRequestStatus.Failed, await this.ReadAsAdminAsync(alpha, undo.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task CompleteUndo_ExpiredUndo_DoesNotChangeCapOrCooldown()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo11").ConfigureAwait(true);
        ChannelFriendRequestRecord first = Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1");
        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(first, 1, s_now).ConfigureAwait(true));
        Assert.True(await _store.SetOutcomeAsync(organization, first.Id, ChannelFriendRequestStatus.Sent, null, null, s_now).ConfigureAwait(true));
        ChannelFriendRequestRecord undo = UndoRow(organization, member, account, first.Id, "uid-1");
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true));
        DateTimeOffset later = s_now.AddHours(1);
        Assert.Equal(1, await _store.ExpireStaleAsync(organization, account, later, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)).ConfigureAwait(true));

        ChannelFriendReservation capBefore = await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-2"), 1, later).ConfigureAwait(true);
        ChannelFriendReservation cooldownBefore = await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, later).ConfigureAwait(true);
        Assert.True(await _store.CompleteUndoAsync(organization, undo.Id, later).ConfigureAwait(true));
        ChannelFriendReservation capAfter = await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-2"), 1, later).ConfigureAwait(true);
        ChannelFriendReservation cooldownAfter = await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, later).ConfigureAwait(true);

        Assert.Equal(ChannelFriendReservation.DailyCapReached, capBefore);
        Assert.Equal(capBefore, capAfter);
        Assert.Equal(cooldownBefore, cooldownAfter);
    }

    [Fact]
    public async Task CompleteUndo_AfterTheUndoRowFailed_ReturnsFalse()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo7").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(organization, member, account, "uid-1", s_now).ConfigureAwait(true);
        ChannelFriendRequestRecord undo = UndoRow(organization, member, account, sent, "uid-1");
        _ = await _store!.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true);
        Assert.True(await _store.SetOutcomeAsync(organization, undo.Id, ChannelFriendRequestStatus.Failed, null, "rejected", s_now).ConfigureAwait(true));

        Assert.False(await _store.CompleteUndoAsync(organization, undo.Id, s_now).ConfigureAwait(true));

        Assert.Equal(ChannelFriendRequestStatus.Sent, await this.ReadAsAdminAsync(organization, sent).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveUndoAsync(UndoRow(organization, member, account, sent, "uid-1"), s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task CountInWindow_AfterWithdrawal_StillCountsTheSendRow()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo8").ConfigureAwait(true);
        ChannelFriendRequestRecord first = Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1");
        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(first, 3, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-2"), 3, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-3"), 3, s_now).ConfigureAwait(true));
        Assert.True(await _store.SetOutcomeAsync(organization, first.Id, ChannelFriendRequestStatus.Sent, null, null, s_now).ConfigureAwait(true));
        ChannelFriendRequestRecord undo = UndoRow(organization, member, account, first.Id, "uid-1");
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveUndoAsync(undo, s_now).ConfigureAwait(true));
        Assert.True(await _store.CompleteUndoAsync(organization, undo.Id, s_now).ConfigureAwait(true));

        Assert.Equal(ChannelFriendReservation.DailyCapReached, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-4"), 3, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.CooldownActive, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, s_now.AddHours(1)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ExpireStale_ExpiresUndoCommands_AndFailsTheUndoRow_ForEveryAccountWhenNoAccountFilterIsGiven()
    {
        (OrganizationId alpha, MemberId memberAlpha, Guid accountAlpha) = await this.SeedAsync("undo9a").ConfigureAwait(true);
        (OrganizationId beta, MemberId memberBeta, Guid accountBeta) = await this.SeedAsync("undo9b").ConfigureAwait(true);
        Guid sentAlpha = await this.SeedSentAsync(alpha, memberAlpha, accountAlpha, "uid-1", s_now.AddHours(-1)).ConfigureAwait(true);
        Guid sentBeta = await this.SeedSentAsync(beta, memberBeta, accountBeta, "uid-1", s_now.AddHours(-1)).ConfigureAwait(true);
        Guid undoAlpha = await this.SeedUndoWithCommandAsync(alpha, memberAlpha, accountAlpha, sentAlpha, "uid-1", s_now).ConfigureAwait(true);
        Guid undoBeta = await this.SeedUndoWithCommandAsync(beta, memberBeta, accountBeta, sentBeta, "uid-1", s_now).ConfigureAwait(true);

        int expired = await _store!
            .ExpireStaleAsync(alpha, null, s_now.AddSeconds(120), ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace)
            .ConfigureAwait(true);

        Assert.Equal(1, expired);
        ChannelFriendRequestRecord row = (await _store.GetAsync(alpha, undoAlpha).ConfigureAwait(true))!;
        Assert.Equal(ChannelFriendRequestStatus.Failed, row.Status);
        Assert.Equal("expired", row.ErrorCode);
        Assert.Equal(ChannelFriendRequestStatus.Sent, await this.ReadAsAdminAsync(alpha, sentAlpha).ConfigureAwait(true));
        Assert.Equal((short)5, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE organization_id = '{alpha.Value}' AND id = '{undoAlpha}';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_connector_command WHERE organization_id = '{alpha.Value}' AND id = '{undoAlpha}' AND result::text LIKE '%uid-1%';").ConfigureAwait(true));

        // The other organization is untouched.
        Assert.Equal(ChannelFriendRequestStatus.Pending, await this.ReadAsAdminAsync(beta, undoBeta).ConfigureAwait(true));
        Assert.Equal((short)1, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE organization_id = '{beta.Value}' AND id = '{undoBeta}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task CheckConstraints_AcceptKind3AndStatus7_AndRejectKind4AndStatus8()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("undo10").ConfigureAwait(true);
        string insert = $"INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, requested_by_member_id, created_at, updated_at) VALUES ('{organization.Value}', '{{0}}', '{account}', {{1}}, {{2}}, '{member.Value}', '{s_now:O}', '{s_now:O}');";

        await this.ExecAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, insert, Guid.NewGuid(), 3, 7)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, insert, Guid.NewGuid(), 4, 1))).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, insert, Guid.NewGuid(), 2, 8))).ConfigureAwait(true);
    }

    [Fact]
    public async Task Reservations_WriteOneAuditRowEach_VisibleOnlyToTheirOrganization()
    {
        (OrganizationId alpha, MemberId member, Guid account) = await this.SeedAsync("auda").ConfigureAwait(true);
        (OrganizationId beta, _, _) = await this.SeedAsync("audb").ConfigureAwait(true);
        Guid sent = await this.SeedSentAsync(alpha, member, account, "uid-1", s_now.AddHours(-48)).ConfigureAwait(true);
        ChannelFriendRequestRecord lookup = Row(alpha, member, account, ChannelFriendRequestKind.Lookup);
        ChannelFriendRequestRecord send = Row(alpha, member, account, ChannelFriendRequestKind.Send, "uid-2");
        ChannelFriendRequestRecord undo = UndoRow(alpha, member, account, sent, "uid-1");

        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(lookup, Audit(lookup, AuditAction.FriendLookupStarted), 30, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(send, Audit(send, AuditAction.FriendRequestStarted), 30, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveUndoAsync(undo, Audit(undo, AuditAction.FriendRequestWithdrawn), s_now).ConfigureAwait(true));

        PostgresAuditLogReader reader = new(_runtimeDataSource!);
        AuditLogQuery all = new() { Limit = 100 };
        AuditAction[] expected = [AuditAction.FriendLookupStarted, AuditAction.FriendRequestStarted, AuditAction.FriendRequestWithdrawn];
        Assert.Equal(
            expected,
            (await reader.ListAuditEntriesAsync(alpha, all).ConfigureAwait(true)).Select(static a => a.Entry.Action).Order());
        Assert.Empty(await reader.ListAuditEntriesAsync(beta, all).ConfigureAwait(true));
    }

    [Fact]
    public async Task RefusedOrRolledBackReservations_LeaveNeitherRowNorAudit()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("audr").ConfigureAwait(true);
        ChannelFriendRequestRecord first = Row(organization, member, account, ChannelFriendRequestKind.Lookup);
        AuditLogEntry firstAudit = Audit(first, AuditAction.FriendLookupStarted);
        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(first, firstAudit, 2, s_now).ConfigureAwait(true));

        // The audit insert fails (same id): the request row is rolled back with it.
        ChannelFriendRequestRecord second = Row(organization, member, account, ChannelFriendRequestKind.Lookup);
        _ = await Assert.ThrowsAsync<PostgresException>(() => _store.TryReserveAsync(second, firstAudit, 2, s_now)).ConfigureAwait(true);
        Assert.Null(await _store.GetAsync(organization, second.Id).ConfigureAwait(true));

        // The request insert fails (same id): no audit row is left behind.
        _ = await Assert.ThrowsAsync<PostgresException>(() => _store.TryReserveAsync(first, Audit(first, AuditAction.FriendLookupStarted), 2, s_now)).ConfigureAwait(true);

        // A refused reservation writes nothing by itself.
        Assert.Equal(ChannelFriendReservation.DailyCapReached, await _store.TryReserveAsync(second, Audit(second, AuditAction.FriendLookupStarted), 1, s_now).ConfigureAwait(true));

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_friend_request WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    private static AuditLogEntry Audit(ChannelFriendRequestRecord row, AuditAction action)
        => AuditLogEntry.Create(
            row.OrganizationId,
            row.RequestedByMemberId,
            action,
            s_now,
            targetKind: AuditTargetKind.ChannelAccount,
            targetId: row.ChannelAccountId);

    private async Task<Guid> SeedSentAsync(OrganizationId organization, MemberId member, Guid account, string providerUserId, DateTimeOffset createdAt)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, provider_user_id, requested_by_member_id, created_at, updated_at) VALUES ('{organization.Value}', '{id}', '{account}', 2, 4, '{providerUserId}', '{member.Value}', '{createdAt:O}', '{createdAt:O}');").ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> SeedUndoWithCommandAsync(OrganizationId organization, MemberId member, Guid account, Guid sendId, string providerUserId, DateTimeOffset createdAt)
    {
        Guid id = Guid.CreateVersion7();
        string payload = "{\"providerUserId\":\"" + providerUserId + "\"}";
        await this.ExecAsync(
            $"""
            INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, provider_user_id, related_request_id, requested_by_member_id, created_at, updated_at)
            VALUES ('{organization.Value}', '{id}', '{account}', 3, 1, '{providerUserId}', '{sendId}', '{member.Value}', '{createdAt:O}', '{createdAt:O}');
            INSERT INTO omni_connector_command (organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, result, created_at, updated_at, expires_at)
            VALUES ('{organization.Value}', '{id}', 1, '{account}', 23, 1, '{member.Value}', '{payload}'::jsonb, '{createdAt:O}', '{createdAt:O}', '{createdAt.AddSeconds(60):O}');
            """).ConfigureAwait(false);
        return id;
    }

    private static ChannelFriendRequestRecord UndoRow(OrganizationId organization, MemberId member, Guid account, Guid sendId, string providerUserId)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            Kind = ChannelFriendRequestKind.Undo,
            Status = ChannelFriendRequestStatus.Pending,
            ProviderUserId = providerUserId,
            RelatedRequestId = sendId,
            RequestedByMemberId = member,
            CreatedAt = s_now,
            UpdatedAt = s_now,
        };

    private async Task<Guid> SeedPendingAsync(OrganizationId organization, MemberId member, Guid account, DateTimeOffset createdAt)
    {
        Guid id = Guid.CreateVersion7();
        const string payload = "{\"phone\":\"84912345678\"}";
        await this.ExecAsync(
            $"""
            INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, requested_by_member_id, created_at, updated_at)
            VALUES ('{organization.Value}', '{id}', '{account}', 1, 1, '{member.Value}', '{createdAt:O}', '{createdAt:O}');
            INSERT INTO omni_connector_command (organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, result, created_at, updated_at, expires_at)
            VALUES ('{organization.Value}', '{id}', 1, '{account}', 21, 1, '{member.Value}', '{payload}'::jsonb, '{createdAt:O}', '{createdAt:O}', '{createdAt.AddSeconds(60):O}');
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<ChannelFriendRequestStatus> ReadAsAdminAsync(OrganizationId organization, Guid id)
        => (ChannelFriendRequestStatus)await this.ScalarAsync<short>($"SELECT status FROM omni_channel_friend_request WHERE organization_id = '{organization.Value}' AND id = '{id}';").ConfigureAwait(false);

    private static ChannelFriendRequestRecord Row(OrganizationId organization, MemberId member, Guid account, ChannelFriendRequestKind kind, string? providerUserId = null)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            Kind = kind,
            Status = ChannelFriendRequestStatus.Pending,
            ProviderUserId = providerUserId,
            RequestedByMemberId = member,
            CreatedAt = s_now,
            UpdatedAt = s_now,
        };

    private async Task<(OrganizationId Organization, MemberId Member, Guid Account)> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', 'Member', 1, 1);
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{organization.Value}', '{account}', 1, 'Zalo', 2, '{member.Value}');
            """).ConfigureAwait(false);
        return (organization, member, account);
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }
}

/// <summary>Reservation calls for the tests that are not about the audit entry: each gets a fresh one.</summary>
internal static class ChannelFriendReservationTestCalls
{
    public static Task<ChannelFriendReservation> TryReserveAsync([NotNull] this PostgresChannelFriendRequestStore? store, ChannelFriendRequestRecord row, int dailyCap, DateTimeOffset nowUtc)
        => store!.TryReserveAsync(row, Audit(row, nowUtc), dailyCap, nowUtc);

    public static Task<ChannelFriendReservation> TryReserveUndoAsync([NotNull] this PostgresChannelFriendRequestStore? store, ChannelFriendRequestRecord undoRow, DateTimeOffset nowUtc)
        => store!.TryReserveUndoAsync(undoRow, Audit(undoRow, nowUtc), nowUtc);

    private static AuditLogEntry Audit(ChannelFriendRequestRecord row, DateTimeOffset nowUtc)
        => AuditLogEntry.Create(row.OrganizationId, row.RequestedByMemberId, AuditAction.FriendRequestStarted, nowUtc);
}
