// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Contacts;
using Xunit;

namespace Nx.Application.Tests.Chat.Contacts;

[Trait("Category", "Integration")]
public sealed class FriendRequestRaceIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task AutoAccept_ReciprocalCancelledWhileWaiting_CreatesNoFriendship_AndCreatesPendingRequest()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        FriendRequestId bobRequest = await s.CreateBobRequestAsync(_db.Now).ConfigureAwait(true);
        FriendRequestId candidate = FriendRequestId.NewVersion7();

        Task<(bool Created, bool AutoAccepted, bool AlreadyFriends, FriendRequestId RequestId)> call;
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await ExecAsync(holder, tx, $"UPDATE friend_request SET status = 4 WHERE id = '{bobRequest.Value}'").ConfigureAwait(true);
                call = s.Store.CreateOrAutoAcceptFriendRequestAsync(s.Organization, candidate, s.Alice, s.Bob, string.Empty, string.Empty, _db.Now);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);
            }
        }

        (bool created, bool autoAccepted, bool alreadyFriends, FriendRequestId requestId) = await call.WaitAsync(s_bound).ConfigureAwait(true);
        Assert.True(created);
        Assert.False(autoAccepted);
        Assert.False(alreadyFriends);
        Assert.Equal(candidate, requestId);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM friendship WHERE organization_id = $1", s.Organization.Value).ConfigureAwait(true));
        Assert.Equal((short)4, await this.RequestStatusAsync(bobRequest).ConfigureAwait(true));
        Assert.Equal((short)1, await this.RequestStatusAsync(candidate).ConfigureAwait(true));
    }

    [Fact]
    public async Task AutoAccept_ReciprocalAcceptedWhileWaiting_ReturnsAlreadyFriends_AndCreatesNoRequest()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        FriendRequestId bobRequest = await s.CreateBobRequestAsync(_db.Now).ConfigureAwait(true);

        Task<(bool Created, bool AutoAccepted, bool AlreadyFriends, FriendRequestId RequestId)> call;
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await ExecAsync(holder, tx, $"UPDATE friend_request SET status = 2 WHERE id = '{bobRequest.Value}'").ConfigureAwait(true);
                await ExecAsync(holder, tx, FriendshipInsertSql(s.Organization, s.Alice, s.Bob)).ConfigureAwait(true);
                call = s.Store.CreateOrAutoAcceptFriendRequestAsync(s.Organization, FriendRequestId.NewVersion7(), s.Alice, s.Bob, string.Empty, string.Empty, _db.Now);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);
            }
        }

        (bool created, bool autoAccepted, bool alreadyFriends, FriendRequestId _) = await call.WaitAsync(s_bound).ConfigureAwait(true);
        Assert.True(alreadyFriends);
        Assert.False(created);
        Assert.False(autoAccepted);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM friend_request WHERE organization_id = $1", s.Organization.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AutoAccept_Normal_AcceptsAndCreatesFriendship_ExactlyOnce()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        FriendRequestId bobRequest = await s.CreateBobRequestAsync(_db.Now).ConfigureAwait(true);

        (bool created, bool autoAccepted, bool alreadyFriends, FriendRequestId requestId) = await s.Store
            .CreateOrAutoAcceptFriendRequestAsync(s.Organization, FriendRequestId.NewVersion7(), s.Alice, s.Bob, string.Empty, string.Empty, _db.Now)
            .ConfigureAwait(true);

        Assert.False(created);
        Assert.True(autoAccepted);
        Assert.False(alreadyFriends);
        Assert.Equal(bobRequest, requestId);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM friendship WHERE organization_id = $1", s.Organization.Value).ConfigureAwait(true));
        Assert.Equal((short)2, await this.RequestStatusAsync(bobRequest).ConfigureAwait(true));
    }

    [Fact]
    public async Task AutoAccept_ReciprocalSenderNoLongerActive_ReturnsNoOp_WithoutFriendshipOrCommit()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        FriendRequestId bobRequest = await s.CreateBobRequestAsync(_db.Now).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE member SET status = 3 WHERE id = '{s.Bob.Value}'").ConfigureAwait(true);

        (bool created, bool autoAccepted, bool alreadyFriends, FriendRequestId requestId) = await s.Store
            .CreateOrAutoAcceptFriendRequestAsync(s.Organization, FriendRequestId.NewVersion7(), s.Alice, s.Bob, string.Empty, string.Empty, _db.Now)
            .ConfigureAwait(true);

        Assert.False(created);
        Assert.False(autoAccepted);
        Assert.False(alreadyFriends);
        Assert.Equal(FriendRequestId.Empty, requestId);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM friendship WHERE organization_id = $1", s.Organization.Value).ConfigureAwait(true));
        Assert.Equal((short)1, await this.RequestStatusAsync(bobRequest).ConfigureAwait(true));
    }

    [Fact]
    public async Task Respond_Accept_SenderDisabled_ReturnsNotUpdated_RequestStaysPending_NoFriendship()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        FriendRequestId bobRequest = await s.CreateBobRequestAsync(_db.Now).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE member SET status = 3 WHERE id = '{s.Bob.Value}'").ConfigureAwait(true);

        (bool updated, MemberId _) = await s.Store.RespondFriendRequestAsync(s.Organization, bobRequest, s.Alice, accept: true, _db.Now).ConfigureAwait(true);

        Assert.False(updated);
        Assert.Equal((short)1, await this.RequestStatusAsync(bobRequest).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM friendship WHERE organization_id = $1", s.Organization.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task Respond_Decline_SenderDisabled_StillUpdates()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        FriendRequestId bobRequest = await s.CreateBobRequestAsync(_db.Now).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE member SET status = 3 WHERE id = '{s.Bob.Value}'").ConfigureAwait(true);

        (bool updated, MemberId senderId) = await s.Store.RespondFriendRequestAsync(s.Organization, bobRequest, s.Alice, accept: false, _db.Now).ConfigureAwait(true);

        Assert.True(updated);
        Assert.Equal(s.Bob, senderId);
        Assert.Equal((short)3, await this.RequestStatusAsync(bobRequest).ConfigureAwait(true));
    }

    [Fact]
    public async Task CancelAndAutoAccept_Opposite_OutcomesAreExclusive()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        FriendRequestId bobRequest = await s.CreateBobRequestAsync(_db.Now).ConfigureAwait(true);

        Task<(bool Created, bool AutoAccepted, bool AlreadyFriends, FriendRequestId RequestId)> auto;
        Task<(bool Cancelled, MemberId RecipientId)> cancel;
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                await ExecAsync(holder, tx, $"SELECT 1 FROM friend_request WHERE id = '{bobRequest.Value}' FOR UPDATE").ConfigureAwait(true);
                auto = s.Store.CreateOrAutoAcceptFriendRequestAsync(s.Organization, FriendRequestId.NewVersion7(), s.Alice, s.Bob, string.Empty, string.Empty, _db.Now);
                cancel = s.Store.CancelFriendRequestAsync(s.Organization, bobRequest, s.Bob, _db.Now);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);
            }
        }

        _ = await auto.WaitAsync(s_bound).ConfigureAwait(true);
        (bool cancelled, MemberId _) = await cancel.WaitAsync(s_bound).ConfigureAwait(true);

        bool friendshipExists = await _db.AdminScalarAsync<long>("SELECT count(*) FROM friendship WHERE organization_id = $1", s.Organization.Value).ConfigureAwait(true) > 0;
        bool requestCancelled = await this.RequestStatusAsync(bobRequest).ConfigureAwait(true) == 4;
        Assert.NotEqual(friendshipExists, requestCancelled);
        Assert.Equal(!friendshipExists, cancelled);
    }

    [Fact]
    public async Task ListFriendsAndRequests_ReturnActiveMembersOnly_NotInvitedOrDisabled()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);
        MemberId dave = await _db.AddMemberAsync(s.Organization, MemberStatus.Disabled).ConfigureAwait(true);
        MemberId ivy = await _db.AddMemberAsync(s.Organization, MemberStatus.Invited).ConfigureAwait(true);
        MemberId dave2 = await _db.AddMemberAsync(s.Organization, MemberStatus.Disabled).ConfigureAwait(true);
        MemberId ivy2 = await _db.AddMemberAsync(s.Organization, MemberStatus.Invited).ConfigureAwait(true);

        foreach (MemberId friend in new[] { s.Bob, dave, ivy })
        {
            await _db.ExecAdminAsync(FriendshipInsertSql(s.Organization, s.Alice, friend)).ConfigureAwait(true);
        }

        foreach (MemberId sender in new[] { s.Carol, dave2, ivy2 })
        {
            await _db.ExecAdminAsync(RequestInsertSql(s.Organization, sender, s.Alice)).ConfigureAwait(true);
        }

        foreach (MemberId recipient in new[] { s.Bob, dave, ivy })
        {
            await _db.ExecAdminAsync(RequestInsertSql(s.Organization, s.Alice, recipient)).ConfigureAwait(true);
        }

        IReadOnlyList<FriendContactRecord> friends = await s.Store.ListFriendsAsync(s.Organization, s.Alice).ConfigureAwait(true);
        IReadOnlyList<FriendRequestRecord> incoming = await s.Store.ListIncomingFriendRequestsAsync(s.Organization, s.Alice).ConfigureAwait(true);
        IReadOnlyList<FriendRequestRecord> outgoing = await s.Store.ListOutgoingFriendRequestsAsync(s.Organization, s.Alice).ConfigureAwait(true);

        Assert.Equal(s.Bob, Assert.Single(friends).MemberId);
        Assert.Equal(s.Carol, Assert.Single(incoming).PeerMemberId);
        Assert.Equal(s.Bob, Assert.Single(outgoing).PeerMemberId);

        (OrganizationId organizationB, List<MemberId> membersB) = await _db.SeedOrganizationAsync("frb", 1).ConfigureAwait(true);
        Assert.Empty(await s.Store.ListFriendsAsync(organizationB, s.Alice).ConfigureAwait(true));
        Assert.Empty(await s.Store.ListIncomingFriendRequestsAsync(organizationB, s.Alice).ConfigureAwait(true));
        Assert.Empty(await s.Store.ListOutgoingFriendRequestsAsync(organizationB, s.Alice).ConfigureAwait(true));
        Assert.Empty(await s.Store.ListFriendsAsync(s.Organization, membersB[0]).ConfigureAwait(true));
    }

    private static string FriendshipInsertSql(OrganizationId organization, MemberId a, MemberId b)
        => $"INSERT INTO friendship (organization_id, member_low_id, member_high_id, created_at) " +
           $"VALUES ('{organization.Value}', LEAST('{a.Value}'::uuid, '{b.Value}'::uuid), GREATEST('{a.Value}'::uuid, '{b.Value}'::uuid), now())";

    private static string RequestInsertSql(OrganizationId organization, MemberId sender, MemberId recipient)
        => $"INSERT INTO friend_request (organization_id, id, sender_id, recipient_id, status) " +
           $"VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', '{sender.Value}', '{recipient.Value}', 1)";

    private static async Task ExecAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        using NpgsqlCommand cmd = new(sql, connection, transaction);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<Scenario> SeedAsync()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("frd", 3).ConfigureAwait(false);
        return new Scenario(new PostgresFriendshipStore(_db.Runtime), organization, members[0], members[1], members[2]);
    }

    private async Task<short> RequestStatusAsync(FriendRequestId id)
        => await _db.AdminScalarAsync<short>("SELECT status FROM friend_request WHERE id = $1", id.Value).ConfigureAwait(false);

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource cts = new(s_bound);
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(false) < count)
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private sealed record Scenario(PostgresFriendshipStore Store, OrganizationId Organization, MemberId Alice, MemberId Bob, MemberId Carol)
    {
        public async Task<FriendRequestId> CreateBobRequestAsync(DateTimeOffset now)
        {
            FriendRequestId id = FriendRequestId.NewVersion7();
            (bool created, bool _, bool _, FriendRequestId _) = await this.Store
                .CreateOrAutoAcceptFriendRequestAsync(this.Organization, id, this.Bob, this.Alice, string.Empty, string.Empty, now)
                .ConfigureAwait(false);
            Assert.True(created);
            return id;
        }
    }
}
