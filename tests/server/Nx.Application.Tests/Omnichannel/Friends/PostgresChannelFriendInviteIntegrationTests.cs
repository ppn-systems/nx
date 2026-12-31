// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Friends;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Friends;

/// <summary>Received friend requests against PostgreSQL: what an event writes and what an answer writes.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresChannelFriendInviteIntegrationTests : IAsyncLifetime
{
    private const string Thread = "person-1";
    private const string Greeting = "Chào shop, mình hỏi hàng";

    private static readonly DateTimeOffset s_start = new(2026, 12, 31, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(s_start);
    private readonly InMemoryIdentityStore _audit = new();
    private readonly MemberId _agent = MemberId.NewVersion7();

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _runtime = null!;
    private PostgresOmnichannelTestStores _stores = null!;
    private PostgresInboundMessageStore _inbound = null!;
    private PostgresChannelFriendInviteStore _invites = null!;
    private PostgresChannelFriendRequestStore _friends = null!;
    private OrganizationId _organization;
    private Guid _account;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string connection = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(connection);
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
        _runtime = PostgresDataSourceFactory.Create(
            new NpgsqlConnectionStringBuilder(connection) { Username = "nx_runtime", Password = "nx_runtime_test" }.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtime);
        _inbound = new PostgresInboundMessageStore(_runtime, _time);
        _invites = new PostgresChannelFriendInviteStore(_runtime);
        _friends = new PostgresChannelFriendRequestStore(_runtime);
        (_organization, _account) = await this.SeedAccountAsync("inv").ConfigureAwait(false);
        await this.SeedMemberAsync(_agent).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync().ConfigureAwait(false);
        await _admin.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Request_FromANewPerson_MakesOneUnreadCard_WithoutNameProviderIdOrWaitingTime()
    {
        ApplyInboundResult applied = await this.ApplyAsync(this.Request("c1")).ConfigureAwait(true);

        Assert.True(applied.Created);
        Assert.Equal(1, applied.Seq);
        Assert.Equal(
            "|t|1|1|t|t|1",
            await this.TextAsync(
                $"""
                SELECT concat_ws('|', ct.display_name, c.is_stranger, c.last_seq, m.direction, m.provider_message_id IS NULL,
                                 c.last_inbound_at IS NULL AND c.waiting_since IS NULL, i.state)
                FROM omni_conversation c
                JOIN omni_contact ct ON ct.organization_id = c.organization_id AND ct.id = c.contact_id
                JOIN omni_message m ON m.organization_id = c.organization_id AND m.conversation_id = c.id
                JOIN omni_friend_invite i ON i.organization_id = c.organization_id AND i.conversation_id = c.id AND i.seq = m.seq
                WHERE c.organization_id = '{_organization.Value}' AND c.id = '{applied.ConversationId}';
                """).ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("omni_deal").ConfigureAwait(true));
        ChannelMessageRecord? message = await _stores.Messages.GetMessageAsync(_organization, applied.MessageId).ConfigureAwait(true);
        Assert.Equal(ChannelFriendInviteState.Waiting, message!.FriendInvite!.State);
        Assert.Equal(Greeting, message.Body);
    }

    [Fact]
    public async Task Request_DeliveredAgain_OrWithoutIdsWithinADay_StoresNothing_AndADifferentOneReplacesTheOpenCard()
    {
        ApplyInboundResult first = await this.ApplyAsync(this.Request("c1")).ConfigureAwait(true);

        Assert.False((await this.ApplyAsync(this.Request("c1")).ConfigureAwait(true)).Created);
        Assert.False((await this.ApplyAsync(this.Request(null)).ConfigureAwait(true)).Created);
        ApplyInboundResult other = await this.ApplyAsync(this.Request("c2")).ConfigureAwait(true);

        Assert.True(other.Created);
        Assert.Equal(first.ConversationId, other.ConversationId);
        Assert.Equal("6,1", await this.CardsAsync().ConfigureAwait(true));
    }

    [Theory]
    [InlineData(ChannelFriendEventKind.Withdrawn, ChannelFriendActor.Person, "6", true)]
    [InlineData(ChannelFriendEventKind.Withdrawn, ChannelFriendActor.Account, "1", true)]
    [InlineData(ChannelFriendEventKind.Rejected, ChannelFriendActor.Account, "5", true)]
    [InlineData(ChannelFriendEventKind.Rejected, ChannelFriendActor.Person, "1", true)]
    [InlineData(ChannelFriendEventKind.Added, ChannelFriendActor.Person, "4", false)]
    [InlineData(ChannelFriendEventKind.Added, ChannelFriendActor.Unknown, "4", false)]
    [InlineData(ChannelFriendEventKind.Removed, ChannelFriendActor.Account, "1", true)]
    public async Task Change_ClosesTheCardOnlyForTheSideThatCanDoThat(ChannelFriendEventKind kind, ChannelFriendActor actor, string card, bool stranger)
    {
        _ = await this.ApplyAsync(this.Request("c1")).ConfigureAwait(true);

        ApplyInboundResult changed = await this.ApplyAsync(this.Change(kind, actor)).ConfigureAwait(true);

        Assert.Equal(card, await this.CardsAsync().ConfigureAwait(true));
        Assert.Equal(stranger, await this.StrangerAsync().ConfigureAwait(true));
        Assert.Equal(!stranger, changed.SummaryChanged);
    }

    [Fact]
    public async Task Change_WithoutAnOpenCard_StillMarksAndClears_AndAnUnknownPersonGetsNothing()
    {
        _ = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Removed, ChannelFriendActor.Person)).ConfigureAwait(true);
        _ = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Added, ChannelFriendActor.Account)).ConfigureAwait(true);
        Assert.Equal(0L, await this.CountAsync("omni_contact").ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("omni_conversation").ConfigureAwait(true));

        _ = await _inbound.ApplyInboundMessageAsync(_organization, this.Message("m1", s_start)).ConfigureAwait(true);
        ApplyInboundResult removed = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Removed, ChannelFriendActor.Person)).ConfigureAwait(true);
        Assert.True(removed.SummaryChanged);
        Assert.True(await this.StrangerAsync().ConfigureAwait(true));

        ApplyInboundResult added = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Added, ChannelFriendActor.Person)).ConfigureAwait(true);
        Assert.True(added.SummaryChanged);
        Assert.False(await this.StrangerAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task RequestWithoutIds_AfterAClosedCard_IsNewOnlyAfterADay_OrAfterAcceptedWhenMarkedAgain()
    {
        _ = await this.ApplyAsync(this.Request("c1")).ConfigureAwait(true);
        _ = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Rejected, ChannelFriendActor.Account)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(23));
        Assert.False((await this.ApplyAsync(this.Request(null)).ConfigureAwait(true)).Created);
        _time.Advance(TimeSpan.FromHours(2));
        Assert.True((await this.ApplyAsync(this.Request(null)).ConfigureAwait(true)).Created);

        _ = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Added, ChannelFriendActor.Person)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(25));
        Assert.False((await this.ApplyAsync(this.Request(null)).ConfigureAwait(true)).Created);
        _ = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Removed, ChannelFriendActor.Person)).ConfigureAwait(true);
        Assert.True((await this.ApplyAsync(this.Request(null)).ConfigureAwait(true)).Created);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(-5)]
    public async Task FirstMessageAfterACard_IsAnOrdinaryFirstMessage_AlsoWhenSentBeforeIt(int seconds)
    {
        _ = await this.ApplyAsync(this.Request("c1")).ConfigureAwait(true);
        Assert.Equal(0L, await this.CountAsync("omni_deal").ConfigureAwait(true));

        _ = await _inbound.ApplyInboundMessageAsync(_organization, this.Message("m1", s_start.AddSeconds(seconds))).ConfigureAwait(true);

        Assert.Equal(1L, await this.CountAsync("omni_deal").ConfigureAwait(true));
        Assert.Equal(
            "t|t",
            await this.TextAsync($"SELECT concat_ws('|', last_inbound_at IS NOT NULL, waiting_since IS NOT NULL) FROM omni_conversation WHERE organization_id = '{_organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task UnassignedCount_LeavesOutAConversationNobodyHasWrittenIn()
    {
        PostgresInboxFilterStore filters = new(_runtime);
        _ = await this.ApplyAsync(this.Request("c1")).ConfigureAwait(true);
        long alone = (await filters.CountAsync(_organization, _agent, false, []).ConfigureAwait(true)).Unassigned;

        _ = await _inbound.ApplyInboundMessageAsync(_organization, this.Message("m1", s_start.AddSeconds(5))).ConfigureAwait(true);

        Assert.Equal(0, alone);
        Assert.Equal(1, (await filters.CountAsync(_organization, _agent, false, []).ConfigureAwait(true)).Unassigned);
    }

    [Fact]
    public async Task Answer_ByTwoAgentsAtOnce_QueuesOneCommandAndOneAuditRow_AndTheOtherSeesTheState()
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        ChannelFriendInviteService service = this.Service();
        MemberId second = MemberId.NewVersion7();
        await this.SeedMemberAsync(second).ConfigureAwait(true);

        ChannelFriendAnswerResult[] results = await Task.WhenAll(
            service.AnswerAsync(this.Agent(_agent), card.Conversation, card.Message, ChannelFriendInviteAnswer.Accept),
            service.AnswerAsync(this.Agent(second), card.Conversation, card.Message, ChannelFriendInviteAnswer.Decline)).ConfigureAwait(true);

        ChannelFriendAnswerResult won = Assert.Single(results, r => r.Status == OpStatus.Ok);
        ChannelFriendAnswerResult lost = Assert.Single(results, r => r.Status == OpStatus.Conflict);
        Assert.Equal(won.Invite!.State, lost.Invite!.State);
        Assert.Equal(1L, await this.CountAsync("omni_connector_command").ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync("omni_channel_friend_request").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{_organization.Value}' AND action IN (100, 101);").ConfigureAwait(true));
    }

    [Fact]
    public async Task Answer_ChecksPermissionAssigneeCardSwitchAndAccount_AndWritesNothing()
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        ChannelFriendInviteService service = this.Service();
        RequestContext agent = this.Agent(_agent);

        Assert.Equal(OpStatus.Forbidden, (await service.AnswerAsync(Context(_agent, _organization), card.Conversation, card.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.AnswerAsync(agent, card.Conversation, Guid.CreateVersion7(), ChannelFriendInviteAnswer.Accept).ConfigureAwait(true)).Status);
        ChannelFriendAnswerResult off = await this.Service(enabled: false).AnswerAsync(agent, card.Conversation, card.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestRefusal.KillSwitchOff, off.Refusal);

        await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY['{Guid.CreateVersion7()}']::uuid[] WHERE organization_id = '{_organization.Value}';").ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, (await service.AnswerAsync(agent, card.Conversation, card.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true)).Status);
        await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = '{{}}' WHERE organization_id = '{_organization.Value}';").ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_channel_account SET state = {(int)ChannelAccountState.Degraded} WHERE organization_id = '{_organization.Value}';").ConfigureAwait(true);
        ChannelFriendAnswerResult inactive = await service.AnswerAsync(agent, card.Conversation, card.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestRefusal.AccountNotActive, inactive.Refusal);
        Assert.Equal(0L, await this.CountAsync("omni_connector_command").ConfigureAwait(true));
    }

    [Fact]
    public async Task Reserve_HoldsOneAtATimeAndThreeSecondsApartPerAccount()
    {
        Card first = await this.SeedCardAsync().ConfigureAwait(true);
        Card second = await this.SeedCardAsync("person-2").ConfigureAwait(true);
        Guid request = await this.ReserveAsync(first, ChannelFriendRequestKind.Accept).ConfigureAwait(true);

        ChannelFriendAnswerResult waiting = await this.Service().AnswerAsync(this.Agent(_agent), second.Conversation, second.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestRefusal.AnswerTooSoon, waiting.Refusal);

        await this.RecordAsync(request, ChannelFriendAnswerOutcome.Succeeded).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(ChannelFriendRequestRefusal.AnswerTooSoon, (await this.Service().AnswerAsync(this.Agent(_agent), second.Conversation, second.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true)).Refusal);
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(OpStatus.Ok, (await this.Service().AnswerAsync(this.Agent(_agent), second.Conversation, second.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true)).Status);
    }

    [Theory]
    [InlineData(ChannelFriendInvitePolicy.DailyCap - 1, 1, ChannelFriendRequestRefusal.None)]
    [InlineData(ChannelFriendInvitePolicy.DailyCap, 1, ChannelFriendRequestRefusal.DailyCapReached)]
    [InlineData(ChannelFriendInvitePolicy.DailyCap, 25, ChannelFriendRequestRefusal.None)]
    public async Task Reserve_CountsTheAnswersOfTheAccountInADay_AndNoOlderOnes(int answers, int hoursOld, ChannelFriendRequestRefusal refusal)
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO omni_channel_friend_request
                (organization_id, id, channel_account_id, kind, status, requested_by_member_id, created_at, updated_at, conversation_id, seq)
            SELECT '{_organization.Value}', gen_random_uuid(), '{_account}', {(int)ChannelFriendRequestKind.Accept}, {(int)ChannelFriendRequestStatus.Sent},
                   '{_agent.Value}', at, at, '{Guid.CreateVersion7()}', 1
            FROM (SELECT timestamptz '{s_start.AddHours(-hoursOld):O}' AS at FROM generate_series(1, {answers})) AS old;
            """).ConfigureAwait(true);

        ChannelFriendAnswerResult result = await this.Service()
            .AnswerAsync(this.Agent(_agent), card.Conversation, card.Message, ChannelFriendInviteAnswer.Accept)
            .ConfigureAwait(true);

        Assert.Equal(refusal, result.Refusal);
    }

    [Fact]
    public async Task Reserve_AfterANote_WaitsTenMinutes_AndAllowsThreeAttemptsADay()
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        ChannelFriendInviteService service = this.Service();
        for (int attempt = 0; attempt < ChannelFriendInvitePolicy.AttemptsPerCard; attempt++)
        {
            Guid request = await this.ReserveAsync(card, ChannelFriendRequestKind.Accept).ConfigureAwait(true);
            await this.RecordAsync(request, ChannelFriendAnswerOutcome.Unknown).ConfigureAwait(true);
            _time.Advance(ChannelFriendInvitePolicy.MinSpacing);
            Assert.Equal(
                attempt < 2 ? ChannelFriendRequestRefusal.AnswerWaiting : ChannelFriendRequestRefusal.AnswerAttemptsUsed,
                (await service.AnswerAsync(this.Agent(_agent), card.Conversation, card.Message, ChannelFriendInviteAnswer.Accept).ConfigureAwait(true)).Refusal);
            _time.Advance(ChannelFriendInvitePolicy.RetryWait);
        }
    }

    [Theory]
    [InlineData(ChannelFriendRequestKind.Accept, ChannelFriendAnswerOutcome.Succeeded, "4", "0", false)]
    [InlineData(ChannelFriendRequestKind.Decline, ChannelFriendAnswerOutcome.Succeeded, "5", "0", true)]
    [InlineData(ChannelFriendRequestKind.Accept, ChannelFriendAnswerOutcome.Refused, "1", "2", true)]
    [InlineData(ChannelFriendRequestKind.Accept, ChannelFriendAnswerOutcome.Unknown, "1", "1", true)]
    [InlineData(ChannelFriendRequestKind.Accept, ChannelFriendAnswerOutcome.NotCalled, "1", "0", true)]
    public async Task Outcome_SettlesTheCard(ChannelFriendRequestKind kind, ChannelFriendAnswerOutcome outcome, string state, string note, bool stranger)
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        Guid request = await this.ReserveAsync(card, kind).ConfigureAwait(true);

        await this.RecordAsync(request, outcome).ConfigureAwait(true);

        Assert.Equal(state, await this.CardsAsync().ConfigureAwait(true));
        Assert.Equal(note, await this.TextAsync($"SELECT note::text FROM omni_friend_invite WHERE organization_id = '{_organization.Value}';").ConfigureAwait(true));
        Assert.Equal(stranger, await this.StrangerAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task LateSuccess_AfterExpiry_ClosesTheCard_AndTheWaitingSecondAnswerIsNotSent()
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        Guid late = await this.ReserveAsync(card, ChannelFriendRequestKind.Accept).ConfigureAwait(true);
        Assert.Equal(ChannelFriendAnswerStart.Marked, await _invites.MarkStartedAsync(_organization, late, _time.GetUtcNow()).ConfigureAwait(true));
        Assert.Equal(ChannelFriendAnswerStart.AlreadyStarted, await _invites.MarkStartedAsync(_organization, late, _time.GetUtcNow()).ConfigureAwait(true));
        _time.Advance(ChannelFriendRequestPolicy.CommandLifetime + ChannelFriendRequestPolicy.ExpiryGrace + TimeSpan.FromSeconds(1));
        _ = await _friends.ExpireStaleAsync(_organization, _account, _time.GetUtcNow(), ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace).ConfigureAwait(true);
        Assert.Equal("1", await this.CardsAsync().ConfigureAwait(true));
        _time.Advance(ChannelFriendInvitePolicy.RetryWait);
        Guid waiting = await this.ReserveAsync(card, ChannelFriendRequestKind.Decline).ConfigureAwait(true);

        await this.RecordAsync(late, ChannelFriendAnswerOutcome.Succeeded).ConfigureAwait(true);

        Assert.Equal("4", await this.CardsAsync().ConfigureAwait(true));
        Assert.Equal(ChannelFriendAnswerStart.Superseded, await _invites.MarkStartedAsync(_organization, waiting, _time.GetUtcNow()).ConfigureAwait(true));
    }

    [Fact]
    public async Task EchoBeforeTheOutcome_KeepsTheCardClosed_AndTheLedgerStillRecords()
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        Guid request = await this.ReserveAsync(card, ChannelFriendRequestKind.Accept).ConfigureAwait(true);
        _ = await this.ApplyAsync(this.Change(ChannelFriendEventKind.Added, ChannelFriendActor.Account)).ConfigureAwait(true);

        await this.RecordAsync(request, ChannelFriendAnswerOutcome.Blocked).ConfigureAwait(true);

        Assert.Equal("4", await this.CardsAsync().ConfigureAwait(true));
        _ = Assert.NotNull((await _friends.GetBlockStreakAsync(_organization, _account, s_start.AddDays(-1)).ConfigureAwait(true)).LastBlockedAt);
    }

    [Fact]
    public async Task ThreeUnexplainedRefusalsInARow_PauseTheAccount()
    {
        for (int i = 1; i <= ChannelFriendInvitePolicy.RefusalStreak; i++)
        {
            Card card = await this.SeedCardAsync("streak-" + i).ConfigureAwait(true);
            Guid request = await this.ReserveAsync(card, ChannelFriendRequestKind.Accept).ConfigureAwait(true);
            _ = await _invites.MarkStartedAsync(_organization, request, _time.GetUtcNow()).ConfigureAwait(true);
            await this.RecordAsync(request, ChannelFriendAnswerOutcome.Refused, ChannelFriendInvitePolicy.UnexplainedRefusalCode).ConfigureAwait(true);
            ChannelFriendBlockStreak streak = await _friends.GetBlockStreakAsync(_organization, _account, s_start.AddDays(-1)).ConfigureAwait(true);
            Assert.Equal(i == ChannelFriendInvitePolicy.RefusalStreak, streak.LastBlockedAt is not null);
            _time.Advance(TimeSpan.FromMinutes(1));
        }
    }

    [Fact]
    public async Task Close_OfACardWithANote_NeedsNoAccountAndIsAudited()
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        ChannelFriendInviteService service = this.Service(enabled: false);
        RequestContext agent = this.Agent(_agent);
        Assert.Equal(OpStatus.Conflict, (await service.AnswerAsync(agent, card.Conversation, card.Message, ChannelFriendInviteAnswer.Close).ConfigureAwait(true)).Status);
        await this.RecordAsync(await this.ReserveAsync(card, ChannelFriendRequestKind.Accept).ConfigureAwait(true), ChannelFriendAnswerOutcome.Unknown).ConfigureAwait(true);

        ChannelFriendAnswerResult closed = await service.AnswerAsync(agent, card.Conversation, card.Message, ChannelFriendInviteAnswer.Close).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, closed.Status);
        Assert.Equal("6", await this.CardsAsync().ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{_organization.Value}' AND action = {(int)AuditAction.FriendInviteDismissed};").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnotherOrganization_SeesNoCard_AndChangesNothingOfThisOne()
    {
        Card card = await this.SeedCardAsync().ConfigureAwait(true);
        Guid request = await this.ReserveAsync(card, ChannelFriendRequestKind.Accept).ConfigureAwait(true);
        (OrganizationId other, Guid otherAccount) = await this.SeedAccountAsync("other").ConfigureAwait(true);

        _ = await _inbound.ApplyFriendEventAsync(other, this.Change(ChannelFriendEventKind.Added, ChannelFriendActor.Person)).ConfigureAwait(true);
        await _invites.RecordAsync(other, request, ChannelFriendAnswerOutcome.Succeeded, null, _time.GetUtcNow()).ConfigureAwait(true);
        _ = await _friends.ExpireStaleAsync(other, null, _time.GetUtcNow().AddDays(1), ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace).ConfigureAwait(true);
        ChannelFriendAnswerReservation dismissed = await _invites
            .DismissAsync(other, card.Conversation, 1, AuditLogEntry.Create(other, _agent, AuditAction.FriendInviteDismissed, _time.GetUtcNow()), _time.GetUtcNow())
            .ConfigureAwait(true);

        Assert.Equal(ChannelFriendAnswerReservationOutcome.NotFound, dismissed.Outcome);
        Assert.False(await _invites.HasOpenCardAsync(other, _account, Thread).ConfigureAwait(true));
        Assert.True(await _invites.HasOpenCardAsync(_organization, _account, Thread).ConfigureAwait(true));
        Assert.Null(await _stores.Messages.GetMessageAsync(other, card.Message).ConfigureAwait(true));
        Assert.Equal("2", await this.CardsAsync().ConfigureAwait(true));
        Assert.NotEqual(_account, otherAccount);
    }

    private InboundFriendEventInput Request(string? control, string thread = Thread)
        => new(_account, thread, ChannelFriendEventKind.Requested, ChannelFriendActor.Person, Greeting, control);

    private InboundFriendEventInput Change(ChannelFriendEventKind kind, ChannelFriendActor actor)
        => new(_account, Thread, kind, actor);

    private InboundMessageInput Message(string id, DateTimeOffset sentAt)
        => new()
        {
            ChannelAccountId = _account,
            ProviderThreadId = Thread,
            ProviderUserId = Thread,
            DisplayName = "Khách thử",
            ProviderMessageId = id,
            Body = "xin chào",
            SentAt = sentAt,
        };

    private Task<ApplyInboundResult> ApplyAsync(InboundFriendEventInput input) => _inbound.ApplyFriendEventAsync(_organization, input);

    private async Task<Card> SeedCardAsync(string thread = Thread)
    {
        ApplyInboundResult applied = await this.ApplyAsync(this.Request("c-" + thread, thread)).ConfigureAwait(false);
        return new Card(applied.ConversationId, applied.MessageId, applied.Seq);
    }

    private async Task<Guid> ReserveAsync(Card card, ChannelFriendRequestKind kind)
    {
        ChannelFriendAnswerResult result = await this.Service()
            .AnswerAsync(
                this.Agent(_agent),
                card.Conversation,
                card.Message,
                kind == ChannelFriendRequestKind.Accept ? ChannelFriendInviteAnswer.Accept : ChannelFriendInviteAnswer.Decline)
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, result.Status);
        return result.Invite!.AnswerRequestId!.Value;
    }

    private Task RecordAsync(Guid request, ChannelFriendAnswerOutcome outcome, string? code = null)
        => _invites.RecordAsync(_organization, request, outcome, code, _time.GetUtcNow());

    private ChannelFriendInviteService Service(bool enabled = true)
        => new(
            _stores.Messages,
            _stores.Accounts,
            _friends,
            _invites,
            _audit,
            new CallerAccessGuard(_audit, _stores.Conversations),
            new ChannelFriendAnswerSettings(enabled),
            _time,
            NullLogger.Instance);

    private RequestContext Agent(MemberId member) => Context(member, _organization, Permissions.OmnichannelConversationHandle);

    private static RequestContext Context(MemberId member, OrganizationId organization, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private async Task<(OrganizationId Organization, Guid Account)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);").ConfigureAwait(false);
        Guid account = Guid.CreateVersion7();
        _ = await _stores.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo thử",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (organization, account);
    }

    private async Task SeedMemberAsync(MemberId member)
    {
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{_organization.Value}', '{member.Value}', 'Member', 1, 1);").ConfigureAwait(false);
        await _audit.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = s_start,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_start,
            }).ConfigureAwait(false);
    }

    private Task<bool> StrangerAsync()
        => this.ScalarAsync<bool>($"SELECT is_stranger FROM omni_conversation WHERE organization_id = '{_organization.Value}';");

    private Task<string> CardsAsync()
        => this.TextAsync($"SELECT string_agg(state::text, ',' ORDER BY seq) FROM omni_friend_invite WHERE organization_id = '{_organization.Value}';");

    private Task<long> CountAsync(string table)
        => this.ScalarAsync<long>($"SELECT count(*) FROM {table} WHERE organization_id = '{_organization.Value}';");

    private Task<string> TextAsync(string sql) => this.ScalarAsync<string>(sql);

    private async Task<T> ScalarAsync<T>(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed record Card(Guid Conversation, Guid Message, long Seq);
}
