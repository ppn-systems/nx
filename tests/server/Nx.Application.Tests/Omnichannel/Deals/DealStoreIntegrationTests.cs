// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Deals;

/// <summary>
/// Deals and their steps on PostgreSQL under the runtime role: how an inbound message opens one, the writes, the races,
/// merge, erasure, the step shown by a conversation row and the two organizations kept apart.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DealStoreIntegrationTests : IAsyncLifetime
{
    private const int Rounds = 8;
    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);
    private static readonly MemberId s_agent = MemberId.NewVersion7();

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresInboxStore? _query;
    private PostgresDealStore? _deals;
    private PostgresDealStageStore? _stages;
    private OrganizationId _organization;
    private OrganizationId _other;
    private Guid _account;
    private Guid _secondAccount;
    private Guid _otherAccount;
    private int _sent;

    private PostgresDealStore Deals => _deals!;

    private PostgresDealStageStore Stages => _stages!;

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
            MaxPoolSize = 50,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _query = new PostgresInboxStore(_runtimeDataSource);
        _deals = new PostgresDealStore(_runtimeDataSource);
        _stages = new PostgresDealStageStore(_runtimeDataSource);

        _organization = await this.SeedOrganizationAsync("deals").ConfigureAwait(false);
        _other = await this.SeedOrganizationAsync("deals-other").ConfigureAwait(false);
        _account = await this.SeedAccountAsync(_organization, ChannelKind.ZaloPersonal).ConfigureAwait(false);
        _secondAccount = await this.SeedAccountAsync(_organization, ChannelKind.FacebookPage).ConfigureAwait(false);
        _otherAccount = await this.SeedAccountAsync(_other, ChannelKind.ZaloPersonal).ConfigureAwait(false);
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
    public async Task ALiveFirstMessage_OpensOneDealAtTheFirstStep_AndStoresTheDefaultSteps()
    {
        ApplyInboundResult first = await this.ReceiveAsync("t-1").ConfigureAwait(true);

        DealRecord deal = Assert.IsType<DealRecord>(first.OpenedDeal);
        Assert.Null(first.DealFailure);
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);
        Assert.Equal(["Mới", "Tư vấn", "Báo giá"], stages.Select(static s => s.Name));
        Assert.Equal(stages[0].Id, deal.StageId);
        Assert.Equal((DealOutcome.Open, null, null, _account, 1L), (deal.Outcome, deal.OpenedBy, deal.Amount, deal.ChannelAccountId, deal.Version));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal_step WHERE deal_id = '{deal.Id}' AND stage_id = '{deal.StageId}' AND member_id IS NULL").ConfigureAwait(true));

        ApplyInboundResult second = await this.ReceiveAsync("t-1").ConfigureAwait(true);
        Assert.Null(second.OpenedDeal);
        Assert.Equal(1L, await this.DealCountAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task GroupOwnOldAndReplayedMessages_OpenNothing()
    {
        Assert.Null((await this.ReceiveAsync("g-1", kind: ChannelConversationKind.Group).ConfigureAwait(true)).OpenedDeal);
        Assert.Null((await this.ReceiveAsync("t-own", isSelf: true).ConfigureAwait(true)).OpenedDeal);
        Assert.Null((await this.ReceiveAsync("t-old", age: CustomerPushPolicy.MaxMessageAge + TimeSpan.FromMinutes(5)).ConfigureAwait(true)).OpenedDeal);
        Assert.Equal(0L, await this.DealCountAsync().ConfigureAwait(true));

        // The customer who is already known gets no deal from a later message.
        Assert.Null((await this.ReceiveAsync("t-old").ConfigureAwait(true)).OpenedDeal);

        ApplyInboundResult live = await this.ReceiveAsync("t-2", messageId: "same").ConfigureAwait(true);
        ApplyInboundResult replay = await this.ReceiveAsync("t-2", messageId: "same").ConfigureAwait(true);
        Assert.NotNull(live.OpenedDeal);
        Assert.False(replay.Created);
        Assert.Null(replay.OpenedDeal);
        Assert.Equal(1L, await this.DealCountAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ADealThatCannotBeOpened_IsReported_AndTheMessageIsStored()
    {
        await this.ExecAsync(
            """
            CREATE FUNCTION refuse_deal() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused' USING ERRCODE = 'P0001'; END $$;
            CREATE TRIGGER refuse_deal BEFORE INSERT ON omni_deal FOR EACH ROW EXECUTE FUNCTION refuse_deal();
            """).ConfigureAwait(true);

        ApplyInboundResult result = await this.ReceiveAsync("t-1").ConfigureAwait(true);

        Assert.True(result.Created);
        Assert.Null(result.OpenedDeal);
        Assert.Equal("P0001", result.DealFailure);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE id = '{result.MessageId}'").ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoFirstMessagesAtOnce_OfOneContactOnTwoAccounts_OpenOneDeal()
    {
        for (int round = 0; round < Rounds; round++)
        {
            // A known contact with two identities and no conversation yet: both messages create one.
            Guid contact = await this.SeedContactAsync($"z{round}", $"f{round}").ConfigureAwait(true);

            ApplyInboundResult[] results = await Task.WhenAll(
                Task.Run(() => this.ReceiveAsync($"z{round}")),
                Task.Run(() => this.ReceiveAsync($"f{round}", account: _secondAccount))).ConfigureAwait(true);

            Assert.All(results, static r => Assert.True(r.Created));
            _ = Assert.Single(results, static r => r.OpenedDeal is not null);
            Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal WHERE contact_id = '{contact}'").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task TwoAgentsOpeningAtOnce_GetOneDealAndTheOtherSeesIt()
    {
        for (int round = 0; round < Rounds; round++)
        {
            (Guid contact, Guid conversation) = await this.CustomerWithoutDealAsync($"t{round}").ConfigureAwait(true);

            DealWriteResult[] results = await Task.WhenAll(
                Task.Run(() => this.Deals.OpenAsync(_organization, contact, conversation, Guid.Empty, Actor(), s_now)),
                Task.Run(() => this.Deals.OpenAsync(_organization, contact, conversation, Guid.Empty, Actor(), s_now))).ConfigureAwait(true);

            DealWriteResult won = Assert.Single(results, static r => r.Status == DealWriteStatus.Ok);
            DealWriteResult lost = Assert.Single(results, static r => r.Status == DealWriteStatus.OpenDealExists);
            Assert.Equal(won.Deal!.Id, lost.Deal!.Id);
            Assert.Equal(s_agent.Value, won.Deal.OpenedBy);
        }
    }

    [Fact]
    public async Task Open_TakesOnlyADirectConversationOfThatContact()
    {
        (Guid contact, Guid conversation) = await this.CustomerWithoutDealAsync("t-1").ConfigureAwait(true);
        (_, Guid foreign) = await this.CustomerWithoutDealAsync("t-2").ConfigureAwait(true);
        ApplyInboundResult group = await this.ReceiveAsync("g-1", kind: ChannelConversationKind.Group).ConfigureAwait(true);
        Guid groupContact = await this.ContactOfAsync(group).ConfigureAwait(true);

        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.OpenAsync(_organization, contact, foreign, Guid.Empty, Actor(), s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.OpenAsync(_organization, groupContact, group.ConversationId, Guid.Empty, Actor(), s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.OpenAsync(_other, contact, conversation, Guid.Empty, Actor(), s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.Ok, (await this.Deals.OpenAsync(_organization, contact, conversation, Guid.Empty, Actor(), s_now).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Writes_CheckTheVersion_MoveCloseAndReopen()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);

        DealWriteResult updated = await this.Deals.UpdateAsync(_organization, deal.Id, 1, "Học IELTS", 5_000_000, s_now).ConfigureAwait(true);
        Assert.Equal((DealWriteStatus.Ok, "Học IELTS", 5_000_000L, 2L), (updated.Status, updated.Deal!.Need, updated.Deal.Amount!.Value, updated.Deal.Version));
        DealWriteResult stale = await this.Deals.UpdateAsync(_organization, deal.Id, 1, "cũ", null, s_now).ConfigureAwait(true);
        Assert.Equal((DealWriteStatus.Stale, "Học IELTS"), (stale.Status, stale.Deal!.Need));
        Assert.Equal(2L, (await this.Deals.UpdateAsync(_organization, deal.Id, 2, "Học IELTS", 5_000_000, s_now).ConfigureAwait(true)).Deal!.Version);

        DealWriteResult moved = await this.Deals.MoveAsync(_organization, deal.Id, 2, stages[1].Id, Actor(), s_now).ConfigureAwait(true);
        Assert.Equal((stages[1].Id, 3L), (moved.Deal!.StageId, moved.Deal.Version));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal_step WHERE deal_id = '{deal.Id}' AND stage_id = '{stages[1].Id}' AND member_id = '{s_agent.Value}'").ConfigureAwait(true));
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.MoveAsync(_organization, deal.Id, 3, Guid.CreateVersion7(), Actor(), s_now).ConfigureAwait(true)).Status);

        DealWriteResult closed = await this.Deals.CloseAsync(_organization, deal.Id, 3, DealOutcome.Lost, null, DealLostReason.Price, s_agent, s_now).ConfigureAwait(true);
        Assert.Equal((DealOutcome.Lost, DealLostReason.Price, 5_000_000L, s_agent.Value), (closed.Deal!.Outcome, closed.Deal.LostReason, closed.Deal.Amount!.Value, closed.Deal.ClosedBy!.Value));
        Assert.Equal(DealWriteStatus.Refused, (await this.Deals.UpdateAsync(_organization, deal.Id, 4, "x", null, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.Refused, (await this.Deals.MoveAsync(_organization, deal.Id, 4, stages[0].Id, Actor(), s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.Refused, (await this.Deals.CloseAsync(_organization, deal.Id, 4, DealOutcome.Won, 1, DealLostReason.None, s_agent, s_now).ConfigureAwait(true)).Status);

        // A new message of the customer neither reopens it nor opens another.
        Assert.Null((await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal);
        Assert.Equal(1L, await this.DealCountAsync().ConfigureAwait(true));

        DealWriteResult reopened = await this.Deals.ReopenAsync(_organization, deal.Id, 4, s_agent, s_now).ConfigureAwait(true);
        Assert.Equal((DealOutcome.Open, DealLostReason.None, stages[0].Id, 5L), (reopened.Deal!.Outcome, reopened.Deal.LostReason, reopened.Deal.StageId, reopened.Deal.Version));
        Assert.Null(reopened.Deal.ClosedAt);
        Assert.Null(reopened.Deal.ClosedBy);
    }

    [Fact]
    public async Task Reopen_IsRefusedWhileAnotherIsOpen_AndLeavesAnArchivedStep()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);
        _ = await this.Deals.MoveAsync(_organization, deal.Id, 1, stages[2].Id, Actor(), s_now).ConfigureAwait(true);
        _ = await this.Deals.CloseAsync(_organization, deal.Id, 2, DealOutcome.Won, 0, DealLostReason.None, s_agent, s_now).ConfigureAwait(true);
        Guid conversation = await this.ScalarAsync<Guid>($"SELECT id FROM omni_conversation WHERE contact_id = '{deal.ContactId}'").ConfigureAwait(true);
        DealRecord next = (await this.Deals.OpenAsync(_organization, deal.ContactId, conversation, Guid.Empty, Actor(), s_now).ConfigureAwait(true)).Deal!;

        DealWriteResult blocked = await this.Deals.ReopenAsync(_organization, deal.Id, 3, s_agent, s_now).ConfigureAwait(true);
        Assert.Equal((DealWriteStatus.OpenDealExists, next.Id), (blocked.Status, blocked.Deal!.Id));
        IReadOnlyList<DealRecord> listed = await this.Deals.ListForContactAsync(_organization, deal.ContactId).ConfigureAwait(true);
        Assert.Equal([next.Id, deal.Id], listed.Select(static d => d.Id));

        _ = await this.Deals.CloseAsync(_organization, next.Id, 1, DealOutcome.Won, 1, DealLostReason.None, s_agent, s_now).ConfigureAwait(true);
        Assert.Equal(DealStageWriteStatus.Ok, await this.Stages.SetArchivedAsync(_organization, Actor(), stages[2].Id, true, Guid.Empty, s_now, Audit(_organization)).ConfigureAwait(true));
        DealRecord reopened = (await this.Deals.ReopenAsync(_organization, deal.Id, 3, s_agent, s_now).ConfigureAwait(true)).Deal!;
        Assert.Equal(stages[0].Id, reopened.StageId);
    }

    [Fact]
    public async Task Stages_DefaultsAreStoredOnce_NamesAndLimitsAreEnforced_AndChangesAreAudited()
    {
        _ = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => this.Stages.ListAsync(_organization, true, s_now)))).ConfigureAwait(true);
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, true, s_now).ConfigureAwait(true);
        Assert.Equal(3, stages.Count);
        Assert.Equal(0L, await this.AuditCountAsync().ConfigureAwait(true));

        Assert.Equal(DealStageWriteStatus.NameConflict, (await this.UpsertAsync(Guid.Empty, "tu VAN").ConfigureAwait(true)).Status);
        Assert.Equal(DealStageWriteStatus.NotFound, (await this.UpsertAsync(Guid.CreateVersion7(), "Khác").ConfigureAwait(true)).Status);
        Assert.Equal(DealStageWriteStatus.Ok, (await this.UpsertAsync(stages[1].Id, "Tư vấn", stages[1].ColorArgb).ConfigureAwait(true)).Status);
        Assert.Equal(0L, await this.AuditCountAsync().ConfigureAwait(true));

        for (int i = stages.Count; i < DealRules.MaxActiveStages; i++)
        {
            Assert.Equal(DealStageWriteStatus.Ok, (await this.UpsertAsync(Guid.Empty, $"Bước {i}").ConfigureAwait(true)).Status);
        }

        Assert.Equal(DealStageWriteStatus.LimitReached, (await this.UpsertAsync(Guid.Empty, "Thừa").ConfigureAwait(true)).Status);
        Assert.Equal(5L, await this.AuditCountAsync().ConfigureAwait(true));

        stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);
        Guid[] reversed = [.. stages.Select(static s => s.Id).Reverse()];
        Assert.Equal(DealStageWriteStatus.Invalid, await this.Stages.ReorderAsync(_organization, Actor(), reversed[1..], s_now, Audit(_organization)).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.Ok, await this.Stages.ReorderAsync(_organization, Actor(), reversed, s_now, Audit(_organization)).ConfigureAwait(true));
        Assert.Equal(reversed, (await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true)).Select(static s => s.Id));
        Assert.Equal(6L, await this.AuditCountAsync().ConfigureAwait(true));

        Assert.Equal(DealStageWriteStatus.Ok, await this.Stages.SetArchivedAsync(_organization, Actor(), reversed[0], true, Guid.Empty, s_now, Audit(_organization)).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.Ok, (await this.UpsertAsync(Guid.Empty, "Thay").ConfigureAwait(true)).Status);
        Assert.Equal(DealStageWriteStatus.LimitReached, await this.Stages.SetArchivedAsync(_organization, Actor(), reversed[0], false, Guid.Empty, s_now, Audit(_organization)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ArchivingAStepWithOpenDeals_NeedsAnotherActiveStep_AndMovesThem()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);

        Assert.Equal(DealStageWriteStatus.MoveTargetRequired, await this.ArchiveAsync(stages[0].Id, Guid.Empty).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.Invalid, await this.ArchiveAsync(stages[0].Id, stages[0].Id).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.Invalid, await this.ArchiveAsync(stages[0].Id, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.Ok, await this.ArchiveAsync(stages[0].Id, stages[1].Id).ConfigureAwait(true));

        DealRecord moved = (await this.Deals.GetAsync(_organization, deal.Id).ConfigureAwait(true))!;
        Assert.Equal((stages[1].Id, 2L), (moved.StageId, moved.Version));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal_step WHERE deal_id = '{deal.Id}' AND stage_id = '{stages[1].Id}' AND member_id = '{s_agent.Value}'").ConfigureAwait(true));
        Assert.Equal(DealWriteStatus.Refused, (await this.Deals.MoveAsync(_organization, deal.Id, 2, stages[0].Id, Actor(), s_now).ConfigureAwait(true)).Status);

        Assert.Equal(DealStageWriteStatus.Ok, await this.ArchiveAsync(stages[2].Id, Guid.Empty).ConfigureAwait(true));
        Assert.Equal(DealStageWriteStatus.LastStage, await this.ArchiveAsync(stages[1].Id, Guid.Empty).ConfigureAwait(true));
    }

    [Fact]
    public async Task AnotherOrganization_ReachesNoDealAndNoStep()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        DealRecord theirs = (await this.ReceiveAsync("t-1", account: _otherAccount, organization: _other).ConfigureAwait(true)).OpenedDeal!;
        Guid stage = deal.StageId;

        Assert.NotEqual(stage, theirs.StageId);
        Assert.Null(await this.Deals.GetAsync(_other, deal.Id).ConfigureAwait(true));
        Assert.Empty(await this.Deals.ListForContactAsync(_other, deal.ContactId).ConfigureAwait(true));
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.UpdateAsync(_other, deal.Id, 1, "x", null, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.MoveAsync(_other, deal.Id, 1, theirs.StageId, Actor(), s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.CloseAsync(_other, deal.Id, 1, DealOutcome.Won, 1, DealLostReason.None, s_agent, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.ReopenAsync(_other, deal.Id, 1, s_agent, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(DealWriteStatus.NotFound, (await this.Deals.MoveAsync(_organization, deal.Id, 1, theirs.StageId, Actor(), s_now).ConfigureAwait(true)).Status);
        Assert.DoesNotContain(await this.Stages.ListAsync(_other, true, s_now).ConfigureAwait(true), s => s.Id == stage);
        Assert.Equal(DealStageWriteStatus.NotFound, (await this.Stages.UpsertAsync(_other, Actor(), stage, Guid.Empty, "x", 1, s_now, Audit(_other)).ConfigureAwait(true)).Status);
        Assert.Equal(DealStageWriteStatus.NotFound, await this.Stages.SetArchivedAsync(_other, Actor(), stage, true, Guid.Empty, s_now, Audit(_other)).ConfigureAwait(true));
        Assert.Equal(1L, (await this.Deals.GetAsync(_organization, deal.Id).ConfigureAwait(true))!.Version);
    }

    [Fact]
    public async Task Merge_KeepsTheSurvivorsOpenDeal_ClosesTheOtherAsMerged_AndFillsAnEmptyNeed()
    {
        DealRecord kept = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        DealRecord other = (await this.ReceiveAsync("t-2").ConfigureAwait(true)).OpenedDeal!;
        DealRecord closed = (await this.ReceiveAsync("t-3").ConfigureAwait(true)).OpenedDeal!;
        _ = await this.Deals.UpdateAsync(_organization, other.Id, 1, "Học IELTS", 1, s_now).ConfigureAwait(true);
        _ = await this.Deals.CloseAsync(_organization, closed.Id, 1, DealOutcome.Won, 7, DealLostReason.None, s_agent, s_now).ConfigureAwait(true);

        MergeContactsOutcome outcome = await _query!
            .MergeContactsAsync(_organization, s_agent, kept.ContactId, [other.ContactId, closed.ContactId], s_now)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        IReadOnlyList<DealRecord> all = await this.Deals.ListForContactAsync(_organization, kept.ContactId).ConfigureAwait(true);
        Assert.Equal(3, all.Count);
        Assert.Equal((kept.Id, "Học IELTS"), (all[0].Id, all[0].Need));
        Assert.Equal((other.Id, DealOutcome.Lost, DealLostReason.Merged, s_agent.Value), all.Where(d => d.Id == other.Id).Select(static d => (d.Id, d.Outcome, d.LostReason, d.ClosedBy!.Value)).Single());
        Assert.Equal((DealOutcome.Won, 7L), all.Where(d => d.Id == closed.Id).Select(static d => (d.Outcome, d.Amount!.Value)).Single());
        Assert.Equal(all.Select(static d => (d.Id, d.Version)).Order(), outcome.ChangedDeals!.Select(static d => (d.Id, d.Version)).Order());
    }

    [Fact]
    public async Task Merge_MovesTheOnlyOpenDeal_ToASurvivorWithout()
    {
        (Guid survivor, _) = await this.CustomerWithoutDealAsync("t-1").ConfigureAwait(true);
        DealRecord open = (await this.ReceiveAsync("t-2").ConfigureAwait(true)).OpenedDeal!;

        _ = await _query!.MergeContactsAsync(_organization, s_agent, survivor, [open.ContactId], s_now).ConfigureAwait(true);

        DealRecord moved = Assert.Single(await this.Deals.ListForContactAsync(_organization, survivor).ConfigureAwait(true));
        Assert.Equal((open.Id, DealOutcome.Open), (moved.Id, moved.Outcome));
    }

    [Fact]
    public async Task MoveAgainstArchivingItsStep_WaitsForTheArchive_AndDoesNotDeadlock()
    {
        DealRecord first = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        DealRecord second = (await this.ReceiveAsync("t-2").ConfigureAwait(true)).OpenedDeal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);

        // The archive stops at the first deal with both steps locked; the move of the second deal then starts.
        (DealStageWriteStatus archived, DealWriteResult moved) = await this.WhileADealIsHeldAsync(
            first.Id,
            () => this.ArchiveAsync(stages[0].Id, stages[1].Id),
            () => this.Deals.MoveAsync(_organization, second.Id, second.Version, stages[1].Id, Actor(), s_now)).ConfigureAwait(true);

        Assert.Equal((DealStageWriteStatus.Ok, DealWriteStatus.Stale), (archived, moved.Status));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal WHERE stage_id = '{stages[1].Id}' AND outcome = 0").ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeAgainstArchivingAStep_WaitsForTheArchive_AndDoesNotDeadlock()
    {
        DealRecord source = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        DealRecord survivor = (await this.ReceiveAsync("t-2").ConfigureAwait(true)).OpenedDeal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);

        // The merge takes the survivor's deal first and the archive the older one, the source's.
        (DealStageWriteStatus archived, MergeContactsOutcome merged) = await this.WhileADealIsHeldAsync(
            source.Id,
            () => this.ArchiveAsync(stages[0].Id, stages[1].Id),
            () => _query!.MergeContactsAsync(_organization, s_agent, survivor.ContactId, [source.ContactId], s_now)).ConfigureAwait(true);

        Assert.Equal((DealStageWriteStatus.Ok, OpStatus.Ok), (archived, merged.Status));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal WHERE contact_id = '{survivor.ContactId}' AND stage_id = '{stages[1].Id}' AND outcome = 0").ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeAgainstOpen_LeavesOneOpenDealOnTheSurvivor()
    {
        for (int round = 0; round < Rounds; round++)
        {
            DealRecord kept = (await this.ReceiveAsync($"a{round}").ConfigureAwait(true)).OpenedDeal!;
            (Guid source, Guid conversation) = await this.CustomerWithoutDealAsync($"b{round}").ConfigureAwait(true);

            Task<DealWriteResult> open = Task.Run(() => this.Deals.OpenAsync(_organization, source, conversation, Guid.Empty, Actor(), s_now));
            Task<MergeContactsOutcome> merge = Task.Run(() => _query!.MergeContactsAsync(_organization, s_agent, kept.ContactId, [source], s_now));
            await Task.WhenAll(open, merge).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, (await merge.ConfigureAwait(true)).Status);
            Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal WHERE contact_id = '{kept.ContactId}' AND outcome = 0").ConfigureAwait(true));
            Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal WHERE contact_id = '{source}'").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Erasure_BlanksEveryNeed_KeepsTheFigures_AndNothingWritesItBack()
    {
        DealRecord won = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        DealRecord merged = (await this.ReceiveAsync("t-2").ConfigureAwait(true)).OpenedDeal!;
        DealRecord bystander = (await this.ReceiveAsync("t-3").ConfigureAwait(true)).OpenedDeal!;
        _ = await this.Deals.UpdateAsync(_organization, won.Id, 1, "Cần một", 9, s_now).ConfigureAwait(true);
        _ = await this.Deals.UpdateAsync(_organization, merged.Id, 1, "Cần hai", 8, s_now).ConfigureAwait(true);
        _ = await this.Deals.UpdateAsync(_organization, bystander.Id, 1, "Cần ba", 7, s_now).ConfigureAwait(true);
        _ = await _query!.MergeContactsAsync(_organization, s_agent, won.ContactId, [merged.ContactId], s_now).ConfigureAwait(true);
        _ = await this.Deals.CloseAsync(_organization, won.Id, 2, DealOutcome.Won, 9, DealLostReason.None, s_agent, s_now).ConfigureAwait(true);

        await new PostgresDataSubjectErasureStore(_runtimeDataSource!).ScrubContactAsync(_organization, won.ContactId, s_now).ConfigureAwait(true);

        IReadOnlyList<DealRecord> after = await this.Deals.ListForContactAsync(_organization, won.ContactId).ConfigureAwait(true);
        Assert.All(after, static d => Assert.Equal(string.Empty, d.Need));
        Assert.Equal([8L, 9L], after.Select(static d => d.Amount!.Value).Order());
        DealRecord erased = after.Single(d => d.Id == won.Id);
        Assert.Equal((DealOutcome.Won, won.StageId, s_now), (erased.Outcome, erased.StageId, erased.ClosedAt!.Value));
        Assert.Equal("Cần ba", (await this.Deals.GetAsync(_organization, bystander.Id).ConfigureAwait(true))!.Need);
        Assert.Equal(DealWriteStatus.Refused, (await this.Deals.ReopenAsync(_organization, won.Id, erased.Version, s_agent, s_now).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task ErasureAgainstUpdate_NeverLeavesTheNeed()
    {
        for (int round = 0; round < Rounds; round++)
        {
            DealRecord deal = (await this.ReceiveAsync($"t{round}").ConfigureAwait(true)).OpenedDeal!;

            await Task.WhenAll(
                Task.Run(() => this.Deals.UpdateAsync(_organization, deal.Id, 1, "Cần học", 5, s_now)),
                Task.Run(() => new PostgresDataSubjectErasureStore(_runtimeDataSource!).ScrubContactAsync(_organization, deal.ContactId, s_now))).ConfigureAwait(true);

            DealRecord after = (await this.Deals.GetAsync(_organization, deal.Id).ConfigureAwait(true))!;
            Assert.Equal(string.Empty, after.Need);
            Assert.Equal(DealWriteStatus.Refused, (await this.Deals.UpdateAsync(_organization, deal.Id, after.Version, "lại", 5, s_now).ConfigureAwait(true)).Status);
        }
    }

    [Theory]
    [InlineData("erased_at = now()")]
    [InlineData("merged_into_id = id")]
    public async Task Open_OnAnErasedOrMergedContact_IsNotFound_AndWritesNoRow(string state)
    {
        (Guid contact, Guid conversation) = await this.CustomerWithoutDealAsync("t-1").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET {state} WHERE id = '{contact}'").ConfigureAwait(true);

        DealWriteResult opened = await this.Deals.OpenAsync(_organization, contact, conversation, Guid.Empty, Actor(), s_now).ConfigureAwait(true);

        Assert.Equal(DealWriteStatus.NotFound, opened.Status);
        Assert.Equal(0L, await this.DealCountAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Archiving_WithAnArchivedStepAsTarget_IsInvalid_AndMovesNothing()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);
        Assert.Equal(DealStageWriteStatus.Ok, await this.ArchiveAsync(stages[2].Id, Guid.Empty).ConfigureAwait(true));

        Assert.Equal(DealStageWriteStatus.Invalid, await this.ArchiveAsync(stages[0].Id, stages[2].Id).ConfigureAwait(true));

        DealRecord after = (await this.Deals.GetAsync(_organization, deal.Id).ConfigureAwait(true))!;
        Assert.Equal((stages[0].Id, 1L), (after.StageId, after.Version));
    }

    [Fact]
    public async Task TwoFirstUsesOfTheStepsAtOnce_BothSucceed_WithOneSetOfSteps()
    {
        for (int round = 0; round < Rounds; round++)
        {
            OrganizationId organization = await this.SeedOrganizationAsync($"first-{round}").ConfigureAwait(true);

            IReadOnlyList<DealStageRecord>[] lists = await Task.WhenAll(
                Task.Run(() => this.Stages.ListAsync(organization, false, s_now)),
                Task.Run(() => this.Stages.ListAsync(organization, false, s_now))).ConfigureAwait(true);

            Assert.All(lists, static list => Assert.Equal(3, list.Count));
            Assert.Equal(lists[0].Select(static s => s.Id), lists[1].Select(static s => s.Id));
        }
    }

    [Fact]
    public async Task OpenWhileTheFirstStepIsBeingArchived_LandsOnTheNextOne()
    {
        (Guid contact, Guid conversation) = await this.CustomerWithoutDealAsync("t-1").ConfigureAwait(true);
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);

        (DealStageWriteStatus archived, DealWriteResult opened) = await this.WhileTheArchiveIsUncommittedAsync(
            () => this.ArchiveAsync(stages[0].Id, Guid.Empty),
            () => this.Deals.OpenAsync(_organization, contact, conversation, Guid.Empty, Actor(), s_now)).ConfigureAwait(true);

        Assert.Equal((DealStageWriteStatus.Ok, DealWriteStatus.Ok), (archived, opened.Status));
        Assert.Equal(stages[1].Id, opened.Deal!.StageId);
    }

    [Fact]
    public async Task ReopenWhileItsStepIsBeingArchived_LandsOnAnActiveOne()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        DealRecord closed = (await this.Deals.CloseAsync(_organization, deal.Id, 1, DealOutcome.Won, 1, DealLostReason.None, s_agent, s_now).ConfigureAwait(true)).Deal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);

        (DealStageWriteStatus archived, DealWriteResult reopened) = await this.WhileTheArchiveIsUncommittedAsync(
            () => this.ArchiveAsync(stages[0].Id, Guid.Empty),
            () => this.Deals.ReopenAsync(_organization, closed.Id, closed.Version, s_agent, s_now)).ConfigureAwait(true);

        Assert.Equal((DealStageWriteStatus.Ok, DealWriteStatus.Ok), (archived, reopened.Status));
        Assert.Equal(stages[1].Id, reopened.Deal!.StageId);
    }

    [Fact]
    public async Task MoveToAStepThatIsBeingArchived_IsRefused()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        IReadOnlyList<DealStageRecord> stages = await this.Stages.ListAsync(_organization, false, s_now).ConfigureAwait(true);

        (DealStageWriteStatus archived, DealWriteResult moved) = await this.WhileTheArchiveIsUncommittedAsync(
            () => this.ArchiveAsync(stages[1].Id, Guid.Empty),
            () => this.Deals.MoveAsync(_organization, deal.Id, 1, stages[1].Id, Actor(), s_now)).ConfigureAwait(true);

        Assert.Equal((DealStageWriteStatus.Ok, DealWriteStatus.Refused), (archived, moved.Status));
        Assert.Equal(stages[0].Id, (await this.Deals.GetAsync(_organization, deal.Id).ConfigureAwait(true))!.StageId);
    }

    [Fact]
    public async Task AVersionHeldFromBeforeAnErasure_IsStale()
    {
        DealRecord deal = (await this.ReceiveAsync("t-1").ConfigureAwait(true)).OpenedDeal!;
        DealRecord held = (await this.Deals.UpdateAsync(_organization, deal.Id, 1, "Cần học", 5, s_now).ConfigureAwait(true)).Deal!;

        await new PostgresDataSubjectErasureStore(_runtimeDataSource!).ScrubContactAsync(_organization, deal.ContactId, s_now).ConfigureAwait(true);

        DealWriteResult written = await this.Deals.CloseAsync(_organization, deal.Id, held.Version, DealOutcome.Won, 5, DealLostReason.None, s_agent, s_now).ConfigureAwait(true);
        Assert.Equal(DealWriteStatus.Stale, written.Status);
    }

    [Fact]
    public async Task ConversationRow_ShowsTheStepOfTheOpenDeal_OfItsContactOnly()
    {
        ApplyInboundResult first = await this.ReceiveAsync("t-1").ConfigureAwait(true);
        DealRecord deal = first.OpenedDeal!;

        Assert.Equal(deal.StageId, await this.RowStageAsync(first.ConversationId).ConfigureAwait(true));
        _ = await this.Deals.CloseAsync(_organization, deal.Id, 1, DealOutcome.Won, 1, DealLostReason.None, s_agent, s_now).ConfigureAwait(true);
        Assert.Null(await this.RowStageAsync(first.ConversationId).ConfigureAwait(true));
    }

    private static AuditLogEntry Audit(OrganizationId organization)
        => AuditLogEntry.Create(organization, s_agent, AuditAction.DealStagesChanged, s_now);

    private Task<DealStageUpsertResult> UpsertAsync(Guid stageId, string name, uint color = 1)
        => this.Stages.UpsertAsync(_organization, Actor(), stageId, Guid.Empty, name, color, s_now, Audit(_organization));

    // Stops the archive just before it commits, at its audit row, with its steps locked; starts the other write and lets go.
    private async Task<(DealStageWriteStatus Archived, DealWriteResult Other)> WhileTheArchiveIsUncommittedAsync(
        Func<Task<DealStageWriteStatus>> archive,
        Func<Task<DealWriteResult>> other)
    {
        NpgsqlConnection holder = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                using (NpgsqlCommand hold = new("LOCK TABLE audit_log IN EXCLUSIVE MODE", holder, transaction))
                {
                    _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                Task<DealStageWriteStatus> first = Task.Run(archive);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(false);
                Task<DealWriteResult> second = Task.Run(other);

                // It waits for the step; one that does not wait is left to finish, and its result is judged.
                Task waiting = this.WaitForLockWaitersAsync(2);
                _ = await Task.WhenAny(second, waiting).ConfigureAwait(false);
                await transaction.CommitAsync().ConfigureAwait(false);
                await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                return (await first.ConfigureAwait(false), await second.ConfigureAwait(false));
            }
        }
    }

    // Holds the row of one deal, starts the first write and then the second, each until it waits for a lock, and lets go.
    private async Task<(TFirst First, TSecond Second)> WhileADealIsHeldAsync<TFirst, TSecond>(
        Guid dealId,
        Func<Task<TFirst>> first,
        Func<Task<TSecond>> second)
    {
        NpgsqlConnection holder = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                using (NpgsqlCommand hold = new($"SELECT 1 FROM omni_deal WHERE id = '{dealId}' FOR UPDATE", holder, transaction))
                {
                    _ = await hold.ExecuteScalarAsync().ConfigureAwait(false);
                }

                Task<TFirst> one = Task.Run(first);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(false);
                Task<TSecond> two = Task.Run(second);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(false);
                await transaction.CommitAsync().ConfigureAwait(false);
                await Task.WhenAll(one, two).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                return (await one.ConfigureAwait(false), await two.ConfigureAwait(false));
            }
        }
    }

    private async Task WaitForLockWaitersAsync(long count)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (await this.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ConfigureAwait(false) < count)
        {
            await Task.Delay(20, limit.Token).ConfigureAwait(false);
        }
    }

    private Task<DealStageWriteStatus> ArchiveAsync(Guid stageId, Guid moveTo)
        => this.Stages.SetArchivedAsync(_organization, Actor(), stageId, true, moveTo, s_now, Audit(_organization));

    private async Task<Guid?> RowStageAsync(Guid conversationId)
        => Assert.Single(await _query!.ListConversationSummariesAsync(_organization, s_agent, [conversationId]).ConfigureAwait(false)).OpenDealStageId;

    // The member with every right over pipelines.
    private static DealActor Actor() => new(s_agent.Value, ManagesAll: true, OwnsPipelines: true);

    private Task<long> DealCountAsync()
        => this.ScalarAsync<long>($"SELECT count(*) FROM omni_deal WHERE organization_id = '{_organization.Value}'");

    private Task<long> AuditCountAsync()
        => this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{_organization.Value}' AND action = {(short)AuditAction.DealStagesChanged}");

    private async Task<ApplyInboundResult> ReceiveAsync(
        string thread,
        Guid account = default,
        bool isSelf = false,
        ChannelConversationKind kind = ChannelConversationKind.Direct,
        TimeSpan age = default,
        string? messageId = null,
        OrganizationId? organization = null)
    {
        return await _stores!.InboundMessages.ApplyInboundMessageAsync(organization ?? _organization, new InboundMessageInput
        {
            ChannelAccountId = account == Guid.Empty ? _account : account,
            ProviderThreadId = thread,
            ProviderUserId = kind == ChannelConversationKind.Group ? GroupIdentityKey.For(thread) : thread,
            DisplayName = "Khách",
            ProviderMessageId = messageId ?? $"m{System.Threading.Interlocked.Increment(ref _sent)}",
            Body = "xin chào",
            SentAt = DateTimeOffset.UtcNow - age,
            IsSelf = isSelf,
            Kind = kind,
        }).ConfigureAwait(false);
    }

    // A customer whose first message was the shop's own: a direct conversation and no deal.
    private async Task<(Guid Contact, Guid Conversation)> CustomerWithoutDealAsync(string thread)
    {
        ApplyInboundResult own = await this.ReceiveAsync(thread, isSelf: true).ConfigureAwait(false);
        return (await this.ContactOfAsync(own).ConfigureAwait(false), own.ConversationId);
    }

    private async Task<Guid> ContactOfAsync(ApplyInboundResult applied)
        => (await _stores!.Conversations.GetConversationAsync(_organization, applied.ConversationId).ConfigureAwait(false))!.ContactId;

    private async Task<Guid> SeedContactAsync(string thread, string secondThread)
    {
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_contact (organization_id, id, display_name, created_at, updated_at)
            VALUES ('{_organization.Value}', '{contact}', 'Khách', now(), now());
            INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name, created_at)
            VALUES ('{_organization.Value}', '{Guid.CreateVersion7()}', '{contact}', '{_account}', '{thread}', 'Khách', now()),
                   ('{_organization.Value}', '{Guid.CreateVersion7()}', '{contact}', '{_secondAccount}', '{secondThread}', 'Khách', now());
            """).ConfigureAwait(false);
        return contact;
    }

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}', 'Organization {slug}', 1)")
            .ConfigureAwait(false);
        return organization;
    }

    private async Task<Guid> SeedAccountAsync(OrganizationId organization, ChannelKind kind)
    {
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = kind,
            DisplayName = "CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return saved.Id;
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
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
