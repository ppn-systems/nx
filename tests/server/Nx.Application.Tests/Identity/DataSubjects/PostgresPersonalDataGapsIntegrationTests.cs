// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

// Every statement runs as the runtime role. Both organizations hold rows under the same ids, so a statement that
// forgets the organization would reach the other one's.
[Trait("Category", "Integration")]
public sealed class PostgresPersonalDataGapsIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly Ids _ids = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private OrganizationId _organization;
    private OrganizationId _elsewhere;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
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
        NpgsqlConnectionStringBuilder runtime = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);

        _organization = await this.SeedOrganizationAsync("gaps-a").ConfigureAwait(false);
        _elsewhere = await this.SeedOrganizationAsync("gaps-b").ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Erasure_DeletesTheMembersOwnState_AndLeavesTheColleagueAndTheOtherOrganization()
    {
        Guid member = _ids.Member;
        string[] deleted = ["message_hidden", "omni_conversation_read", "omni_agent_status", "omni_routing_agent", "omni_routing_cycle"];
        foreach (string table in deleted)
        {
            Assert.Equal(1L, await this.CountAsync(table, _organization, member).ConfigureAwait(true));
        }

        await this.EraseAsync().ConfigureAwait(true);
        await this.EraseAsync().ConfigureAwait(true);

        foreach (string table in deleted)
        {
            Assert.Equal(0L, await this.CountAsync(table, _organization, member).ConfigureAwait(true));
            Assert.Equal(1L, await this.CountAsync(table, _organization, _ids.Colleague).ConfigureAwait(true));
            Assert.Equal(1L, await this.CountAsync(table, _elsewhere, member).ConfigureAwait(true));
        }

        const string defaults = "muted_until IS NULL AND notify_level = 0 AND NOT is_pinned AND pinned_at IS NULL AND NOT is_hidden";
        Assert.Equal(1L, await this.CountAsync("room_member", _organization, member, defaults + " AND last_read_seq = 3 AND cleared_before_seq = 1").ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("room_member", _organization, _ids.Colleague, defaults).ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("room_member", _elsewhere, member, defaults).ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync("member_privacy_ack", _organization, member).ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_TakesTheMemberOutOfDistribution_AndTheNextAgentInTurnGetsTheConversation()
    {
        Guid account = Guid.CreateVersion7();
        Guid first = Guid.CreateVersion7();
        Guid third = Guid.CreateVersion7();
        Guid member = _ids.Member;
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{_organization.Value}', '{account}', 1, 'Account', 2, '{first}');").ConfigureAwait(true);
        PostgresRoutingSettingsStore settings = new(_runtime!);
        _ = await settings.SaveSettingsAsync(
            _organization,
            new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.RoundRobin },
            [new RoutingAgent(first, 1, 0), new RoutingAgent(member, 1, 1), new RoutingAgent(third, 1, 2)],
            resetCycle: true,
            new MemberId(first)).ConfigureAwait(true);
        PostgresAutoAssignStore assign = new(_runtime!);
        Assert.Equal(first, (await assign.TryAutoAssignAsync(_organization, await this.SeedConversationAsync(account, "t1").ConfigureAwait(true), Request([first, member, third])).ConfigureAwait(true)).AssignedMemberId);

        await this.EraseAsync().ConfigureAwait(true);

        IReadOnlyList<RoutingAgent> pool = await settings.GetAgentsAsync(_organization, account).ConfigureAwait(true);
        Guid[] candidates = [.. pool.Select(static a => a.MemberId)];
        Assert.Equal([first, third], candidates);
        Assert.Equal(third, (await assign.TryAutoAssignAsync(_organization, await this.SeedConversationAsync(account, "t2").ConfigureAwait(true), Request(candidates)).ConfigureAwait(true)).AssignedMemberId);
        Assert.Equal(first, (await assign.TryAutoAssignAsync(_organization, await this.SeedConversationAsync(account, "t3").ConfigureAwait(true), Request(candidates)).ConfigureAwait(true)).AssignedMemberId);

        static AutoAssignRequest Request(IReadOnlyList<Guid> candidates) => new() { Mode = RoutingMode.RoundRobin, Candidates = [.. candidates] };
    }

    [Fact]
    public async Task MemberExportReads_HoldTheMembersOwnRows_AndNothingForAnotherMemberOrOrganization()
    {
        PostgresDataSubjectExportReader reader = new(_runtime!);

        foreach ((OrganizationId organization, Guid member, int expected) in new[]
        {
            (_organization, _ids.Member, 1),
            (_organization, Guid.CreateVersion7(), 0),
            (OrganizationId.NewVersion7(), _ids.Member, 0),
        })
        {
            MemberId id = new(member);
            Assert.Equal(expected, (await reader.ListExportFriendshipsAsync(organization, id).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportRoomInvitationsAsync(organization, id).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportDevicesAsync(organization, id).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportOrganizationUnitsAsync(organization, id).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportPipelineMembershipsAsync(organization, id).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportMentionsAsync(organization, id, DateTimeOffset.MinValue, Guid.Empty, 0, 100).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportHiddenMessagesAsync(organization, id, Guid.Empty, 100).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportConversationReadsAsync(organization, id, Guid.Empty, 100).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportAgentAvailabilityAsync(organization, id).ConfigureAwait(true)).Count);
            Assert.Equal(expected, (await reader.ListExportAgentPlacesAsync(organization, id).ConfigureAwait(true)).Count);
        }

        DataSubjectExportRoomInvitation invitation = Assert.Single(await reader.ListExportRoomInvitationsAsync(_organization, new MemberId(_ids.Member)).ConfigureAwait(true));
        Assert.Equal(_ids.Colleague, invitation.OtherMemberId);
        Assert.True(invitation.Sent);
        DataSubjectExportAgentPlace place = Assert.Single(await reader.ListExportAgentPlacesAsync(_organization, new MemberId(_ids.Member)).ConfigureAwait(true));
        Assert.Equal((2, 0, 1), (place.Weight, place.CyclePosition, place.CycleRemaining));
        DataSubjectExportMention mention = Assert.Single(await reader.ListExportMentionsAsync(_organization, new MemberId(_ids.Member), DateTimeOffset.MinValue, Guid.Empty, 0, 100).ConfigureAwait(true));
        Assert.Empty(await reader.ListExportMentionsAsync(_organization, new MemberId(_ids.Member), mention.CreatedAt, mention.RoomId, mention.Seq, 100).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactExportReads_HoldStepsMergesAndEarlierRequests_OfThatCustomerOnly()
    {
        PostgresDataSubjectExportReader reader = new(_runtime!);
        Guid[] customer = [_ids.Contact, _ids.Merged];

        DataSubjectExportContactDealStep step = Assert.Single(await reader.ListExportContactDealStepsAsync(_organization, customer, Guid.Empty, Guid.Empty, 100).ConfigureAwait(true));
        Assert.Equal("Step", step.Step);
        Assert.Empty(await reader.ListExportContactDealStepsAsync(_organization, customer, step.DealId, step.StepId, 100).ConfigureAwait(true));
        Assert.Equal(_ids.Merged, Assert.Single(await reader.ListExportContactMergesAsync(_organization, customer).ConfigureAwait(true)).MergedContactId);

        // One request by contact and one by the provider user of the customer's identity; the one being built is left out.
        Assert.Equal(2, (await reader.ListExportContactRequestsAsync(_organization, customer, Guid.CreateVersion7()).ConfigureAwait(true)).Count);
        _ = Assert.Single(await reader.ListExportContactRequestsAsync(_organization, customer, _ids.Request).ConfigureAwait(true));

        Guid[] stranger = [Guid.CreateVersion7()];
        Assert.Empty(await reader.ListExportContactDealStepsAsync(_organization, stranger, Guid.Empty, Guid.Empty, 100).ConfigureAwait(true));
        Assert.Empty(await reader.ListExportContactMergesAsync(_organization, stranger).ConfigureAwait(true));
        Assert.Empty(await reader.ListExportContactRequestsAsync(_organization, stranger, Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task FriendRequestPeople_AreEmptiedAfterTheTerm_InFinalStatesOnly_OfOneOrganization_AndNotUnderLegalHold()
    {
        PostgresRetentionStore store = new(_runtime!);
        DateTimeOffset cutoff = s_now.AddDays(-90);
        const string kept = "provider_user_id IS NOT NULL";

        await this.SetLegalHoldAsync(true).ConfigureAwait(true);
        Assert.Equal(0, await store.ForgetFriendRequestPeopleAsync(_organization, cutoff, 100).ConfigureAwait(true));
        await this.SetLegalHoldAsync(false).ConfigureAwait(true);

        Assert.Equal(1, await store.ForgetFriendRequestPeopleAsync(_organization, cutoff, 100).ConfigureAwait(true));
        Assert.Equal(0, await store.ForgetFriendRequestPeopleAsync(_organization, cutoff, 100).ConfigureAwait(true));

        // The emptied row still reads, with no provider user id.
        Guid forgotten = await this.ScalarIdAsync(
            $"SELECT id FROM omni_channel_friend_request WHERE organization_id = '{_organization.Value}' AND provider_user_id IS NULL;").ConfigureAwait(true);
        ChannelFriendRequestRecord? read = await new PostgresChannelFriendRequestStore(_runtime!).GetAsync(_organization, forgotten).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestStatus.Sent, read!.Status);
        Assert.Null(read.ProviderUserId);

        // Left: the old pending one and the recent one. The rows themselves stay.
        Assert.Equal(2L, await this.CountRowsAsync("omni_channel_friend_request", _organization, kept).ConfigureAwait(true));
        Assert.Equal(3L, await this.CountRowsAsync("omni_channel_friend_request", _organization, "true").ConfigureAwait(true));
        Assert.Equal(3L, await this.CountRowsAsync("omni_channel_friend_request", _elsewhere, kept).ConfigureAwait(true));
    }

    [Fact]
    public async Task MarkerPushes_AreRemovedAfterTheirBound_OfOneOrganization()
    {
        PostgresRetentionStore store = new(_runtime!);

        await this.SetLegalHoldAsync(true).ConfigureAwait(true);
        Assert.Equal(0, await store.PurgeMarkerPushesAsync(_organization, s_now.AddDays(-7), 100).ConfigureAwait(true));
        await this.SetLegalHoldAsync(false).ConfigureAwait(true);
        Assert.Equal(1, await store.PurgeMarkerPushesAsync(_organization, s_now.AddDays(-7), 100).ConfigureAwait(true));

        Assert.Equal(1L, await this.CountRowsAsync("omni_conversation_marker_push", _organization, "true").ConfigureAwait(true));
        Assert.Equal(2L, await this.CountRowsAsync("omni_conversation_marker_push", _elsewhere, "true").ConfigureAwait(true));
    }

    [Fact]
    public async Task Notifications_LeftInSendingAreRemovedOnlyOnceTheClaimIsAsOldAsTheBound()
    {
        PostgresRetentionStore store = new(_runtime!);

        await this.SetLegalHoldAsync(true).ConfigureAwait(true);
        Assert.Equal(0, await store.PurgeNotificationOutboxAsync(_organization, s_now.AddDays(-7), 100).ConfigureAwait(true));
        await this.SetLegalHoldAsync(false).ConfigureAwait(true);
        Assert.Equal(1, await store.PurgeNotificationOutboxAsync(_organization, s_now.AddDays(-7), 100).ConfigureAwait(true));

        Assert.Equal(1L, await this.CountRowsAsync("notification_outbox", _organization, "state = 2").ConfigureAwait(true));
        Assert.Equal(2L, await this.CountRowsAsync("notification_outbox", _elsewhere, "state = 2").ConfigureAwait(true));
    }

    private static string At(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss+00", CultureInfo.InvariantCulture);

    private async Task EraseAsync()
    {
        PostgresDataSubjectStores stores = new(_runtime!);
        _ = await stores.Erasure.ScrubMemberAsync(
            _organization,
            new MemberId(_ids.Member),
            s_now,
            (byte)SessionRevokeReason.AccountDisabled,
            (_, _) => AuditLogEntry.Create(_organization, new MemberId(_ids.Colleague), AuditAction.MemberErased, s_now)).ConfigureAwait(false);
    }

    private async Task<Guid> SeedConversationAsync(Guid account, string thread)
    {
        Guid contact = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{_organization.Value}', '{contact}', 'Customer');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state)
            VALUES ('{_organization.Value}', '{conversation}', '{account}', '{contact}', '{thread}', 1);
            """).ConfigureAwait(false);
        return conversation;
    }

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid o = organization.Value;
        Guid m = _ids.Member;
        Guid x = _ids.Colleague;
        (Guid low, Guid high) = m.CompareTo(x) < 0 ? (m, x) : (x, m);
        string old = At(s_now.AddDays(-91));
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{o}', '{slug}', 'Organization {slug}', 1);").ConfigureAwait(false);
        foreach (Guid who in new[] { m, x })
        {
            await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{o}', '{who}', 'Member', 1, 1);").ConfigureAwait(false);
        }

        await this.ExecAsync(
            $"""
            INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{o}', '{_ids.Room}', 2, 'room', '{x}');
            INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body) VALUES ('{o}', '{_ids.Message}', '{_ids.Room}', 1, 1, '{x}', 0, 'hello');
            INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at) VALUES ('{o}', '{_ids.Room}', 1, '{m}', now());
            INSERT INTO friendship (organization_id, member_low_id, member_high_id) VALUES ('{o}', '{low}', '{high}');
            INSERT INTO room_invitation (organization_id, id, room_id, inviter_id, invitee_id) VALUES ('{o}', '{Guid.CreateVersion7()}', '{_ids.Room}', '{m}', '{x}');
            INSERT INTO push_device (organization_id, id, member_id, provider, platform, token) VALUES ('{o}', '{Guid.CreateVersion7()}', '{m}', 1, 1, 'token');
            INSERT INTO organization_unit (organization_id, id, kind, name, room_id, created_by) VALUES ('{o}', '{_ids.Unit}', 3, 'Unit', '{_ids.Room}', '{x}');
            INSERT INTO organization_unit_member (organization_id, unit_id, member_id, assigned_by) VALUES ('{o}', '{_ids.Unit}', '{m}', '{x}');
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{o}', '{_ids.Account}', 1, 'Account', 2, '{x}');
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{o}', '{_ids.Contact}', 'Customer');
            INSERT INTO omni_contact (organization_id, id, display_name, merged_into_id) VALUES ('{o}', '{_ids.Merged}', 'Customer', '{_ids.Contact}');
            INSERT INTO omni_contact_merge_log (organization_id, id, survivor_id, merged_id) VALUES ('{o}', '{Guid.CreateVersion7()}', '{_ids.Contact}', '{_ids.Merged}');
            INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name) VALUES ('{o}', '{Guid.CreateVersion7()}', '{_ids.Contact}', '{_ids.Account}', 'provider-1', 'Customer');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state) VALUES ('{o}', '{_ids.Conversation}', '{_ids.Account}', '{_ids.Contact}', 'thread', 1);
            INSERT INTO omni_deal_pipeline (organization_id, id, name, name_scope, created_at, updated_at) VALUES ('{o}', '{_ids.Pipeline}', 'Pipeline', '{o}', now(), now());
            INSERT INTO omni_deal_pipeline_member (organization_id, pipeline_id, member_id) VALUES ('{o}', '{_ids.Pipeline}', '{m}');
            INSERT INTO omni_deal_stage (organization_id, id, name, created_at, updated_at) VALUES ('{o}', '{_ids.Stage}', 'Step', now(), now());
            INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, opened_at, changed_at) VALUES ('{o}', '{_ids.Deal}', '{_ids.Merged}', '{_ids.Stage}', now(), now());
            INSERT INTO omni_deal_step (organization_id, id, deal_id, stage_id, changed_at) VALUES ('{o}', '{Guid.CreateVersion7()}', '{_ids.Deal}', '{_ids.Stage}', now());
            INSERT INTO data_subject_request (organization_id, id, kind, status, requested_at, requested_by, due_at, next_attempt_at, subject_contact_id)
            VALUES ('{o}', '{_ids.Request}', 3, 3, now(), '{x}', now(), now(), '{_ids.Contact}');
            INSERT INTO data_subject_request (organization_id, id, kind, status, requested_at, requested_by, due_at, next_attempt_at, subject_channel_account_id, subject_provider_user_id)
            VALUES ('{o}', '{Guid.CreateVersion7()}', 4, 3, now(), '{x}', now(), now(), '{_ids.Account}', 'provider-1');
            """).ConfigureAwait(false);

        foreach (Guid who in new[] { m, x })
        {
            await this.ExecAsync(
                $"""
                INSERT INTO room_member (organization_id, room_id, member_id, notify_level, is_pinned, pinned_at, is_hidden, muted_until, last_read_seq, cleared_before_seq)
                VALUES ('{o}', '{_ids.Room}', '{who}', 1, true, now(), true, now(), 3, 1);
                INSERT INTO message_hidden (organization_id, member_id, message_id, room_id, hidden_at) VALUES ('{o}', '{who}', '{_ids.Message}', '{_ids.Room}', now());
                INSERT INTO member_privacy_ack (organization_id, member_id, notice_version, acknowledged_at) VALUES ('{o}', '{who}', 1, now());
                INSERT INTO omni_conversation_read (organization_id, conversation_id, member_id, last_read_seq) VALUES ('{o}', '{_ids.Conversation}', '{who}', 2);
                INSERT INTO omni_agent_status (organization_id, member_id, availability) VALUES ('{o}', '{who}', 1);
                INSERT INTO omni_routing_agent (organization_id, channel_account_id, member_id, weight) VALUES ('{o}', '{_ids.Account}', '{who}', 2);
                INSERT INTO omni_routing_cycle (organization_id, channel_account_id, member_id, position, remaining) VALUES ('{o}', '{_ids.Account}', '{who}', 0, 1);
                """).ConfigureAwait(false);
        }

        // Two left in sending: one claimed long ago, one claimed just now.
        foreach (string claimedAt in new[] { old, At(s_now) })
        {
            await this.ExecAsync(
                $"""
                INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, state, due_at, claimed_at)
                VALUES ('{o}', '{Guid.CreateVersion7()}', '{x}', '{_ids.Room}', 1, 1, 2, '{old}', '{claimedAt}');
                """).ConfigureAwait(false);
        }

        // Old and answered, old and still pending, recent and answered.
        foreach ((short status, string createdAt) in new (short, string)[] { (4, old), (1, old), (4, At(s_now.AddDays(-1))) })
        {
            await this.ExecAsync(
                $"""
                INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, provider_user_id, requested_by_member_id, created_at, updated_at)
                VALUES ('{o}', '{Guid.CreateVersion7()}', '{_ids.Account}', 2, {status}, 'provider-2', '{x}', '{createdAt}', '{createdAt}');
                """).ConfigureAwait(false);
        }

        foreach ((short kind, string createdAt) in new (short, string)[] { (1, old), (2, At(s_now.AddDays(-1))) })
        {
            await this.ExecAsync(
                $"""
                INSERT INTO omni_conversation_marker_push (organization_id, conversation_id, kind, channel_account_id, desired_enabled, previous_enabled, owner_provider_uid, requested_by_member_id, created_at)
                VALUES ('{o}', '{_ids.Conversation}', {kind}, '{_ids.Account}', true, false, 'owner', '{x}', '{createdAt}');
                """).ConfigureAwait(false);
        }

        return organization;
    }

    private Task SetLegalHoldAsync(bool held)
        => this.ExecAsync($"UPDATE organization SET legal_hold = {(held ? "true" : "false")} WHERE id = '{_organization.Value}';");

    private async Task<Guid> ScalarIdAsync(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            return (Guid)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private Task<long> CountAsync(string table, OrganizationId organization, Guid member, string condition = "true")
        => this.CountRowsAsync(table, organization, $"member_id = '{member}' AND {condition}");

    private async Task<long> CountRowsAsync(string table, OrganizationId organization, string condition)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new($"SELECT count(*) FROM {table} WHERE organization_id = '{organization.Value}' AND {condition};", conn);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed class Ids
    {
        public Guid Member { get; } = Guid.CreateVersion7();

        public Guid Colleague { get; } = Guid.CreateVersion7();

        public Guid Room { get; } = Guid.CreateVersion7();

        public Guid Message { get; } = Guid.CreateVersion7();

        public Guid Unit { get; } = Guid.CreateVersion7();

        public Guid Account { get; } = Guid.CreateVersion7();

        public Guid Contact { get; } = Guid.CreateVersion7();

        public Guid Merged { get; } = Guid.CreateVersion7();

        public Guid Conversation { get; } = Guid.CreateVersion7();

        public Guid Pipeline { get; } = Guid.CreateVersion7();

        public Guid Stage { get; } = Guid.CreateVersion7();

        public Guid Deal { get; } = Guid.CreateVersion7();

        public Guid Request { get; } = Guid.CreateVersion7();
    }
}
