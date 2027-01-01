// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.FollowUps;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.FollowUps;

/// <summary>
/// Follow-ups on PostgreSQL: the one-open rule, the organization scope of every statement, firing, and what a finish, a new
/// one, a merge and an erasure do against it. The stores run as <c>nx_runtime</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresFollowUpStoreIntegrationTests : IAsyncLifetime
{
    private const string Disabled = "3";
    private const string ReadPermission = "omnichannel.conversation.read";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.Zero));

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresOmnichannelTestStores? _seed;
    private PostgresInboundMessageStore? _inbound;
    private PostgresInboxStore? _query;
    private PostgresDataSubjectErasureStore? _erasure;
    private PostgresFollowUpStore? _store;

    private DateTimeOffset Now => _time.GetUtcNow();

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
        _query = new PostgresInboxStore(_runtime);
        _erasure = new PostgresDataSubjectErasureStore(_runtime);
        _store = new PostgresFollowUpStore(_runtime);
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
    public async Task Set_ReplacesTheOpenOne_AndKeepsItAsCancelled()
    {
        Organization tenant = await this.SeedOrganizationAsync("replace").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);

        FollowUpWrite first = await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1), "một").ConfigureAwait(true);
        FollowUpWrite second = await this.SetAsync(tenant, conversation, member, this.Now.AddHours(2), "hai").ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, OpStatus.Ok), (first.Status, second.Status));
        FollowUpList list = await _store!.ListAsync(tenant.Id, second.ContactId, 20).ConfigureAwait(true);
        Assert.Equal(second.Open!.Id, list.Open!.Id);
        Assert.Equal(("hai", FollowUpKind.Call, member, conversation, 1), (list.Open.Note, list.Open.Kind, list.Open.MemberId, list.Open.ConversationId, list.Open.Version));
        Assert.Equal(this.Now.AddHours(2), list.Open.DueAt);
        Assert.Empty(list.Finished);
        Assert.Equal(1L, await this.CountAsync($"SELECT count(*) FROM omni_follow_up WHERE id = '{first.Open!.Id}' AND cancelled_at IS NOT NULL AND version = 2").ConfigureAwait(true));
    }

    [Fact]
    public async Task Finish_WithANextOne_IsOneTransaction_AndListsAtMostTheAskedNumber_LatestFirst()
    {
        Organization tenant = await this.SeedOrganizationAsync("finish").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid colleague = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);
        FollowUpRecord first = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1)).ConfigureAwait(true)).Open!;

        // A next one the database refuses takes the finish back with it.
        _ = await Assert.ThrowsAsync<PostgresException>(() => _store!.FinishAsync(
            tenant.Id, first.Id, first.Version, new MemberId(colleague), new FollowUpInput(FollowUpKind.Meet, new string('a', 201), this.Now.AddDays(1), member), this.Now)).ConfigureAwait(true);
        Assert.Equal(first.Id, (await _store!.ListAsync(tenant.Id, first.ContactId, 20).ConfigureAwait(true)).Open!.Id);

        FollowUpWrite finished = await _store.FinishAsync(
            tenant.Id, first.Id, first.Version, new MemberId(colleague), new FollowUpInput(FollowUpKind.Meet, "tiếp", this.Now.AddDays(1), member), this.Now).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(1));
        FollowUpWrite again = await _store.FinishAsync(tenant.Id, finished.Open!.Id, 1, new MemberId(member), null, this.Now).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, "tiếp", conversation, colleague), (finished.Status, finished.Open.Note, finished.Open.ConversationId, finished.Open.CreatedByMemberId));
        Assert.Equal((OpStatus.Ok, default(FollowUpRecord)), (again.Status, again.Open));
        FollowUpList list = await _store.ListAsync(tenant.Id, first.ContactId, 20).ConfigureAwait(true);
        Assert.Null(list.Open);
        Assert.Equal([finished.Open.Id, first.Id], list.Finished.Select(static f => f.Id));
        Assert.Equal((this.Now.AddMinutes(-1), colleague, 2), (list.Finished[1].DoneAt, list.Finished[1].DoneByMemberId, list.Finished[1].Version));
        _ = Assert.Single((await _store.ListAsync(tenant.Id, first.ContactId, 1).ConfigureAwait(true)).Finished);
    }

    [Fact]
    public async Task FinishAndCancel_AtAnotherVersion_OrOfAClosedOne_AreStale_AndWriteNothing()
    {
        Organization tenant = await this.SeedOrganizationAsync("stale").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1)).ConfigureAwait(true)).Open!;
        FollowUpInput following = new(FollowUpKind.Message, "tiếp", this.Now.AddDays(1), member);

        FollowUpWrite wrongFinish = await _store!.FinishAsync(tenant.Id, open.Id, 2, new MemberId(member), following, this.Now).ConfigureAwait(true);
        FollowUpWrite wrongCancel = await _store.CancelAsync(tenant.Id, open.Id, 2, this.Now).ConfigureAwait(true);

        Assert.Equal((OpStatus.Stale, open.Id), (wrongFinish.Status, wrongFinish.Open!.Id));
        Assert.Equal((OpStatus.Stale, open.Id), (wrongCancel.Status, wrongCancel.Open!.Id));
        Assert.Equal(1L, await this.CountAsync("SELECT count(*) FROM omni_follow_up").ConfigureAwait(true));

        FollowUpWrite cancelled = await _store.CancelAsync(tenant.Id, open.Id, 1, this.Now).ConfigureAwait(true);
        FollowUpWrite closedFinish = await _store.FinishAsync(tenant.Id, open.Id, 2, new MemberId(member), following, this.Now).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, default(FollowUpRecord)), (cancelled.Status, cancelled.Open));
        Assert.Equal(OpStatus.Stale, closedFinish.Status);
        Assert.Equal(1L, await this.CountAsync("SELECT count(*) FROM omni_follow_up WHERE done_at IS NULL AND cancelled_at IS NOT NULL").ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync("SELECT count(*) FROM omni_follow_up").ConfigureAwait(true));
    }

    [Fact]
    public async Task Set_InAGroupConversation_OrForAnErasedContact_IsRefused()
    {
        Organization tenant = await this.SeedOrganizationAsync("refused").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid group = await this.SeedConversationAsync(tenant, "g", ChannelConversationKind.Group).ConfigureAwait(true);
        Guid gone = await this.SeedConversationAsync(tenant, "gone").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET erased_at = now() WHERE id = (SELECT contact_id FROM omni_conversation WHERE id = '{gone}')").ConfigureAwait(true);

        FollowUpWrite inGroup = await this.SetAsync(tenant, group, member, this.Now.AddHours(1)).ConfigureAwait(true);
        FollowUpWrite erased = await this.SetAsync(tenant, gone, member, this.Now.AddHours(1)).ConfigureAwait(true);
        FollowUpWrite unknown = await this.SetAsync(tenant, Guid.CreateVersion7(), member, this.Now.AddHours(1)).ConfigureAwait(true);

        Assert.Equal((OpStatus.Invalid, OpStatus.NotFound, OpStatus.NotFound), (inGroup.Status, erased.Status, unknown.Status));
        Assert.Equal(0L, await this.CountAsync("SELECT count(*) FROM omni_follow_up").ConfigureAwait(true));
    }

    [Fact]
    public async Task EveryStatement_StaysInsideItsOrganization()
    {
        Organization tenant = await this.SeedOrganizationAsync("mine").ConfigureAwait(true);
        Organization other = await this.SeedOrganizationAsync("theirs").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid intruder = await this.SeedMemberAsync(other).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1)).ConfigureAwait(true)).Open!;
        _time.Advance(TimeSpan.FromHours(2));

        // As the superuser, which row-level security does not bind: each statement must filter by itself.
        PostgresFollowUpStore unbound = new(_admin!);
        Assert.Null((await unbound.ListAsync(other.Id, open.ContactId, 20).ConfigureAwait(true)).Open);
        Assert.Null(await unbound.GetAsync(other.Id, open.Id).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await unbound.SetAsync(other.Id, conversation, new FollowUpInput(FollowUpKind.Call, "x", this.Now, intruder), new MemberId(intruder), this.Now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await unbound.FinishAsync(other.Id, open.Id, 1, new MemberId(intruder), null, this.Now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await unbound.CancelAsync(other.Id, open.Id, 1, this.Now).ConfigureAwait(true)).Status);
        Assert.Empty(await unbound.ListDueAsync(other.Id, this.Now, null, 10).ConfigureAwait(true));
        Assert.Null(await unbound.FireAsync(other.Id, open.Id, this.Now).ConfigureAwait(true));

        Assert.Equal(1L, await this.CountAsync("SELECT count(*) FROM omni_follow_up WHERE version = 1 AND fired_at IS NULL AND cancelled_at IS NULL AND done_at IS NULL").ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync("SELECT count(*) FROM omni_follow_up").ConfigureAwait(true));
        Assert.Equal(open.Id, Assert.Single(await unbound.ListDueAsync(tenant.Id, this.Now, null, 10).ConfigureAwait(true)).Id);
    }

    [Fact]
    public async Task ListDue_GivesTheOpenUnfiredOnes_OldestFirst_PageByPage()
    {
        Organization tenant = await this.SeedOrganizationAsync("due").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        List<Guid> ids = [];
        foreach ((string thread, int minutes) in new[] { ("c", 30), ("a", 10), ("b", 20), ("late", 600), ("done", 5) })
        {
            Guid conversation = await this.SeedConversationAsync(tenant, thread).ConfigureAwait(true);
            ids.Add((await this.SetAsync(tenant, conversation, member, this.Now.AddMinutes(minutes)).ConfigureAwait(true)).Open!.Id);
        }

        _ = await _store!.FinishAsync(tenant.Id, ids[4], 1, new MemberId(member), null, this.Now).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(1));

        IReadOnlyList<DueFollowUp> first = await _store.ListDueAsync(tenant.Id, this.Now, null, 2).ConfigureAwait(true);
        IReadOnlyList<DueFollowUp> second = await _store.ListDueAsync(tenant.Id, this.Now, first[^1], 2).ConfigureAwait(true);

        Assert.Equal([ids[1], ids[2]], first.Select(static d => d.Id));
        Assert.Equal([ids[0]], second.Select(static d => d.Id));
    }

    [Fact]
    public async Task Fire_QueuesOnePushOfIdsAndReason_ForItsMemberOnly_AndOnlyOnce()
    {
        Organization tenant = await this.SeedOrganizationAsync("fire").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid assignee = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t", assignee).ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1)).ConfigureAwait(true)).Open!;

        // A mute does not hold a follow-up back.
        await this.ExecAsync($"INSERT INTO omni_conversation_marker (organization_id, conversation_id, muted_until) VALUES ('{tenant.Id.Value}', '{conversation}', '{this.Now.AddDays(1):O}')").ConfigureAwait(true);

        Assert.Null(await _store!.FireAsync(tenant.Id, open.Id, this.Now).ConfigureAwait(true));
        Assert.Empty(await this.PushRowsAsync(tenant).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromDays(3));
        FollowUpRecord? fired = await _store.FireAsync(tenant.Id, open.Id, this.Now).ConfigureAwait(true);
        FollowUpRecord? again = await _store.FireAsync(tenant.Id, open.Id, this.Now).ConfigureAwait(true);

        Assert.Equal(open.Id, fired!.Id);
        Assert.Null(again);
        Assert.Equal([(member, conversation, NotificationReason.FollowUpDue)], await this.PushRowsAsync(tenant).ConfigureAwait(true));
        Assert.Equal(open.Id, (await _store.ListAsync(tenant.Id, open.ContactId, 20).ConfigureAwait(true)).Open!.Id);
        Assert.Empty(await _store.ListDueAsync(tenant.Id, this.Now, null, 10).ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("SELECT count(*) FROM omni_message WHERE body <> 'xin chào'").ConfigureAwait(true));
        Assert.Equal(0L, await this.CountAsync("SELECT count(*) FROM omni_outbound_job").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("noPermission")]
    [InlineData("notVisible")]
    public async Task Fire_ForAMemberWhoMayNotBeTold_QueuesNothing_AndLeavesItOpen(string what)
    {
        Organization tenant = await this.SeedOrganizationAsync("quiet").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid other = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t", other).ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1)).ConfigureAwait(true)).Open!;
        await this.ExecAsync(what switch
        {
            "disabled" => $"UPDATE member SET status = {Disabled} WHERE id = '{member}'",
            "noPermission" => $"DELETE FROM member_role WHERE member_id = '{member}'",
            _ => $"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{tenant.Id.Value}', '{tenant.Account}', 2)",
        }).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(2));

        Assert.Null(await _store!.FireAsync(tenant.Id, open.Id, this.Now).ConfigureAwait(true));

        Assert.Empty(await this.PushRowsAsync(tenant).ConfigureAwait(true));
        Assert.Equal(open.Id, (await _store.ListAsync(tenant.Id, open.ContactId, 20).ConfigureAwait(true)).Open!.Id);
        Assert.Empty(await _store.ListDueAsync(tenant.Id, this.Now, null, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task Fire_ForAMemberWithoutADevice_TellsThem_AndQueuesNoPush()
    {
        Organization tenant = await this.SeedOrganizationAsync("nodevice").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now).ConfigureAwait(true)).Open!;
        await this.ExecAsync($"DELETE FROM push_device WHERE member_id = '{member}'").ConfigureAwait(true);

        Assert.Equal(open.Id, (await _store!.FireAsync(tenant.Id, open.Id, this.Now).ConfigureAwait(true))!.Id);
        Assert.Empty(await this.PushRowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task Fire_InTwoPassesAtTheSameTime_FiresOnce()
    {
        (Organization tenant, Guid member, Guid conversation, FollowUpRecord open) = await this.SeedDueAsync("twice").ConfigureAwait(true);

        FollowUpRecord?[] results = await this.RaceAsync(
            conversation,
            () => _store!.FireAsync(tenant.Id, open.Id, this.Now),
            () => _store!.FireAsync(tenant.Id, open.Id, this.Now)).ConfigureAwait(true);

        _ = Assert.Single(results, static r => r is not null);
        Assert.Equal([(member, conversation, NotificationReason.FollowUpDue)], await this.PushRowsAsync(tenant).ConfigureAwait(true));
    }

    [Theory]
    [InlineData("finish")]
    [InlineData("replace")]
    [InlineData("merge")]
    [InlineData("erasure")]
    public async Task Fire_ThatWaitsBehindAWriteWhichClosesIt_QueuesNothing(string what)
    {
        (Organization tenant, Guid member, Guid conversation, FollowUpRecord open) = await this.SeedDueAsync(what).ConfigureAwait(true);
        Guid target = Guid.Empty;
        if (what == "merge")
        {
            // The survivor has an open one that is due earlier, so the merge cancels the one that is about to fire.
            Guid survivorConversation = await this.SeedConversationAsync(tenant, "survivor").ConfigureAwait(true);
            target = (await this.SetAsync(tenant, survivorConversation, member, this.Now.AddHours(-1)).ConfigureAwait(true)).ContactId;
        }

        async Task<FollowUpRecord?> CloseAsync()
        {
            switch (what)
            {
                case "finish":
                    Assert.Equal(OpStatus.Ok, (await _store!.FinishAsync(tenant.Id, open.Id, 1, new MemberId(member), null, this.Now).ConfigureAwait(false)).Status);
                    break;
                case "replace":
                    Assert.Equal(OpStatus.Ok, (await this.SetAsync(tenant, conversation, member, this.Now.AddDays(1)).ConfigureAwait(false)).Status);
                    break;
                case "merge":
                    Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(tenant.Id, new MemberId(member), target, [open.ContactId], this.Now).ConfigureAwait(false)).Status);
                    break;
                default:
                    await _erasure!.ScrubContactAsync(tenant.Id, open.ContactId, this.Now).ConfigureAwait(false);
                    break;
            }

            return null;
        }

        FollowUpRecord?[] results = await this.RaceAsync(conversation, CloseAsync, () => _store!.FireAsync(tenant.Id, open.Id, this.Now)).ConfigureAwait(true);

        Assert.Null(results[1]);
        Assert.Empty(await this.PushRowsAsync(tenant).ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync($"SELECT count(*) FROM omni_follow_up WHERE id = '{open.Id}' AND fired_at IS NULL AND (done_at IS NOT NULL OR cancelled_at IS NOT NULL)").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("finish")]
    [InlineData("replace")]
    [InlineData("merge")]
    [InlineData("erasure")]
    public async Task AWrite_ThatWaitsBehindTheFire_StillHappens(string what)
    {
        (Organization tenant, Guid member, Guid conversation, FollowUpRecord open) = await this.SeedDueAsync("after-" + what).ConfigureAwait(true);
        Guid target = Guid.Empty;
        if (what == "merge")
        {
            Guid survivorConversation = await this.SeedConversationAsync(tenant, "survivor").ConfigureAwait(true);
            target = (await this.SetAsync(tenant, survivorConversation, member, this.Now.AddHours(-1)).ConfigureAwait(true)).ContactId;
        }

        async Task<FollowUpRecord?> CloseAsync()
        {
            switch (what)
            {
                case "finish":
                    Assert.Equal(OpStatus.Ok, (await _store!.FinishAsync(tenant.Id, open.Id, 1, new MemberId(member), null, this.Now).ConfigureAwait(false)).Status);
                    break;
                case "replace":
                    Assert.Equal(OpStatus.Ok, (await this.SetAsync(tenant, conversation, member, this.Now.AddDays(1)).ConfigureAwait(false)).Status);
                    break;
                case "merge":
                    Assert.Equal(OpStatus.Ok, (await _query!.MergeContactsAsync(tenant.Id, new MemberId(member), target, [open.ContactId], this.Now).ConfigureAwait(false)).Status);
                    break;
                default:
                    await _erasure!.ScrubContactAsync(tenant.Id, open.ContactId, this.Now).ConfigureAwait(false);
                    break;
            }

            return null;
        }

        FollowUpRecord?[] results = await this.RaceAsync(conversation, () => _store!.FireAsync(tenant.Id, open.Id, this.Now), CloseAsync).ConfigureAwait(true);

        Assert.Equal(open.Id, results[0]!.Id);
        _ = Assert.Single(await this.PushRowsAsync(tenant).ConfigureAwait(true));
        Assert.Equal(1L, await this.CountAsync($"SELECT count(*) FROM omni_follow_up WHERE id = '{open.Id}' AND fired_at IS NOT NULL AND (done_at IS NOT NULL OR cancelled_at IS NOT NULL)").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public async Task Merge_MovesFollowUpsToTheSurvivor_AndKeepsTheEarlierOneOpen(int survivorHours, int sourceHours)
    {
        Organization tenant = await this.SeedOrganizationAsync("merge").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid survivorConversation = await this.SeedConversationAsync(tenant, "a").ConfigureAwait(true);
        Guid sourceConversation = await this.SeedConversationAsync(tenant, "b").ConfigureAwait(true);
        FollowUpRecord done = (await this.SetAsync(tenant, sourceConversation, member, this.Now.AddHours(9)).ConfigureAwait(true)).Open!;
        _ = await _store!.FinishAsync(tenant.Id, done.Id, 1, new MemberId(member), null, this.Now).ConfigureAwait(true);
        FollowUpRecord kept = (await this.SetAsync(tenant, survivorConversation, member, this.Now.AddHours(survivorHours)).ConfigureAwait(true)).Open!;
        FollowUpRecord source = (await this.SetAsync(tenant, sourceConversation, member, this.Now.AddHours(sourceHours)).ConfigureAwait(true)).Open!;
        (Guid stays, Guid goes) = survivorHours < sourceHours ? (kept.Id, source.Id) : (source.Id, kept.Id);

        MergeContactsOutcome outcome = await _query!.MergeContactsAsync(tenant.Id, new MemberId(member), kept.ContactId, [source.ContactId], this.Now).ConfigureAwait(true);

        Assert.True(outcome.FollowUpsChanged);
        Assert.Equal((stays, kept.ContactId), (outcome.OpenFollowUp!.Id, outcome.OpenFollowUp.ContactId));
        FollowUpList list = await _store.ListAsync(tenant.Id, kept.ContactId, 20).ConfigureAwait(true);
        Assert.Equal(stays, list.Open!.Id);
        Assert.Equal(done.Id, Assert.Single(list.Finished).Id);
        Assert.Equal(1L, await this.CountAsync($"SELECT count(*) FROM omni_follow_up WHERE id = '{goes}' AND cancelled_at IS NOT NULL AND contact_id = '{kept.ContactId}'").ConfigureAwait(true));

        // The conversation rows show the due time of the survivor's open one.
        IReadOnlyList<ConversationSummary> rows = await _query.ListConversationSummariesAsync(tenant.Id, new MemberId(member), [survivorConversation, sourceConversation]).ConfigureAwait(true);
        Assert.Equal([list.Open.DueAt, list.Open.DueAt], rows.Select(static r => r.FollowUpDueAt!.Value));
    }

    [Fact]
    public async Task Merge_OfContactsWithoutFollowUps_ReportsNoChange()
    {
        Organization tenant = await this.SeedOrganizationAsync("merge-none").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid survivorConversation = await this.SeedConversationAsync(tenant, "a").ConfigureAwait(true);
        Guid sourceConversation = await this.SeedConversationAsync(tenant, "b").ConfigureAwait(true);
        Guid survivor = await this.ContactOfAsync(survivorConversation).ConfigureAwait(true);
        Guid source = await this.ContactOfAsync(sourceConversation).ConfigureAwait(true);

        MergeContactsOutcome outcome = await _query!.MergeContactsAsync(tenant.Id, new MemberId(member), survivor, [source], this.Now).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, false), (outcome.Status, outcome.FollowUpsChanged));
    }

    [Fact]
    public async Task Merge_MovesTheOpenDealAndTheOpenFollowUpTogether()
    {
        Organization tenant = await this.SeedOrganizationAsync("merge-both").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid survivorConversation = await this.SeedConversationAsync(tenant, "a").ConfigureAwait(true);
        Guid sourceConversation = await this.SeedConversationAsync(tenant, "b").ConfigureAwait(true);
        Guid survivor = await this.ContactOfAsync(survivorConversation).ConfigureAwait(true);
        Guid source = await this.ContactOfAsync(sourceConversation).ConfigureAwait(true);
        // A live first message has opened a deal on each; the survivor keeps none, so that the source's one moves.
        await this.ExecAsync($"DELETE FROM omni_deal_step WHERE deal_id IN (SELECT id FROM omni_deal WHERE contact_id = '{survivor}'); DELETE FROM omni_deal WHERE contact_id = '{survivor}';").ConfigureAwait(true);
        PostgresDealStore deals = new(_runtime!);
        Guid deal = (await deals.OpenAsync(tenant.Id, source, sourceConversation, Guid.Empty, new DealActor(member, ManagesAll: true, OwnsPipelines: true), this.Now).ConfigureAwait(true)).Deal!.Id;
        FollowUpRecord followUp = (await this.SetAsync(tenant, sourceConversation, member, this.Now.AddHours(1)).ConfigureAwait(true)).Open!;

        MergeContactsOutcome outcome = await _query!.MergeContactsAsync(tenant.Id, new MemberId(member), survivor, [source], this.Now).ConfigureAwait(true);

        Assert.Equal((deal, survivor), (Assert.Single(outcome.ChangedDeals!).Id, Assert.Single(outcome.ChangedDeals!).ContactId));
        Assert.Equal((followUp.Id, survivor), (outcome.OpenFollowUp!.Id, outcome.OpenFollowUp.ContactId));
        ConversationSummary row = Assert.Single(await _query.ListConversationSummariesAsync(tenant.Id, new MemberId(member), [survivorConversation]).ConfigureAwait(true));
        Assert.Equal((outcome.ChangedDeals![0].StageId, followUp.DueAt), (row.OpenDealStageId!.Value, row.FollowUpDueAt!.Value));
    }

    [Fact]
    public async Task ContactErasure_WaitsForAWriteOfTheDealSteps_BeforeItLocksARow()
    {
        Organization tenant = await this.SeedOrganizationAsync("erase-step-lock").ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "a").ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(conversation).ConfigureAwait(true);
        // With a deal the organization has steps; without one there is no lock of them to take.
        _ = await new PostgresDealStore(_runtime!).OpenAsync(tenant.Id, contact, conversation, Guid.Empty, new DealActor(Guid.CreateVersion7(), ManagesAll: true, OwnsPipelines: true), this.Now).ConfigureAwait(true);

        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                // What a write of the steps holds before it moves open deals.
                using (NpgsqlCommand steps = new($"SELECT pg_advisory_xact_lock(hashtextextended('omni_deal_stage.organization_id:' || '{tenant.Id.Value}', 0))", holder, transaction))
                {
                    _ = await steps.ExecuteScalarAsync().ConfigureAwait(true);
                }

                Task scrub = Task.Run(() => _erasure!.ScrubContactAsync(tenant.Id, contact, this.Now));
                await this.WaitForWaitersAsync(1, scrub).ConfigureAwait(true);

                // It waits holding no row: these fail at once when it does.
                await this.ExecAsync($"SELECT 1 FROM omni_conversation WHERE id = '{conversation}' FOR UPDATE NOWAIT").ConfigureAwait(true);
                await this.ExecAsync($"SELECT 1 FROM omni_contact WHERE id = '{contact}' FOR UPDATE NOWAIT").ConfigureAwait(true);
                await transaction.CommitAsync().ConfigureAwait(true);
                await scrub.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task Summary_HasTheDueTimeOfTheOpenOne_AndNoneAfterItIsClosed()
    {
        Organization tenant = await this.SeedOrganizationAsync("summary").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(true);

        async Task<DateTimeOffset?> DueAsync()
            => Assert.Single(await _query!.ListConversationSummariesAsync(tenant.Id, new MemberId(member), [conversation]).ConfigureAwait(true)).FollowUpDueAt;

        Assert.Null(await DueAsync().ConfigureAwait(true));
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1)).ConfigureAwait(true)).Open!;
        Assert.Equal(this.Now.AddHours(1), await DueAsync().ConfigureAwait(true));
        _ = await _store!.CancelAsync(tenant.Id, open.Id, 1, this.Now).ConfigureAwait(true);
        Assert.Null(await DueAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_BlanksEveryNote_AndCancelsTheOpenOne_OfThatContactOnly()
    {
        Organization tenant = await this.SeedOrganizationAsync("erase").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "a").ConfigureAwait(true);
        Guid bystander = await this.SeedConversationAsync(tenant, "b").ConfigureAwait(true);
        FollowUpRecord done = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(1), "đã xong").ConfigureAwait(true)).Open!;
        _ = await _store!.FinishAsync(tenant.Id, done.Id, 1, new MemberId(member), null, this.Now).ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now.AddHours(2), "còn mở").ConfigureAwait(true)).Open!;
        FollowUpRecord kept = (await this.SetAsync(tenant, bystander, member, this.Now.AddHours(2), "giữ").ConfigureAwait(true)).Open!;

        await _erasure!.ScrubContactAsync(tenant.Id, open.ContactId, this.Now).ConfigureAwait(true);

        FollowUpList list = await _store.ListAsync(tenant.Id, open.ContactId, 20).ConfigureAwait(true);
        Assert.Null(list.Open);
        Assert.Equal(string.Empty, Assert.Single(list.Finished).Note);
        Assert.Equal(1L, await this.CountAsync($"SELECT count(*) FROM omni_follow_up WHERE id = '{open.Id}' AND note = '' AND cancelled_at IS NOT NULL AND version = 2").ConfigureAwait(true));
        Assert.Equal("giữ", (await _store.ListAsync(tenant.Id, kept.ContactId, 20).ConfigureAwait(true)).Open!.Note);
        Assert.Equal(OpStatus.NotFound, (await _store.FinishAsync(tenant.Id, open.Id, 2, new MemberId(member), null, this.Now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _store.CancelAsync(tenant.Id, open.Id, 2, this.Now).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task ANextOneInAnotherConversationOfTheContact_FiresForItsMember()
    {
        Organization tenant = await this.SeedOrganizationAsync("moved").ConfigureAwait(true);
        Guid first = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid second = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "a", first).ConfigureAwait(true);
        Guid other = await this.SeedConversationAsync(tenant, "b", second).ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO omni_routing_settings (organization_id, channel_account_id, visibility) VALUES ('{tenant.Id.Value}', '{tenant.Account}', 3)").ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(conversation).ConfigureAwait(true);
        _ = await _query!.MergeContactsAsync(tenant.Id, new MemberId(first), contact, [await this.ContactOfAsync(other).ConfigureAwait(true)], this.Now).ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, first, this.Now).ConfigureAwait(true)).Open!;

        FollowUpRecord next = (await _store!.FinishAsync(
            tenant.Id,
            open.Id,
            1,
            new MemberId(second),
            new FollowUpInput(FollowUpKind.Call, "tiếp", this.Now, second) { ConversationId = other },
            this.Now).ConfigureAwait(true)).Open!;

        Assert.Equal((contact, other), (next.ContactId, next.ConversationId));
        Assert.Equal(second, (await _store.FireAsync(tenant.Id, next.Id, this.Now).ConfigureAwait(true))!.MemberId);
        Assert.Equal([(second, other, NotificationReason.FollowUpDue)], await this.PushRowsAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoSets_ThroughTwoConversationsOfOneContact_AtTheSameTime_BothSucceed()
    {
        Organization tenant = await this.SeedOrganizationAsync("two-writers").ConfigureAwait(true);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, "a").ConfigureAwait(true);
        Guid other = await this.SeedConversationAsync(tenant, "b").ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(conversation).ConfigureAwait(true);
        _ = await _query!.MergeContactsAsync(tenant.Id, new MemberId(member), contact, [await this.ContactOfAsync(other).ConfigureAwait(true)], this.Now).ConfigureAwait(true);

        // Holding back every follow-up write lets the second writer get as far as it can before the first one inserts.
        FollowUpWrite[] writes = await this.RaceBehindAsync(
            "LOCK TABLE omni_follow_up IN SHARE MODE",
            () => this.SetAsync(tenant, conversation, member, this.Now.AddHours(1)),
            () => this.SetAsync(tenant, other, member, this.Now.AddHours(2))).ConfigureAwait(true);

        Assert.All(writes, static w => Assert.Equal(OpStatus.Ok, w.Status));
        Assert.Equal(1L, await this.CountAsync($"SELECT count(*) FROM omni_follow_up WHERE contact_id = '{contact}' AND cancelled_at IS NULL").ConfigureAwait(true));
    }

    private Task<FollowUpWrite> SetAsync(Organization tenant, Guid conversation, Guid member, DateTimeOffset due, string note = "gọi lại")
        => _store!.SetAsync(tenant.Id, conversation, new FollowUpInput(FollowUpKind.Call, note, due, member), new MemberId(member), this.Now);

    private async Task<(Organization Tenant, Guid Member, Guid Conversation, FollowUpRecord Open)> SeedDueAsync(string slug)
    {
        Organization tenant = await this.SeedOrganizationAsync(slug).ConfigureAwait(false);
        Guid member = await this.SeedMemberAsync(tenant).ConfigureAwait(false);
        Guid conversation = await this.SeedConversationAsync(tenant, "t").ConfigureAwait(false);
        FollowUpRecord open = (await this.SetAsync(tenant, conversation, member, this.Now).ConfigureAwait(false)).Open!;
        return (tenant, member, conversation, open);
    }

    // Takes a lock, starts the first call and then the second, and lets go once both wait for it: they run in
    // that order, each having read what was there before the other wrote.
    private Task<T[]> RaceAsync<T>(Guid conversation, Func<Task<T>> first, Func<Task<T>> second)
        => this.RaceBehindAsync($"SELECT 1 FROM omni_conversation WHERE id = '{conversation}' FOR UPDATE", first, second);

    private async Task<T[]> RaceBehindAsync<T>(string hold, Func<Task<T>> first, Func<Task<T>> second)
    {
        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                using (NpgsqlCommand holding = new(hold, holder, transaction))
                {
                    _ = await holding.ExecuteScalarAsync().ConfigureAwait(false);
                }

                Task<T> a = Task.Run(first);
                await this.WaitForWaitersAsync(1, a).ConfigureAwait(false);
                Task<T> b = Task.Run(second);
                await this.WaitForWaitersAsync(2, b).ConfigureAwait(false);
                await transaction.CommitAsync().ConfigureAwait(false);
                return await Task.WhenAll(a, b).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            }
        }
    }

    private async Task WaitForWaitersAsync(int count, Task latest)
    {
        for (int i = 0; i < 600; i++)
        {
            Assert.False(latest.IsCompleted, "The call did not wait for the held lock.");
            if (await this.CountAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ConfigureAwait(false) >= count)
            {
                return;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        Assert.Fail("The call never reached the held lock.");
    }

    private async Task<Organization> SeedOrganizationAsync(string slug)
    {
        OrganizationId id = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{id.Value}', '{slug}-{id.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        ChannelAccountRecord account = await _seed!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = id,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Kênh",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return new Organization(id, account.Id);
    }

    // A member of customer care with one device.
    private async Task<Guid> SeedMemberAsync(Organization tenant)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, capabilities, status)
            VALUES ('{tenant.Id.Value}', '{id}', 'Nhân viên', 1, 0, 2);
            INSERT INTO push_device (organization_id, id, member_id, provider, platform, token)
            VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{id}', 1, 1, 'tok-{id:N}');
            INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
            VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', 'care', 'Chăm sóc', 50, 50, ARRAY['{ReadPermission}'])
            ON CONFLICT (organization_id, slug) DO NOTHING;
            INSERT INTO member_role (organization_id, member_id, role_id)
            SELECT organization_id, '{id}', id FROM organization_role WHERE organization_id = '{tenant.Id.Value}' AND slug = 'care';
            """).ConfigureAwait(false);
        return id;
    }

    private Task<Guid> SeedConversationAsync(Organization tenant, string thread, params Guid[] assignees)
        => this.SeedConversationAsync(tenant, thread, ChannelConversationKind.Direct, assignees);

    // The message is old enough to alert nobody; the assignees are set behind the stores, which would queue a row.
    private async Task<Guid> SeedConversationAsync(Organization tenant, string thread, ChannelConversationKind kind, params Guid[] assignees)
    {
        ApplyInboundResult result = await _inbound!.ApplyInboundMessageAsync(tenant.Id, new InboundMessageInput
        {
            ChannelAccountId = tenant.Account,
            ProviderThreadId = thread,
            ProviderUserId = "user-" + thread,
            DisplayName = "Khách",
            ProviderMessageId = "seed-" + thread,
            Body = "xin chào",
            SentAt = this.Now.AddHours(-2),
            Kind = kind,
        }).ConfigureAwait(false);
        string ids = string.Join(',', assignees.Select(static id => $"'{id}'"));
        await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY[{ids}]::uuid[] WHERE id = '{result.ConversationId}';").ConfigureAwait(false);
        return result.ConversationId;
    }

    private async Task<Guid> ContactOfAsync(Guid conversation)
    {
        NpgsqlCommand cmd = _admin!.CreateCommand($"SELECT contact_id FROM omni_conversation WHERE id = '{conversation}'");
        await using (cmd.ConfigureAwait(false))
        {
            return (Guid)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task<List<(Guid Member, Guid Conversation, NotificationReason Reason)>> PushRowsAsync(Organization tenant)
    {
        NpgsqlCommand cmd = _admin!.CreateCommand(
            $"SELECT member_id, conversation_id, reason FROM notification_outbox WHERE organization_id = '{tenant.Id.Value}' AND reason = {(int)NotificationReason.FollowUpDue}");
        await using (cmd.ConfigureAwait(false))
        {
            List<(Guid, Guid, NotificationReason)> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    rows.Add((reader.GetGuid(0), reader.GetGuid(1), (NotificationReason)reader.GetInt16(2)));
                }
            }

            return rows;
        }
    }

    private async Task<long> CountAsync(string sql)
    {
        NpgsqlCommand cmd = _admin!.CreateCommand(sql);
        await using (cmd.ConfigureAwait(false))
        {
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlCommand cmd = _admin!.CreateCommand(sql);
        await using (cmd.ConfigureAwait(false))
        {
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed record Organization(OrganizationId Id, Guid Account);
}
