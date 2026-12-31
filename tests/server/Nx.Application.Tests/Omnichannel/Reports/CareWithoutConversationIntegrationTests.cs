// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Tests.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel.Customers;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.FollowUps;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Push;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Reports;

/// <summary>
/// The deals and follow-ups of a customer without a conversation, such as one added by hand, on PostgreSQL under the
/// runtime role, with a second organization that nothing may reach.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CareWithoutConversationIntegrationTests : IAsyncLifetime
{
    private const string Phone = "0901234567";

    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresDealStore? _deals;
    private PostgresFollowUpStore? _followUps;
    private PostgresInboxQueryStore? _inbox;
    private int _threads;

    private PostgresDealStore Deals => _deals!;

    private PostgresFollowUpStore FollowUps => _followUps!;

    private PostgresInboxQueryStore Inbox => _inbox!;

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
        _deals = new PostgresDealStore(_runtime);
        _followUps = new PostgresFollowUpStore(_runtime);
        _inbox = new PostgresInboxQueryStore(_runtime);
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
    public async Task ADeal_OfACustomerWithoutAConversation_HasNoChannelAccount_AndStaysInItsOrganization()
    {
        Tenant mine = await this.SeedTenantAsync("deal").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("deal-other").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(mine).ConfigureAwait(true);

        DealWriteResult elsewhere = await this.Deals.OpenAsync(other.Id, contact, Guid.Empty, Guid.Empty, Manager(other.Member), s_now).ConfigureAwait(true);
        DealWriteResult opened = await this.Deals.OpenAsync(mine.Id, contact, Guid.Empty, Guid.Empty, Manager(mine.Member), s_now).ConfigureAwait(true);

        Assert.Equal(DealWriteStatus.NotFound, elsewhere.Status);
        Assert.Equal((DealWriteStatus.Ok, Guid.Empty), (opened.Status, opened.Deal!.ChannelAccountId));
        Assert.Equal(1L, await this.ScalarAsync($"SELECT count(*) FROM omni_deal WHERE channel_account_id IS NULL AND contact_id = '{contact}'").ConfigureAwait(true));
        Assert.Equal(Guid.Empty, Assert.Single(await this.Deals.ListForContactAsync(mine.Id, contact).ConfigureAwait(true)).ChannelAccountId);
    }

    [Fact]
    public async Task ADeal_NamingTheContactAlone_TakesTheAccountOfItsNewestConversation_AndNoneForAGroup()
    {
        Tenant tenant = await this.SeedTenantAsync("account").ConfigureAwait(true);
        Guid second = await this.SeedAccountAsync(tenant).ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, contact, tenant.Account, s_now.AddDays(-2)).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, contact, second, s_now.AddDays(-1)).ConfigureAwait(true);
        Guid group = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        Guid talk = await this.SeedConversationAsync(tenant, group, tenant.Account, s_now).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET kind = 1 WHERE id = '{talk}'").ConfigureAwait(true);

        DealWriteResult opened = await this.Deals.OpenAsync(tenant.Id, contact, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true);
        DealWriteResult refused = await this.Deals.OpenAsync(tenant.Id, group, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true);

        Assert.Equal(second, opened.Deal!.ChannelAccountId);
        Assert.Equal(DealWriteStatus.NotFound, refused.Status);
    }

    [Fact]
    public async Task AFollowUp_WithoutAConversation_ReplacesTheOpenOne_IsFinishedAndCancelled_AndStaysInItsOrganization()
    {
        Tenant mine = await this.SeedTenantAsync("task").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("task-other").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(mine).ConfigureAwait(true);

        FollowUpWrite elsewhere = await this.SetAsync(other, contact, other.Member).ConfigureAwait(true);
        FollowUpWrite first = await this.SetAsync(mine, contact, mine.Member).ConfigureAwait(true);
        FollowUpWrite second = await this.SetAsync(mine, contact, mine.Member).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, elsewhere.Status);
        Assert.Equal((OpStatus.Ok, Guid.Empty), (second.Status, second.Open!.ConversationId));
        Assert.Equal(1L, await this.ScalarAsync($"SELECT count(*) FROM omni_follow_up WHERE id = '{first.Open!.Id}' AND cancelled_at IS NOT NULL").ConfigureAwait(true));

        FollowUpWrite foreign = await this.FollowUps.CancelAsync(other.Id, second.Open.Id, 1, s_now).ConfigureAwait(true);
        FollowUpWrite finished = await this.FollowUps.FinishAsync(mine.Id, second.Open.Id, 1, new MemberId(mine.Member), Draft(mine.Member), s_now).ConfigureAwait(true);
        FollowUpWrite cancelled = await this.FollowUps.CancelAsync(mine.Id, finished.Open!.Id, 1, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, foreign.Status);
        Assert.Equal((OpStatus.Ok, Guid.Empty, contact), (finished.Status, finished.Open.ConversationId, finished.Open.ContactId));
        Assert.Equal(OpStatus.Ok, cancelled.Status);
        Assert.Null((await this.FollowUps.ListAsync(mine.Id, contact, 20).ConfigureAwait(true)).Open);
    }

    [Fact]
    public async Task AFollowUp_WithoutAConversation_IsRefused_ForACustomerWhoHasOne_OrIsErased()
    {
        Tenant tenant = await this.SeedTenantAsync("refused").ConfigureAwait(true);
        Guid talking = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        _ = await this.SeedConversationAsync(tenant, talking, tenant.Account, s_now).ConfigureAwait(true);
        Guid erased = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET erased_at = now() WHERE id = '{erased}'").ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, (await this.SetAsync(tenant, talking, tenant.Member).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await this.SetAsync(tenant, erased, tenant.Member).ConfigureAwait(true)).Status);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM omni_follow_up").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 1)]
    public async Task ADueFollowUp_WithoutAConversation_QueuesAPushThatNamesTheContact_OnlyForAMemberWhoSeesIt(bool addedByTheMember, bool assigns, int pushes)
    {
        Tenant tenant = await this.SeedTenantAsync("fire").ConfigureAwait(true);
        Guid colleague = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant, addedBy: addedByTheMember ? tenant.Member : colleague).ConfigureAwait(true);
        FollowUpWrite set = await this.SetAsync(tenant, contact, tenant.Member).ConfigureAwait(true);

        if (assigns)
        {
            await this.ExecAsync($"UPDATE organization_role SET permissions = ARRAY['omnichannel.conversation.read', 'omnichannel.conversation.assign'] WHERE organization_id = '{tenant.Id.Value}'").ConfigureAwait(true);
        }

        FollowUpRecord? fired = await this.FollowUps.FireAsync(tenant.Id, set.Open!.Id, s_now.AddDays(2)).ConfigureAwait(true);

        Assert.Equal(pushes == 1, fired is not null);
        Assert.Equal(
            (long)pushes,
            await this.ScalarAsync(
                $"""
                SELECT count(*) FROM notification_outbox
                WHERE organization_id = '{tenant.Id.Value}' AND contact_id = '{contact}' AND conversation_id IS NULL
                  AND member_id = '{tenant.Member}' AND reason = {(int)NotificationReason.FollowUpDue}
                """).ConfigureAwait(true));
        Assert.Null(await this.FollowUps.FireAsync(tenant.Id, set.Open.Id, s_now.AddDays(2)).ConfigureAwait(true));

        // What the sender of pushes takes names the contact and no conversation.
        PostgresPushDeliveryStore sender = new(_runtime!, new FakeTimeProvider(s_now.AddDays(2)));
        IReadOnlyList<PushJob> jobs = await sender.ClaimPushJobsAsync(tenant.Id, 10).ConfigureAwait(true);
        Assert.Equal(
            Enumerable.Repeat((contact, Guid.Empty), pushes),
            jobs.Select(static j => (j.Entry.ContactId, j.Entry.ConversationId)));
    }

    // The sweep read it without a conversation and then waited for the contact: what a merge gave it meanwhile is left
    // for the next pass, which takes the conversation's lock first.
    [Fact]
    public async Task ADueFollowUp_GivenAConversationWhileTheSweepWaited_IsLeftForTheNextPass()
    {
        Tenant tenant = await this.SeedTenantAsync("moved").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        Guid task = (await this.SetAsync(tenant, contact, tenant.Member).ConfigureAwait(true)).Open!.Id;
        Guid conversation = await this.SeedConversationAsync(tenant, contact, tenant.Account, s_now).ConfigureAwait(true);
        Task<FollowUpRecord?> fire;
        NpgsqlConnection merge = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (merge.ConfigureAwait(true))
        {
            await ExecOnAsync(merge, $"BEGIN; SELECT 1 FROM omni_contact WHERE id = '{contact}' FOR UPDATE").ConfigureAwait(true);
            fire = this.FollowUps.FireAsync(tenant.Id, task, s_now.AddDays(2));
            await this.WaitForALockWaitAsync(fire).ConfigureAwait(true);
            await ExecOnAsync(merge, $"UPDATE omni_follow_up SET conversation_id = '{conversation}' WHERE id = '{task}'; COMMIT").ConfigureAwait(true);
        }

        Assert.Null(await fire.ConfigureAwait(true));
        Assert.Equal(conversation, (await this.FollowUps.FireAsync(tenant.Id, task, s_now.AddDays(2)).ConfigureAwait(true))!.ConversationId);
    }

    // The migration runs beside the previous release, whose merge holds a contact and then writes its deals.
    [Fact]
    public async Task TheMigration_WaitsForAWriterThatHoldsAContact_BeforeItLocksTheDeals()
    {
        Tenant tenant = await this.SeedTenantAsync("window").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        _ = await this.Deals.OpenAsync(tenant.Id, contact, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true);
        string sql = await MigrationAsync().ConfigureAwait(true);
        Task migration;
        NpgsqlConnection writer = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (writer.ConfigureAwait(true))
        {
            await ExecOnAsync(writer, $"BEGIN; SELECT 1 FROM omni_contact WHERE id = '{contact}' FOR UPDATE").ConfigureAwait(true);
            migration = this.ExecAsync($"BEGIN; {sql}; COMMIT");
            await this.WaitForALockWaitAsync(migration).ConfigureAwait(true);
            await ExecOnAsync(writer, $"UPDATE omni_deal SET need = 'x' WHERE contact_id = '{contact}'; COMMIT").ConfigureAwait(true);
        }

        await migration.ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMerge_GivesTheOpenDealAndFollowUp_TheConversationAndAccountOfTheSurvivor(bool handAddedSurvives)
    {
        Tenant tenant = await this.SeedTenantAsync("merge").ConfigureAwait(true);
        Guid byHand = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        Guid talking = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, talking, tenant.Account, s_now.AddDays(-1)).ConfigureAwait(true);
        _ = await this.Deals.OpenAsync(tenant.Id, byHand, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true);
        _ = await this.SetAsync(tenant, byHand, tenant.Member).ConfigureAwait(true);
        (Guid survivor, Guid source) = handAddedSurvives ? (byHand, talking) : (talking, byHand);

        MergeContactsOutcome merged = await this.Inbox.MergeContactsAsync(tenant.Id, new MemberId(tenant.Member), survivor, [source], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, merged.Status);
        DealRecord deal = Assert.Single(await this.Deals.ListForContactAsync(tenant.Id, survivor).ConfigureAwait(true));
        Assert.Equal(tenant.Account, deal.ChannelAccountId);
        Assert.Equal(conversation, (await this.FollowUps.ListAsync(tenant.Id, survivor, 20).ConfigureAwait(true)).Open!.ConversationId);
    }

    [Fact]
    public async Task ALostDeal_ReopenedAfterTheCustomerBeganToTalk_TakesThatAccount()
    {
        Tenant tenant = await this.SeedTenantAsync("reopen").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        DealRecord deal = (await this.Deals.OpenAsync(tenant.Id, contact, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true)).Deal!;
        DealRecord lost = (await this.Deals.CloseAsync(tenant.Id, deal.Id, deal.Version, Nx.Contracts.Omnichannel.Deals.DealOutcome.Lost, null, Nx.Contracts.Omnichannel.Deals.DealLostReason.Price, new MemberId(tenant.Member), s_now).ConfigureAwait(true)).Deal!;
        _ = await this.SeedConversationAsync(tenant, contact, tenant.Account, s_now).ConfigureAwait(true);

        DealWriteResult reopened = await this.Deals.ReopenAsync(tenant.Id, lost.Id, lost.Version, new MemberId(tenant.Member), s_now).ConfigureAwait(true);

        Assert.Equal(tenant.Account, reopened.Deal!.ChannelAccountId);
    }

    [Fact]
    public async Task TheSamePhoneHint_ListsACustomerWithoutAConversation_ForWhoMaySeeIt()
    {
        Tenant tenant = await this.SeedTenantAsync("hint").ConfigureAwait(true);
        Tenant other = await this.SeedTenantAsync("hint-other").ConfigureAwait(true);
        Guid colleague = await this.SeedMemberAsync(tenant).ConfigureAwait(true);
        Guid open = await this.SeedContactAsync(tenant, Phone).ConfigureAwait(true);
        Guid byHand = await this.SeedContactAsync(tenant, Phone, colleague).ConfigureAwait(true);
        _ = await this.SeedContactAsync(other, Phone).ConfigureAwait(true);

        PhoneDuplicate asCreator = Assert.Single(await this.Inbox.ListPhoneDuplicatesAsync(tenant.Id, new MemberId(colleague), applyVisibility: true, open, 10).ConfigureAwait(true));
        PhoneDuplicate asManager = Assert.Single(await this.Inbox.ListPhoneDuplicatesAsync(tenant.Id, new MemberId(tenant.Member), applyVisibility: false, open, 10).ConfigureAwait(true));
        IReadOnlyList<PhoneDuplicate> asSomeoneElse = await this.Inbox.ListPhoneDuplicatesAsync(tenant.Id, new MemberId(tenant.Member), applyVisibility: true, open, 10).ConfigureAwait(true);

        Assert.Equal((byHand, Guid.Empty, Guid.Empty), (asCreator.ContactId, asCreator.ConversationId, asCreator.ChannelAccountId));
        Assert.Equal(byHand, asManager.ContactId);
        Assert.Empty(asSomeoneElse);
    }

    [Fact]
    public async Task TheExportAndTheErasure_OfTheCustomer_CoverTheDealAndTheFollowUp()
    {
        Tenant tenant = await this.SeedTenantAsync("subject").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        DealRecord deal = (await this.Deals.OpenAsync(tenant.Id, contact, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true)).Deal!;
        _ = await this.Deals.UpdateAsync(tenant.Id, deal.Id, deal.Version, "cần lớp tối", 5_000, s_now).ConfigureAwait(true);
        _ = await this.SetAsync(tenant, contact, tenant.Member).ConfigureAwait(true);
        PostgresDataSubjectExportReader reader = new(_runtime!);

        DataSubjectExportContactDeal exportedDeal = Assert.Single(await reader.ListExportContactDealsAsync(tenant.Id, [contact], Guid.Empty, 10).ConfigureAwait(true));
        DataSubjectExportContactFollowUp exportedTask = Assert.Single(await reader.ListExportContactFollowUpsAsync(tenant.Id, [contact], Guid.Empty, 10).ConfigureAwait(true));

        Assert.Equal(("cần lớp tối", (short)0), (exportedDeal.Need, exportedDeal.ChannelKind));
        Assert.Equal(("gọi", Guid.Empty), (exportedTask.Note, exportedTask.ConversationId));

        await new PostgresDataSubjectErasureStore(_runtime!).ScrubContactAsync(tenant.Id, contact, s_now).ConfigureAwait(true);

        Assert.Equal("", await this.ScalarAsync($"SELECT need FROM omni_deal WHERE contact_id = '{contact}'").ConfigureAwait(true));
        Assert.Equal("", await this.ScalarAsync($"SELECT note FROM omni_follow_up WHERE contact_id = '{contact}' AND cancelled_at IS NOT NULL").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheFigures_CountADealWithoutAChannel_InTheTotals()
    {
        Tenant tenant = await this.SeedTenantAsync("figures").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        DealRecord deal = (await this.Deals.OpenAsync(tenant.Id, contact, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true)).Deal!;
        _ = await this.Deals.UpdateAsync(tenant.Id, deal.Id, deal.Version, string.Empty, 5_000, s_now).ConfigureAwait(true);

        CustomerTotals totals = await new PostgresCustomerListStore(_runtime!)
            .CountAsync(tenant.Id, new CustomerScope(tenant.Member, SeesEveryContact: true, Mine: false, s_now, s_now.AddHours(12)), Guid.Empty)
            .ConfigureAwait(true);

        CustomerStageTotal stage = Assert.Single(totals.Stages, static s => s.OpenDeals > 0);
        Assert.Equal((1, 5_000L), (stage.OpenDeals, stage.Amount));
    }

    [Fact]
    public async Task TheMigration_KeepsTheRowsOfAFilledDatabase_AndTakesRowsWithoutAConversationAfter()
    {
        Tenant tenant = await this.SeedTenantAsync("filled").ConfigureAwait(true);
        Guid talking = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(tenant, talking, tenant.Account, s_now).ConfigureAwait(true);
        DealRecord deal = (await this.Deals.OpenAsync(tenant.Id, talking, conversation, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true)).Deal!;
        FollowUpWrite task = await this.FollowUps.SetAsync(tenant.Id, conversation, Draft(tenant.Member), new MemberId(tenant.Member), s_now).ConfigureAwait(true);
        // As before the migration.
        await this.ExecAsync(
            """
            ALTER TABLE omni_deal ALTER COLUMN channel_account_id SET NOT NULL;
            ALTER TABLE omni_follow_up ALTER COLUMN conversation_id SET NOT NULL;
            ALTER TABLE notification_outbox DROP CONSTRAINT ck_notification_outbox_subject;
            ALTER TABLE notification_outbox DROP COLUMN contact_id;
            """).ConfigureAwait(true);

        string sql = await MigrationAsync().ConfigureAwait(true);
        // In a transaction, as the runner applies it.
        await this.ExecAsync($"BEGIN; {sql}; COMMIT").ConfigureAwait(true);
        await this.ExecAsync($"BEGIN; {sql}; COMMIT").ConfigureAwait(true);

        Assert.Equal(tenant.Account, Assert.Single(await this.Deals.ListForContactAsync(tenant.Id, talking).ConfigureAwait(true)).ChannelAccountId);
        Assert.Equal(deal.Id, Assert.Single(await this.Deals.ListForContactAsync(tenant.Id, talking).ConfigureAwait(true)).Id);
        Assert.Equal(conversation, (await this.FollowUps.GetAsync(tenant.Id, task.Open!.Id).ConfigureAwait(true))!.ConversationId);
        Guid byHand = await this.SeedContactAsync(tenant).ConfigureAwait(true);
        Assert.Equal(DealWriteStatus.Ok, (await this.Deals.OpenAsync(tenant.Id, byHand, Guid.Empty, Guid.Empty, Manager(tenant.Member), s_now).ConfigureAwait(true)).Status);
        FollowUpWrite without = await this.SetAsync(tenant, byHand, tenant.Member).ConfigureAwait(true);
        _ = await this.FollowUps.FireAsync(tenant.Id, without.Open!.Id, s_now.AddDays(2)).ConfigureAwait(true);
        Assert.Equal(1L, await this.ScalarAsync($"SELECT count(*) FROM notification_outbox WHERE contact_id = '{byHand}'").ConfigureAwait(true));
    }

    private static async Task<string> MigrationAsync()
    {
        using Stream script = typeof(SqlMigrationRunner).Assembly.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0060_care_without_conversation.sql")!;
        using StreamReader reader = new(script);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }

    private static async Task ExecOnAsync(NpgsqlConnection connection, string sql)
    {
        using NpgsqlCommand command = new(sql, connection);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    // Returns once a statement of this database waits for a lock; fails when the work ends without ever waiting.
    private async Task WaitForALockWaitAsync(Task work)
    {
        for (int attempt = 0; attempt < 400; attempt++)
        {
            if ((long)(await this.ScalarAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ConfigureAwait(false))! > 0)
            {
                return;
            }

            Assert.False(work.IsCompleted, "The work ended without waiting for the lock.");
            await Task.Delay(25).ConfigureAwait(false);
        }

        Assert.Fail("Nothing came to wait for the lock.");
    }

    private static FollowUpInput Draft(Guid member) => new(FollowUpKind.Call, "gọi", s_now.AddDays(1), member);

    private Task<FollowUpWrite> SetAsync(Tenant tenant, Guid contact, Guid member)
        => this.FollowUps.SetForContactAsync(tenant.Id, contact, Draft(member), new MemberId(member), s_now);

    private async Task<Tenant> SeedTenantAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status, created_at) VALUES ('{organization.Value}', '{slug}', '{slug}', 1, now());
            INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
            VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', 'care', 'Chăm sóc', 50, 50, ARRAY['omnichannel.conversation.read']);
            """).ConfigureAwait(false);
        Tenant tenant = new(organization, Guid.Empty, Guid.Empty);
        tenant = tenant with { Member = await this.SeedMemberAsync(tenant).ConfigureAwait(false) };
        return tenant with { Account = await this.SeedAccountAsync(tenant).ConfigureAwait(false) };
    }

    // A member of customer care with one device.
    private async Task<Guid> SeedMemberAsync(Tenant tenant)
    {
        Guid member = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, capabilities, status)
            VALUES ('{tenant.Id.Value}', '{member}', 'M', 1, 0, 2);
            INSERT INTO push_device (organization_id, id, member_id, provider, platform, token)
            VALUES ('{tenant.Id.Value}', '{Guid.CreateVersion7()}', '{member}', 1, 1, 'tok-{member:N}');
            INSERT INTO member_role (organization_id, member_id, role_id)
            SELECT organization_id, '{member}', id FROM organization_role WHERE organization_id = '{tenant.Id.Value}' AND slug = 'care';
            """).ConfigureAwait(false);
        return member;
    }

    private async Task<Guid> SeedAccountAsync(Tenant tenant)
    {
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{tenant.Id.Value}', '{account}', 1, 'Kênh', 2, '{tenant.Member}')").ConfigureAwait(false);
        return account;
    }

    // A customer added by hand, by the first member of the organization unless said otherwise.
    private async Task<Guid> SeedContactAsync(Tenant tenant, string? phone = null, Guid? addedBy = null)
    {
        Guid contact = Guid.CreateVersion7();
        string number = phone is null ? "NULL" : $"'{phone}'";
        await this.ExecAsync($"INSERT INTO omni_contact (organization_id, id, display_name, phone, created_by_member_id) VALUES ('{tenant.Id.Value}', '{contact}', 'Khách', {number}, '{addedBy ?? tenant.Member}')").ConfigureAwait(false);
        return contact;
    }

    private async Task<Guid> SeedConversationAsync(Tenant tenant, Guid contact, Guid account, DateTimeOffset lastMessage)
    {
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at) VALUES ('{tenant.Id.Value}', '{conversation}', '{account}', '{contact}', 't{++_threads}', 1, '{lastMessage:O}')").ConfigureAwait(false);
        return conversation;
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed record Tenant(OrganizationId Id, Guid Member, Guid Account);

    private static DealActor Manager(Guid memberId) => new(memberId, ManagesAll: true, OwnsPipelines: true);
}
