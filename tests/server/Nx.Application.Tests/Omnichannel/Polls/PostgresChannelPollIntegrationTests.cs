// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Polls;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Polls;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Polls;

/// <summary>A provider poll as a message with its mirror row, on PostgreSQL as the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresChannelPollIntegrationTests : IAsyncLifetime
{
    private const string Thread = "81000000000000007";
    private const long PollId = 5_550_001;
    private const string Question = "Trưa nay ăn gì?";
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresChannelPollStore? _polls;
    private Tenant _tenant = null!;
    private int _sent;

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
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _polls = new PostgresChannelPollStore(_runtimeDataSource);
        _tenant = await this.SeedTenantAsync("polls").ConfigureAwait(false);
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
    public async Task CreateAndThreeVotes_AreOneMessage_OneUnreadStep_NoPush_AndOneMoveOfTheChangeCursor()
    {
        ApplyInboundResult created = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        long afterCreate = await this.ModSeqAsync(created).ConfigureAwait(true);

        for (int i = 0; i < 3; i++)
        {
            ApplyInboundResult vote = await this.ReceiveAsync(_tenant, created: false).ConfigureAwait(true);
            Assert.False(vote.Created);
            Assert.Equal(created.MessageId, vote.MessageId);
        }

        Assert.True(created.Created);
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_poll").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT last_seq FROM omni_conversation").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM notification_outbox").ConfigureAwait(true));
        Assert.Equal(afterCreate + 1, await this.ModSeqAsync(created).ConfigureAwait(true));
        ChannelPollRecord poll = await this.PollAsync(_tenant, created).ConfigureAwait(true);
        Assert.True(poll.IsOutdated);
        Assert.Empty(poll.OptionTexts);
    }

    [Fact]
    public async Task VoteBeforeTheCreate_IsOneMessageWithoutASender()
    {
        ApplyInboundResult vote = await this.ReceiveAsync(_tenant, created: false).ConfigureAwait(true);
        ApplyInboundResult create = await this.ReceiveAsync(_tenant, created: true, sender: "member-1").ConfigureAwait(true);

        Assert.True(vote.Created);
        Assert.False(create.Created);
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>(
            "SELECT count(*) FROM omni_message WHERE direction = 1 AND sender_provider_user_id IS NOT DISTINCT FROM NULLIF(sender_provider_user_id, '') AND COALESCE(sender_display_name, '') = ''").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT last_seq FROM omni_conversation").ConfigureAwait(true));
    }

    [Fact]
    public async Task ReplayOfTheCreate_MarksNothingOutdated()
    {
        ApplyInboundResult created = await this.ReceiveAsync(_tenant, created: true, messageId: "create").ConfigureAwait(true);
        long before = await this.ModSeqAsync(created).ConfigureAwait(true);

        ApplyInboundResult replay = await this.ReceiveAsync(_tenant, created: true, messageId: "create").ConfigureAwait(true);

        Assert.False(replay.Created);
        Assert.False((await this.PollAsync(_tenant, created).ConfigureAwait(true)).IsOutdated);
        Assert.Equal(before, await this.ModSeqAsync(created).ConfigureAwait(true));
    }

    [Fact]
    public async Task SamePollId_InTwoConversationsAndTwoOrganizations_StaysApart()
    {
        Tenant other = await this.SeedTenantAsync("polls-other").ConfigureAwait(true);

        ApplyInboundResult first = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        ApplyInboundResult second = await this.ReceiveAsync(_tenant, created: true, thread: "81000000000000008").ConfigureAwait(true);
        ApplyInboundResult third = await this.ReceiveAsync(other, created: true).ConfigureAwait(true);

        Assert.True(first.Created && second.Created && third.Created);
        Assert.True(await this.ApplyAsync(_tenant, first, s_now.AddHours(1), "Phở").ConfigureAwait(true));
        Assert.Equal(["Phở"], (await this.PollAsync(_tenant, first).ConfigureAwait(true)).OptionTexts);
        Assert.Empty((await this.PollAsync(_tenant, second).ConfigureAwait(true)).OptionTexts);
        Assert.Empty((await this.PollAsync(other, third).ConfigureAwait(true)).OptionTexts);
        Assert.False(await _polls!.ApplySnapshotAsync(other.Organization, first.ConversationId, first.Seq, Snapshot(s_now.AddHours(2), "Cơm"), CancellationToken.None).ConfigureAwait(true));
        Assert.Null(await _stores!.Messages.GetMessageAsync(other.Organization, first.MessageId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Snapshot_ReplacesAnOlderRead_Only_AndAVoteDuringTheReadLeavesThePollOutdated()
    {
        ApplyInboundResult created = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        long before = await this.ModSeqAsync(created).ConfigureAwait(true);
        DateTimeOffset readStarted = s_now.AddHours(1);
        _ = await this.ReceiveAsync(_tenant, created: false, sentAt: readStarted.AddSeconds(5)).ConfigureAwait(true);
        long afterVote = await this.ModSeqAsync(created).ConfigureAwait(true);

        Assert.True(await this.ApplyAsync(_tenant, created, readStarted, "Phở", "Bún").ConfigureAwait(true));
        ChannelPollRecord stored = await this.PollAsync(_tenant, created).ConfigureAwait(true);

        Assert.True(afterVote > before);
        Assert.True(stored.IsOutdated);
        Assert.Equal(["Phở", "Bún"], stored.OptionTexts);
        Assert.Equal([1, 2], stored.OptionCounts);
        Assert.Equal([true, false], stored.OptionChosen);
        Assert.Equal(1, stored.Version);
        Assert.Equal(readStarted, stored.RefreshedAt);
        Assert.True(await this.ModSeqAsync(created).ConfigureAwait(true) > afterVote);
        Assert.False(await this.ApplyAsync(_tenant, created, readStarted.AddMinutes(-1), "Cũ").ConfigureAwait(true));
        Assert.True(await this.ApplyAsync(_tenant, created, readStarted.AddMinutes(1), "Phở").ConfigureAwait(true));
        ChannelPollRecord newer = await this.PollAsync(_tenant, created).ConfigureAwait(true);
        Assert.False(newer.IsOutdated);
        Assert.Equal(2, newer.Version);
    }

    [Fact]
    public async Task RecalledPoll_TakesNoRead_AndAVoteBringsNoNewCard()
    {
        ApplyInboundResult created = await this.ReceiveAsync(_tenant, created: true, messageId: "create").ConfigureAwait(true);
        Assert.True(await _stores!.MessageStates.MarkRecalledByProviderIdAsync(
            _tenant.Organization, _tenant.Account, Thread, "create", s_now.AddHours(1)).ConfigureAwait(true));

        ApplyInboundResult vote = await this.ReceiveAsync(_tenant, created: false).ConfigureAwait(true);

        Assert.False(vote.Created);
        Assert.False(await this.ApplyAsync(_tenant, created, s_now.AddHours(2), "Phở").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message").ConfigureAwait(true));
        Assert.Empty((await this.PollAsync(_tenant, created).ConfigureAwait(true)).OptionTexts);
    }

    [Fact]
    public async Task ErasedContact_LosesTheOptions_AndAVoteBringsNoNewCard()
    {
        ApplyInboundResult created = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        Assert.True(await this.ApplyAsync(_tenant, created, s_now.AddHours(1), "Phở").ConfigureAwait(true));
        Guid contact = await this.ScalarAsync<Guid>("SELECT contact_id FROM omni_conversation").ConfigureAwait(true);
        PostgresDataSubjectErasureStore erasure = new(_runtimeDataSource!);

        Assert.Equal(1, await erasure.BlankInboundMessagesBatchAsync(_tenant.Organization, contact, s_now.AddHours(2), 100).ConfigureAwait(true));
        ApplyInboundResult vote = await this.ReceiveAsync(_tenant, created: false).ConfigureAwait(true);

        Assert.False(vote.Created);
        Assert.False(await this.ApplyAsync(_tenant, created, s_now.AddHours(3), "Phở").ConfigureAwait(true));
        ChannelPollRecord poll = await this.PollAsync(_tenant, created).ConfigureAwait(true);
        Assert.Empty(poll.OptionTexts);
        Assert.Empty(poll.OptionCounts);
        Assert.Empty(poll.OptionChosen);
        Assert.Equal(PollId, poll.ProviderPollId);
    }

    [Fact]
    public async Task GroupSenderExport_HoldsTheOptionsOfTheirPolls()
    {
        ApplyInboundResult created = await this.ReceiveAsync(_tenant, created: true, sender: "member-1").ConfigureAwait(true);
        Assert.True(await this.ApplyAsync(_tenant, created, s_now.AddHours(1), "Phở", "Bún").ConfigureAwait(true));
        PostgresDataSubjectExportReader exports = new(_runtimeDataSource!);

        IReadOnlyList<DataSubjectExportGroupMessage> messages = await exports
            .ListGroupSenderMessagesAsync(_tenant.Organization, _tenant.Account, "member-1", DateTimeOffset.MinValue, Guid.Empty, 10).ConfigureAwait(true);

        DataSubjectExportGroupMessage message = Assert.Single(messages);
        Assert.Equal(Question, message.Body);
        Assert.Equal(["Phở", "Bún"], message.PollOptions);
    }

    [Fact]
    public async Task TwoAgentsAtOnceOnOnePoll_WriteOneActAndOneCommand()
    {
        ApplyInboundResult poll = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        MemberId first = await this.SeedMemberAsync().ConfigureAwait(true);
        MemberId second = await this.SeedMemberAsync().ConfigureAwait(true);

        ChannelPollReservation[] results = await Task.WhenAll(this.ReserveAsync(first, poll), this.ReserveAsync(second, poll)).ConfigureAwait(true);

        Assert.Equal(
            [ChannelPollReservationOutcome.Reserved, ChannelPollReservationOutcome.Busy],
            results.Select(static r => r.Outcome).Order());
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_poll_action").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_connector_command WHERE kind = 52").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = 96").ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoPollsAtOnceAtTheLastPlaceOfAMinute_GetOnePlace()
    {
        MemberId member = await this.SeedMemberAsync().ConfigureAwait(true);
        List<ApplyInboundResult> polls = [];
        for (int i = 0; i < ChannelPollActionPolicy.VotesPerMinute + 1; i++)
        {
            polls.Add(await this.ReceiveAsync(_tenant, created: true, thread: $"8100000000000001{i}").ConfigureAwait(true));
        }

        for (int i = 0; i < ChannelPollActionPolicy.VotesPerMinute - 1; i++)
        {
            ChannelPollReservation earlier = await this.ReserveAsync(member, polls[i], s_now.AddSeconds(i * 4)).ConfigureAwait(true);
            Assert.Equal(ChannelPollReservationOutcome.Reserved, earlier.Outcome);
        }

        DateTimeOffset now = s_now.AddSeconds(40);
        ChannelPollReservation[] results = await Task
            .WhenAll(this.ReserveAsync(member, polls[^2], now), this.ReserveAsync(member, polls[^1], now))
            .ConfigureAwait(true);

        _ = Assert.Single(results, static r => r.Outcome == ChannelPollReservationOutcome.Reserved);
        _ = Assert.Single(results, static r => r.Outcome == ChannelPollReservationOutcome.Limited);
    }

    [Fact]
    public async Task ARepeatedRequest_WritesNothing_AndIsSeenByItsMemberAndOrganizationOnly()
    {
        ApplyInboundResult poll = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        MemberId member = await this.SeedMemberAsync().ConfigureAwait(true);
        Guid request = Guid.CreateVersion7();
        Tenant other = await this.SeedTenantAsync("polls-acts").ConfigureAwait(true);

        ChannelPollReservation first = await this.ReserveAsync(member, poll, request: request).ConfigureAwait(true);
        ChannelPollReservation again = await this.ReserveAsync(member, poll, request: request).ConfigureAwait(true);

        Assert.Equal(ChannelPollReservationOutcome.Reserved, first.Outcome);
        Assert.Equal(ChannelPollReservationOutcome.Duplicate, again.Outcome);
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_connector_command").ConfigureAwait(true));
        PostgresChannelPollActionStore actions = new(_runtimeDataSource!);
        Assert.NotNull(await actions.GetByClientRequestAsync(_tenant.Organization, member, request).ConfigureAwait(true));
        Assert.Null(await actions.GetByClientRequestAsync(_tenant.Organization, MemberId.NewVersion7(), request).ConfigureAwait(true));
        Assert.Null(await actions.GetByClientRequestAsync(other.Organization, member, request).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheStartOfAnAct_AndTheSweep_NeverBothWin()
    {
        ApplyInboundResult poll = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        MemberId member = await this.SeedMemberAsync().ConfigureAwait(true);
        PostgresChannelPollActionStore actions = new(_runtimeDataSource!);
        Guid request = Guid.CreateVersion7();
        _ = await this.ReserveAsync(member, poll, request: request).ConfigureAwait(true);
        ChannelPollActionRecord row = (await actions.GetByClientRequestAsync(_tenant.Organization, member, request).ConfigureAwait(true))!;

        Task<bool> start = actions.MarkStartedAsync(_tenant.Organization, row.Id, s_now.AddSeconds(100));
        Task<int> sweep = actions.ExpireAsync(_tenant.Organization, null, s_now.AddMinutes(1), s_now.AddMinutes(3));
        bool started = await start.ConfigureAwait(true);
        Assert.Equal(1, await sweep.ConfigureAwait(true));

        ChannelPollActionRecord after = (await actions.GetAsync(_tenant.Organization, row.Id).ConfigureAwait(true))!;
        Assert.Equal(started ? ChannelPollActionStatus.Unknown : ChannelPollActionStatus.Expired, after.Status);
        Assert.False(await actions.MarkStartedAsync(_tenant.Organization, row.Id, s_now.AddMinutes(4)).ConfigureAwait(true));
        Assert.Equal(
            (short)ConnectorCommandState.Expired,
            await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE id = '{row.Id}'").ConfigureAwait(true));
        Assert.Equal(
            after.Status == ChannelPollActionStatus.Unknown,
            await actions.HasUnknownActAsync(_tenant.Organization, poll.ConversationId, poll.Seq, s_now).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACreate_AndTheMessageOfItsPollInEitherOrder_AreOneCardWithItsCreator(bool messageFirst)
    {
        ApplyInboundResult other = await this.ReceiveAsync(_tenant, created: true, thread: "81000000000000019").ConfigureAwait(true);
        await this.ExecAsync($"DELETE FROM omni_poll WHERE conversation_id = '{other.ConversationId}'").ConfigureAwait(true);
        await this.ExecAsync($"DELETE FROM omni_message WHERE conversation_id = '{other.ConversationId}'").ConfigureAwait(true);
        MemberId member = await this.SeedMemberAsync().ConfigureAwait(true);
        PostgresChannelPollActionStore actions = new(_runtimeDataSource!);
        Guid request = Guid.CreateVersion7();
        ChannelPollReservation reserved = await this.ReserveCreateAsync(member, other.ConversationId, request).ConfigureAwait(true);
        Assert.Equal(ChannelPollReservationOutcome.Reserved, reserved.Outcome);
        ChannelPollActionRecord row = (await actions.GetByClientRequestAsync(_tenant.Organization, member, request).ConfigureAwait(true))!;

        ApplyInboundResult message = default!;
        if (messageFirst)
        {
            message = await this.ReceiveAsync(_tenant, created: true, thread: "81000000000000019").ConfigureAwait(true);
        }

        Assert.True(await actions.FinishAsync(_tenant.Organization, row.Id, ChannelPollActionStatus.Done, PollId, s_now).ConfigureAwait(true));
        if (!messageFirst)
        {
            message = await this.ReceiveAsync(_tenant, created: true, thread: "81000000000000019").ConfigureAwait(true);
        }

        Assert.Equal(member.Value, (await this.PollAsync(_tenant, message).ConfigureAwait(true)).CreatedByMemberId);
    }

    [Fact]
    public async Task TheSweep_OverwritesTheQuestionAndOptionsOfACreateTheConnectorNeverRan()
    {
        ApplyInboundResult poll = await this.ReceiveAsync(_tenant, created: true).ConfigureAwait(true);
        MemberId member = await this.SeedMemberAsync().ConfigureAwait(true);
        _ = await this.ReserveCreateAsync(member, poll.ConversationId, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(1, await new PostgresChannelPollActionStore(_runtimeDataSource!)
            .ExpireAsync(_tenant.Organization, null, s_now.AddMinutes(1), s_now.AddMinutes(3))
            .ConfigureAwait(true));

        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_connector_command WHERE result::text LIKE '%SECRET%'").ConfigureAwait(true));
    }

    private Task<ChannelPollReservation> ReserveCreateAsync(MemberId member, Guid conversation, Guid request)
    {
        Guid id = Guid.CreateVersion7();
        return new PostgresChannelPollActionStore(_runtimeDataSource!).ReserveAsync(
            new ChannelPollActionRecord
            {
                OrganizationId = _tenant.Organization,
                Id = id,
                ChannelAccountId = _tenant.Account,
                ConversationId = conversation,
                ClientRequestId = request,
                Kind = ChannelPollActionKind.Create,
                RequestedByMemberId = member,
                CreatedAt = s_now,
            },
            new ConnectorCommandRecord
            {
                OrganizationId = _tenant.Organization,
                Id = id,
                ChannelKind = ChannelKind.ZaloPersonal,
                ChannelAccountId = _tenant.Account,
                Kind = ConnectorCommandKind.CreateConversationPoll,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = member,
                PayloadJson = """{"question":"SECRET"}""",
                ExpiresAt = s_now + ChannelPollActionPolicy.CommandLifetime,
            },
            AuditLogEntry.Create(_tenant.Organization, member, AuditAction.ChannelPollCreated, s_now),
            expectedVersion: null);
    }

    private async Task<MemberId> SeedMemberAsync()
    {
        MemberId member = MemberId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{_tenant.Organization.Value}', '{member.Value}', 'Member', 1, 1)")
            .ConfigureAwait(false);
        return member;
    }

    // One vote on the poll of a message, as the service reserves it.
    private Task<ChannelPollReservation> ReserveAsync(MemberId member, ApplyInboundResult poll, DateTimeOffset? at = null, Guid? request = null)
    {
        Guid id = Guid.CreateVersion7();
        DateTimeOffset now = at ?? s_now;
        return new PostgresChannelPollActionStore(_runtimeDataSource!).ReserveAsync(
            new ChannelPollActionRecord
            {
                OrganizationId = _tenant.Organization,
                Id = id,
                ChannelAccountId = _tenant.Account,
                ConversationId = poll.ConversationId,
                PollSeq = poll.Seq,
                ClientRequestId = request ?? Guid.CreateVersion7(),
                Kind = ChannelPollActionKind.Vote,
                RequestedByMemberId = member,
                CreatedAt = now,
            },
            new ConnectorCommandRecord
            {
                OrganizationId = _tenant.Organization,
                Id = id,
                ChannelKind = ChannelKind.ZaloPersonal,
                ChannelAccountId = _tenant.Account,
                Kind = ConnectorCommandKind.VoteConversationPoll,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = member,
                PayloadJson = "{}",
                ExpiresAt = now + ChannelPollActionPolicy.CommandLifetime,
            },
            AuditLogEntry.Create(_tenant.Organization, member, AuditAction.ChannelPollVoted, now),
            expectedVersion: null);
    }

    private static ChannelPollSnapshot Snapshot(DateTimeOffset readStartedAt, params string[] options)
        => new()
        {
            ProviderPollId = PollId,
            OptionIds = [.. options.Select(static (_, i) => (long)(i + 1))],
            OptionTexts = options,
            OptionCounts = [.. options.Select(static (_, i) => i + 1)],
            OptionChosen = [.. options.Select(static (_, i) => i == 0)],
            ReadStartedAt = readStartedAt,
        };

    private Task<bool> ApplyAsync(Tenant tenant, ApplyInboundResult message, DateTimeOffset readStartedAt, params string[] options)
        => _polls!.ApplySnapshotAsync(tenant.Organization, message.ConversationId, message.Seq, Snapshot(readStartedAt, options), CancellationToken.None);

    private async Task<ChannelPollRecord> PollAsync(Tenant tenant, ApplyInboundResult message)
        => (await _stores!.Messages.GetMessageAsync(tenant.Organization, message.MessageId).ConfigureAwait(false))!.Poll!;

    private Task<ApplyInboundResult> ReceiveAsync(
        Tenant tenant,
        bool created,
        string sender = "",
        string thread = Thread,
        string? messageId = null,
        DateTimeOffset? sentAt = null)
    {
        int n = ++_sent;
        return _stores!.InboundMessages.ApplyInboundMessageAsync(tenant.Organization, new InboundMessageInput
        {
            ChannelAccountId = tenant.Account,
            ProviderThreadId = thread,
            ProviderUserId = GroupIdentityKey.For(thread),
            DisplayName = "Nhóm thử",
            ProviderMessageId = messageId ?? $"m{n}",
            Body = Question,
            SentAt = sentAt ?? s_now.AddMinutes(n),
            Kind = ChannelConversationKind.Group,
            SenderProviderUserId = sender,
            Poll = new InboundPoll(PollId, created),
        });
    }

    private async Task<Tenant> SeedTenantAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}', 'Organization {slug}', 1)")
            .ConfigureAwait(false);
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return new Tenant(organization, saved.Id);
    }

    private Task<long> ModSeqAsync(ApplyInboundResult message)
        => this.ScalarAsync<long>(
            $"SELECT mod_seq FROM omni_message_change WHERE conversation_id = '{message.ConversationId}' AND seq = {message.Seq}");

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
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private sealed record Tenant(OrganizationId Organization, Guid Account);
}
