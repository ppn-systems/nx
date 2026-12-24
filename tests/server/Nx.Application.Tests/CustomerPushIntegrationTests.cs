// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Push;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Which members a customer message and an assignment queue a push for. Every store runs as <c>nx_runtime</c>.</summary>
[Trait("Category", "Integration")]
public sealed class CustomerPushIntegrationTests : IAsyncLifetime
{
    private const string Open = "1";
    private const string Resolved = "3";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.Zero));

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresOmnichannelTestStores? _seed;
    private PostgresInboundMessageStore? _inbound;
    private PostgresConversationStore? _conversations;
    private PostgresAutoAssignStore? _autoAssign;
    private PostgresRoutingSettingsStore? _routingSettings;
    private PostgresPushDeliveryStore? _push;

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
        _seed = new PostgresOmnichannelTestStores(_runtime);
        _inbound = new PostgresInboundMessageStore(_runtime, _time);
        _conversations = new PostgresConversationStore(_runtime, _time);
        _autoAssign = new PostgresAutoAssignStore(_runtime, _time);
        _routingSettings = new PostgresRoutingSettingsStore(_runtime);
        _push = new PostgresPushDeliveryStore(_runtime, _time);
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
    public async Task CustomerMessage_QueuesOneRowForEachAssignee_AndItsReplayNone()
    {
        Organization tenant = await this.SeedOrganizationAsync("message").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid b = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t", a, b).ConfigureAwait(true);

        ApplyInboundResult first = await this.ReceiveAsync(tenant, "t", "m1").ConfigureAwait(true);
        ApplyInboundResult replay = await this.ReceiveAsync(tenant, "t", "m1").ConfigureAwait(true);

        Assert.True(first.Created);
        Assert.False(replay.Created);
        Assert.Equal(Rows(NotificationReason.CustomerMessage, conversation, a, b), await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task CustomerMessage_QueuesNoRow_ForAnEchoAGroupHistoryAnOldMessageOrNoAssignee()
    {
        Organization tenant = await this.SeedOrganizationAsync("none").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        DateTimeOffset now = _time.GetUtcNow();

        Guid echo = await this.SeedConversationAsync(tenant, "echo", a).ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "echo", "own", isSelf: true).ConfigureAwait(true);

        _ = await this.SeedConversationAsync(tenant, "group", ChannelConversationKind.Group, a).ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "group", "in-group", kind: ChannelConversationKind.Group).ConfigureAwait(true);

        // Its first message is recent, so that an older one is prepended and still young enough to alert.
        Guid history = await this.SeedConversationAsync(tenant, "history", a).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_message SET created_at = '{now.AddMinutes(-10):O}' WHERE conversation_id = '{history}';").ConfigureAwait(true);
        ApplyInboundResult prepended = await this.ReceiveAsync(tenant, "history", "older", sentAt: now.AddMinutes(-50)).ConfigureAwait(true);
        Assert.Equal(InboundPlacement.Prepended, prepended.Placement);

        Guid late = await this.SeedConversationAsync(tenant, "late", a).ConfigureAwait(true);
        ApplyInboundResult old = await this.ReceiveAsync(tenant, "late", "61", sentAt: now.AddMinutes(-61)).ConfigureAwait(true);
        Assert.Equal(InboundPlacement.Appended, old.Placement);

        _ = await this.SeedConversationAsync(tenant, "unassigned").ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "unassigned", "nobody").ConfigureAwait(true);

        Assert.Empty(await this.RowsAsync(tenant).ConfigureAwait(true));

        // The same conversations queue for a customer's own recent message.
        _ = await this.ReceiveAsync(tenant, "echo", "theirs").ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "history", "newer").ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "late", "59", sentAt: now.AddMinutes(-59)).ConfigureAwait(true);

        Assert.Equal(
            new[] { echo, history, late }.Order().Select(c => new Row(a, c, NotificationReason.CustomerMessage)),
            await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task CustomerMessage_QueuesNoRow_ForAMutedConversationADisabledOrAnErasedAssignee()
    {
        Organization tenant = await this.SeedOrganizationAsync("muted").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid disabled = await this.SeedMemberAsync(tenant, "3").ConfigureAwait(true);
        Guid erased = await this.SeedMemberAsync(tenant, erased: true).ConfigureAwait(true);

        Guid muted = await this.SeedConversationAsync(tenant, "muted", a).ConfigureAwait(true);
        await this.MuteAsync(tenant, muted, _time.GetUtcNow().AddHours(1)).ConfigureAwait(true);
        Guid expired = await this.SeedConversationAsync(tenant, "expired", a).ConfigureAwait(true);
        await this.MuteAsync(tenant, expired, _time.GetUtcNow().AddSeconds(-1)).ConfigureAwait(true);
        Guid gone = await this.SeedConversationAsync(tenant, "gone", disabled, erased, a).ConfigureAwait(true);

        _ = await this.ReceiveAsync(tenant, "muted", "m1").ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "expired", "m2").ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "gone", "m3").ConfigureAwait(true);

        Assert.Equal(
            new[] { expired, gone }.Order().Select(c => new Row(a, c, NotificationReason.CustomerMessage)),
            await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task CustomerMessage_ThatClearsTheAssigneesOfAResolvedConversation_QueuesNoRow()
    {
        Organization tenant = await this.SeedOrganizationAsync("resolved").ConfigureAwait(true);
        Organization automatic = tenant with { Account = await this.SeedAccountAsync(tenant.Id).ConfigureAwait(true) };
        _ = await _routingSettings!.SaveSettingsAsync(
            tenant.Id,
            new RoutingSettings { ChannelAccountId = automatic.Account, Mode = RoutingMode.RoundRobin },
            [],
            resetCycle: true,
            MemberId.NewVersion7()).ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid manual = await this.SeedConversationAsync(tenant, "manual", a).ConfigureAwait(true);
        Guid redistributed = await this.SeedConversationAsync(automatic, "automatic", a).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = {Resolved} WHERE id IN ('{manual}', '{redistributed}');").ConfigureAwait(true);

        _ = await this.ReceiveAsync(tenant, "manual", "back").ConfigureAwait(true);
        _ = await this.ReceiveAsync(automatic, "automatic", "back").ConfigureAwait(true);

        ConversationRecord? cleared = await _conversations!.GetConversationAsync(tenant.Id, redistributed).ConfigureAwait(true);
        Assert.Empty(cleared!.AssigneeMemberIds);
        Assert.Equal(Rows(NotificationReason.CustomerMessage, manual, a), await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task CustomerMessage_IsCollapsedWhileARowWaitsAndForAMinuteAfterItWasSent()
    {
        Organization tenant = await this.SeedOrganizationAsync("collapse").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, "t", a).ConfigureAwait(true);

        async Task<int> ReceiveAndCountAsync(string messageId)
        {
            _ = await this.ReceiveAsync(tenant, "t", messageId).ConfigureAwait(true);
            return (await this.RowsAsync(tenant).ConfigureAwait(true)).Count;
        }

        Assert.Equal(1, await ReceiveAndCountAsync("first").ConfigureAwait(true));
        Assert.Equal(1, await ReceiveAndCountAsync("while-pending").ConfigureAwait(true));

        PushJob job = Assert.Single(await _push!.ClaimPushJobsAsync(tenant.Id, 10).ConfigureAwait(true));
        Assert.Equal(1, await ReceiveAndCountAsync("while-sending").ConfigureAwait(true));

        await _push.RecordPushOutcomesAsync(tenant.Id, [new PushJobOutcome { OutboxId = job.Entry.Id, State = PushDeliveryState.Sent, FailureCode = string.Empty }]).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, await ReceiveAndCountAsync("30-seconds-after").ConfigureAwait(true));

        _time.Advance(TimeSpan.FromSeconds(90));
        Assert.Equal(2, await ReceiveAndCountAsync("2-minutes-after").ConfigureAwait(true));
    }

    [Fact]
    public async Task Assignment_QueuesForTheAddedMembersExceptTheOneWhoDidIt()
    {
        Organization tenant = await this.SeedOrganizationAsync("manual").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid manager = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);

        Assert.True(await this.AssignAsync(tenant, conversation, manager, a, manager).ConfigureAwait(true));
        Assert.Equal(Rows(NotificationReason.ConversationAssigned, conversation, a), await this.RowsAsync(tenant).ConfigureAwait(true));

        Assert.True(await this.AssignAsync(tenant, conversation, manager, a, manager).ConfigureAwait(true));
        Assert.True(await this.AssignAsync(tenant, conversation, manager, a).ConfigureAwait(true));
        Assert.True(await this.AssignAsync(tenant, conversation, manager).ConfigureAwait(true));

        Assert.Equal(Rows(NotificationReason.ConversationAssigned, conversation, a), await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task Assignment_ByTheSystemQueues_ASelfClaimAndAGroupDoNot_AndAMuteDoesNotHoldItBack()
    {
        Organization tenant = await this.SeedOrganizationAsync("system").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid b = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid distributed = await this.SeedConversationAsync(tenant, "distributed").ConfigureAwait(true);
        Guid claimed = await this.SeedConversationAsync(tenant, "claimed").ConfigureAwait(true);
        Guid group = await this.SeedConversationAsync(tenant, "group", ChannelConversationKind.Group).ConfigureAwait(true);
        Guid muted = await this.SeedConversationAsync(tenant, "muted").ConfigureAwait(true);
        await this.MuteAsync(tenant, muted, _time.GetUtcNow().AddHours(1)).ConfigureAwait(true);
        await this.PoolAsync(tenant, a, b).ConfigureAwait(true);

        AutoAssignRequest first = new() { Mode = RoutingMode.RoundRobin, Candidates = [a] };
        Assert.Equal(a, (await _autoAssign!.TryAutoAssignAsync(tenant.Id, distributed, first).ConfigureAwait(true)).AssignedMemberId);
        Assert.Equal(Rows(NotificationReason.ConversationAssigned, distributed, a), await this.RowsAsync(tenant).ConfigureAwait(true));

        AutoAssignRequest extra = new() { Mode = RoutingMode.RoundRobin, Candidates = [a, b] };
        Assert.Equal(b, (await _autoAssign.TryEscalateAsync(tenant.Id, distributed, extra).ConfigureAwait(true)).AssignedMemberId);
        List<Row> escalated = [.. Rows(NotificationReason.ConversationAssigned, distributed, a, b)];
        Assert.Equal(escalated, await this.RowsAsync(tenant).ConfigureAwait(true));

        AutoAssignRequest claim = new() { Mode = RoutingMode.RoundRobin, Candidates = [a], StickyMemberId = a, ActingMemberId = a };
        Assert.Equal(a, (await _autoAssign.TryAutoAssignAsync(tenant.Id, claimed, claim).ConfigureAwait(true)).AssignedMemberId);
        Assert.True(await this.AssignAsync(tenant, group, b, a).ConfigureAwait(true));
        Assert.Equal(escalated, await this.RowsAsync(tenant).ConfigureAwait(true));

        Assert.True(await this.AssignAsync(tenant, muted, b, a).ConfigureAwait(true));
        Assert.Contains(new Row(a, muted, NotificationReason.ConversationAssigned), await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task ARefusedOutboxInsert_StoresNeitherTheMessageNorTheAssignees()
    {
        Organization tenant = await this.SeedOrganizationAsync("refused").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid b = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t", a).ConfigureAwait(true);
        Guid unassigned = await this.SeedConversationAsync(tenant, "free").ConfigureAwait(true);
        await this.PoolAsync(tenant, b).ConfigureAwait(true);
        await this.ExecAsync(
            """
            CREATE FUNCTION nx_test_refuse_push() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'push refused'; END $$;
            CREATE TRIGGER nx_test_refuse_push BEFORE INSERT ON notification_outbox FOR EACH ROW EXECUTE FUNCTION nx_test_refuse_push();
            """).ConfigureAwait(true);
        long messages = await this.CountAsync("SELECT count(*) FROM omni_message;").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(() => this.ReceiveAsync(tenant, "t", "lost")).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<PostgresException>(() => this.AssignAsync(tenant, conversation, a, a, b)).ConfigureAwait(true);
        AutoAssignRequest request = new() { Mode = RoutingMode.RoundRobin, Candidates = [b] };
        _ = await Assert.ThrowsAsync<PostgresException>(() => _autoAssign!.TryAutoAssignAsync(tenant.Id, unassigned, request)).ConfigureAwait(true);

        Assert.Equal(messages, await this.CountAsync("SELECT count(*) FROM omni_message;").ConfigureAwait(true));
        Assert.Equal([a], (await _conversations!.GetConversationAsync(tenant.Id, conversation).ConfigureAwait(true))!.AssigneeMemberIds);
        Assert.Empty((await _conversations.GetConversationAsync(tenant.Id, unassigned).ConfigureAwait(true))!.AssigneeMemberIds);
    }

    [Fact]
    public async Task ASecondOrganization_GetsNoRow_AndTheClaimReturnsTheConversationAndTheReason()
    {
        Organization first = await this.SeedOrganizationAsync("first").ConfigureAwait(true);
        Organization second = await this.SeedOrganizationAsync("second").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(first).ConfigureAwait(true);
        Guid stranger = await this.SeedMemberAsync(second).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(first, "t").ConfigureAwait(true);
        _ = await this.SeedConversationAsync(second, "t", stranger).ConfigureAwait(true);

        Assert.False(await this.AssignAsync(second, conversation, stranger, a).ConfigureAwait(true));
        Assert.True(await this.AssignAsync(first, conversation, stranger, a, stranger).ConfigureAwait(true));
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Empty(await this.RowsAsync(second).ConfigureAwait(true));
        Assert.Empty(await _push!.ClaimPushJobsAsync(second.Id, 10).ConfigureAwait(true));
        NotificationOutboxEntry entry = Assert.Single(await _push.ClaimPushJobsAsync(first.Id, 10).ConfigureAwait(true)).Entry;
        Assert.Equal(new MemberId(a), entry.MemberId);
        Assert.Equal(conversation, entry.ConversationId);
        Assert.Equal(NotificationReason.ConversationAssigned, entry.Reason);
        Assert.Equal(RoomId.Empty, entry.RoomId);
    }

    [Fact]
    public async Task Assignment_OfADisabledAndAnErasedMemberBesideAnActiveOne_QueuesForTheActiveOneOnly()
    {
        Organization tenant = await this.SeedOrganizationAsync("departed").ConfigureAwait(true);
        Guid active = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid disabled = await this.SeedMemberAsync(tenant, status: "3").ConfigureAwait(true);
        Guid erased = await this.SeedMemberAsync(tenant, erased: true).ConfigureAwait(true);
        Guid manager = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);

        Assert.True(await this.AssignAsync(tenant, conversation, manager, active, disabled, erased).ConfigureAwait(true));

        Assert.Equal(Rows(NotificationReason.ConversationAssigned, conversation, active), await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task CustomerMessage_WithARowPendingForOneAssignee_StillQueuesForTheOther()
    {
        Organization tenant = await this.SeedOrganizationAsync("pending").ConfigureAwait(true);
        Guid a = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid b = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t", a).ConfigureAwait(true);
        _ = await this.ReceiveAsync(tenant, "t", "m1").ConfigureAwait(true);

        // B is added by themself, so the assignment queues nothing.
        Assert.True(await this.AssignAsync(tenant, conversation, b, a, b).ConfigureAwait(true));
        _ = await this.ReceiveAsync(tenant, "t", "m2").ConfigureAwait(true);

        Assert.Equal(Rows(NotificationReason.CustomerMessage, conversation, a, b), await this.RowsAsync(tenant).ConfigureAwait(true));
    }

    private static IEnumerable<Row> Rows(NotificationReason reason, Guid conversation, params Guid[] members)
        => members.Order().Select(member => new Row(member, conversation, reason));

    private async Task PoolAsync(Organization tenant, params Guid[] agents)
        => _ = await _routingSettings!.SaveSettingsAsync(
            tenant.Id,
            new RoutingSettings { ChannelAccountId = tenant.Account, Mode = RoutingMode.RoundRobin },
            [.. agents.Select(static (agent, position) => new RoutingAgent(agent, 1, position))],
            resetCycle: true,
            MemberId.NewVersion7()).ConfigureAwait(false);

    private Task<bool> AssignAsync(Organization tenant, Guid conversation, Guid actor, params Guid[] assignees)
        => _conversations!.SetConversationAssigneesAsync(tenant.Id, conversation, assignees, new MemberId(actor));

    private Task<ApplyInboundResult> ReceiveAsync(
        Organization tenant,
        string thread,
        string messageId,
        bool isSelf = false,
        DateTimeOffset? sentAt = null,
        ChannelConversationKind kind = ChannelConversationKind.Direct)
        => _inbound!.ApplyInboundMessageAsync(tenant.Id, new InboundMessageInput
        {
            ChannelAccountId = tenant.Account,
            ProviderThreadId = thread,
            ProviderUserId = "user-" + thread,
            DisplayName = "Khách",
            ProviderMessageId = messageId,
            Body = "xin chào",
            SentAt = sentAt ?? _time.GetUtcNow(),
            IsSelf = isSelf,
            Kind = kind,
        });

    private Task<Guid> SeedConversationAsync(Organization tenant, string thread, params Guid[] assignees)
        => this.SeedConversationAsync(tenant, thread, ChannelConversationKind.Direct, assignees);

    // The first message is old enough to alert nobody; the assignees are set behind the stores, which would queue a row.
    private async Task<Guid> SeedConversationAsync(Organization tenant, string thread, ChannelConversationKind kind, params Guid[] assignees)
    {
        ApplyInboundResult result = await this
            .ReceiveAsync(tenant, thread, "seed-" + thread, sentAt: _time.GetUtcNow().AddMinutes(-45).AddHours(-1), kind: kind)
            .ConfigureAwait(false);
        string ids = string.Join(',', assignees.Select(static id => $"'{id}'"));
        await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY[{ids}]::uuid[], state = {Open} WHERE id = '{result.ConversationId}';").ConfigureAwait(false);
        return result.ConversationId;
    }

    private async Task<Organization> SeedOrganizationAsync(string slug)
    {
        OrganizationId id = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{id.Value}', '{slug}-{id.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return new Organization(id, await this.SeedAccountAsync(id).ConfigureAwait(false));
    }

    private async Task<Guid> SeedAccountAsync(OrganizationId organization)
    {
        ChannelAccountRecord saved = await _seed!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Kênh",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return saved.Id;
    }

    private async Task<Guid> SeedMemberAsync(Organization tenant, string status = "2", bool erased = false)
    {
        Guid id = Guid.CreateVersion7();
        string erasedAt = erased ? "now()" : "NULL";
        await this.ExecAsync(
            $"INSERT INTO member (organization_id, id, display_name, organization_role, status, erased_at) VALUES ('{tenant.Id.Value}', '{id}', 'Nhân viên', 3, {status}, {erasedAt});")
            .ConfigureAwait(false);
        return id;
    }

    private Task MuteAsync(Organization tenant, Guid conversation, DateTimeOffset until)
        => this.ExecAsync(
            $"INSERT INTO omni_conversation_marker (organization_id, conversation_id, muted_until) VALUES ('{tenant.Id.Value}', '{conversation}', '{until:O}');");

    private async Task<List<Row>> RowsAsync(Organization tenant)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                $"SELECT member_id, conversation_id, reason FROM notification_outbox WHERE organization_id = '{tenant.Id.Value}' AND room_id IS NULL;",
                connection);
            List<Row> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    rows.Add(new Row(reader.GetGuid(0), reader.GetGuid(1), (NotificationReason)reader.GetInt16(2)));
                }
            }

            return [.. rows.OrderBy(static row => row.Conversation).ThenBy(static row => row.Member)];
        }
    }

    private async Task<long> CountAsync(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed record Organization(OrganizationId Id, Guid Account);

    private readonly record struct Row(Guid Member, Guid Conversation, NotificationReason Reason);
}
