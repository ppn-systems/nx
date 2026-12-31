// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Reports;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Reports;

/// <summary>The customer-care figures against PostgreSQL, through the runtime role where isolation is asserted.</summary>
[Trait("Category", "Integration")]
public sealed class CareReportIntegrationTests : IAsyncLifetime
{
    private const int Offset = 420;

    // Midnight of 2026-12-18 at +07:00.
    private static readonly DateTimeOffset s_day = new(2026, 12, 17, 17, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly SettableTime _time = new();

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _runtime = null!;
    private PostgresInboundMessageStore _inbound = null!;
    private PostgresOutboundMessageStore _outbound = null!;
    private PostgresCareReportStore _reports = null!;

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
        NpgsqlConnectionStringBuilder runtime = new(connection) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _inbound = new PostgresInboundMessageStore(_runtime, _time);
        _outbound = new PostgresOutboundMessageStore(_runtime, _time);
        _reports = new PostgresCareReportStore(_runtime);
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync().ConfigureAwait(false);
        await _admin.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task OneWait_GivesOneRow_ForSeveralMessages_TwoReplies_AndARetry()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("one").ConfigureAwait(true);
        MemberId an = await this.SeedMemberAsync(organization, "An").ConfigureAwait(true);
        MemberId binh = await this.SeedMemberAsync(organization, "Binh").ConfigureAwait(true);
        Guid conversation = await this.ReceiveAsync(organization, account, "t", "m1", s_day.AddMinutes(1)).ConfigureAwait(true);
        _ = await this.ReceiveAsync(organization, account, "t", "m2", s_day.AddMinutes(2)).ConfigureAwait(true);
        _ = await this.ReceiveAsync(organization, account, "t", "m3", s_day.AddMinutes(3)).ConfigureAwait(true);
        _ = await _outbound.AppendInternalNoteAsync(organization, conversation, Guid.CreateVersion7(), an, "note").ConfigureAwait(true);
        Assert.Equal(0L, await this.WaitsAsync(organization).ConfigureAwait(true));

        _time.Now = s_day.AddMinutes(11);
        Guid clientMessage = Guid.CreateVersion7();
        _ = await this.ReplyAsync(organization, conversation, an, clientMessage).ConfigureAwait(true);
        _ = await this.ReplyAsync(organization, conversation, an, clientMessage).ConfigureAwait(true);
        _ = await this.ReplyAsync(organization, conversation, binh, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(1L, await this.WaitsAsync(organization).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>(
            $"SELECT count(*) FROM omni_answered_wait WHERE organization_id = '{organization.Value}' AND member_id = '{an.Value}' AND started_at = '2026-12-17T17:01:00Z' AND ended_at = '2026-12-17T17:11:00Z';").ConfigureAwait(true));

        CareReport report = await this.ReportAsync(organization, 0, 1).ConfigureAwait(true);
        Assert.Equal((3, 2, 1), (report.Totals.CustomerMessages, report.Totals.Replies, report.Totals.AnsweredWaits));
    }

    [Fact]
    public async Task TwoAgentsAnsweringAtOnce_RecordOneWait()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("race").ConfigureAwait(true);
        for (int i = 0; i < 10; i++)
        {
            Guid conversation = await this.ReceiveAsync(organization, account, $"t{i}", $"m{i}", s_day.AddMinutes(1)).ConfigureAwait(true);
            _time.Now = s_day.AddMinutes(2);
            _ = await Task.WhenAll(
                this.ReplyAsync(organization, conversation, MemberId.NewVersion7(), Guid.CreateVersion7()),
                this.ReplyAsync(organization, conversation, MemberId.NewVersion7(), Guid.CreateVersion7())).ConfigureAwait(true);
        }

        Assert.Equal(10L, await this.WaitsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task AReplyFromThePhoneEndsAWaitWithoutAMember_AndGroupsAreNotCounted()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("phone").ConfigureAwait(true);
        _ = await this.ReceiveAsync(organization, account, "t", "m1", s_day.AddMinutes(1)).ConfigureAwait(true);
        _ = await this.ReceiveAsync(organization, account, "t", "m2", s_day.AddMinutes(4), isSelf: true).ConfigureAwait(true);
        Guid group = await this.ReceiveAsync(organization, account, "g", "g1", s_day.AddMinutes(5), kind: ChannelConversationKind.Group).ConfigureAwait(true);
        _ = await this.ReplyAsync(organization, group, MemberId.NewVersion7(), Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(1L, await this.WaitsAsync(organization).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_answered_wait WHERE organization_id = '{organization.Value}' AND member_id IS NULL;").ConfigureAwait(true));

        CareReport report = await this.ReportAsync(organization, 0, 1).ConfigureAwait(true);
        Assert.Equal((1, 1, 1, 1), (report.Totals.NewConversations, report.Totals.CustomerMessages, report.Totals.Replies, report.Totals.AnsweredWaits));
        Assert.Equal((1, 1, 0), (report.Now.Open, report.Now.Unassigned, report.Now.Waiting));
        Assert.Empty(report.Members);
    }

    [Fact]
    public async Task ALatePhoneReply_NeitherRecordsNorEndsANewerWait()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("late-reply").ConfigureAwait(true);
        MemberId an = await this.SeedMemberAsync(organization, "An").ConfigureAwait(true);
        Guid conversation = await this.ReceiveAsync(organization, account, "t", "m1", s_day.AddMinutes(1)).ConfigureAwait(true);
        _time.Now = s_day.AddMinutes(2);
        _ = await this.ReplyAsync(organization, conversation, an, Guid.CreateVersion7()).ConfigureAwait(true);
        _ = await this.ReceiveAsync(organization, account, "t", "m2", s_day.AddMinutes(60)).ConfigureAwait(true);

        _ = await this.ReceiveAsync(organization, account, "t", "p1", s_day.AddMinutes(3), isSelf: true).ConfigureAwait(true);

        Assert.Equal(1L, await this.WaitsAsync(organization).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>(
            $"SELECT count(*) FROM omni_conversation WHERE organization_id = '{organization.Value}' AND waiting_since = '2026-12-17T18:00:00Z' AND last_outbound_at = '2026-12-17T17:03:00Z';").ConfigureAwait(true));

        _time.Now = s_day.AddMinutes(65);
        _ = await this.ReplyAsync(organization, conversation, an, Guid.CreateVersion7()).ConfigureAwait(true);
        Assert.Equal(1L, await this.ScalarAsync<long>(
            $"SELECT count(*) FROM omni_answered_wait WHERE organization_id = '{organization.Value}' AND member_id = '{an.Value}' AND started_at = '2026-12-17T18:00:00Z' AND ended_at = '2026-12-17T18:05:00Z';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ACustomerMessageDeliveredAfterItsAnswer_RecordsNoWait()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("late-question").ConfigureAwait(true);
        MemberId an = await this.SeedMemberAsync(organization, "An").ConfigureAwait(true);
        Guid conversation = await this.ReceiveAsync(organization, account, "t", "m1", s_day.AddMinutes(1)).ConfigureAwait(true);
        _time.Now = s_day.AddMinutes(2);
        _ = await this.ReplyAsync(organization, conversation, an, Guid.CreateVersion7()).ConfigureAwait(true);

        _ = await this.ReceiveAsync(organization, account, "t", "m2", s_day.AddSeconds(90)).ConfigureAwait(true);
        _time.Now = s_day.AddMinutes(301);
        _ = await this.ReplyAsync(organization, conversation, an, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(1L, await this.WaitsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Report_HasExactFigures_AcrossADayBorder_AndFiltersByAccount()
    {
        (OrganizationId organization, Guid first) = await this.SeedAsync("numbers").ConfigureAwait(true);
        Guid second = await this.SeedAccountAsync(organization).ConfigureAwait(true);
        MemberId an = await this.SeedMemberAsync(organization, "An").ConfigureAwait(true);
        MemberId binh = await this.SeedMemberAsync(organization, "Binh").ConfigureAwait(true);

        // Day 1: waits of 2, 10 and 30 minutes on the first account; the last reply is one second before local midnight.
        await this.ExchangeAsync(organization, first, "a", an, s_day.AddHours(1), TimeSpan.FromMinutes(2)).ConfigureAwait(true);
        await this.ExchangeAsync(organization, first, "b", an, s_day.AddHours(2), TimeSpan.FromMinutes(10)).ConfigureAwait(true);
        await this.ExchangeAsync(organization, first, "c", binh, s_day.AddDays(1).AddMinutes(-30).AddSeconds(-1), TimeSpan.FromMinutes(30)).ConfigureAwait(true);

        // Day 2: a wait of 2 hours on the second account, answered exactly at local midnight, and one customer still waiting.
        await this.ExchangeAsync(organization, second, "d", binh, s_day.AddDays(1).AddHours(-2), TimeSpan.FromHours(2)).ConfigureAwait(true);
        _ = await this.ReceiveAsync(organization, second, "e", "waiting", s_day.AddDays(1).AddHours(3)).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY['{an.Value}']::uuid[] WHERE organization_id = '{organization.Value}' AND provider_thread_id = 'e';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET created_at = '2026-12-17T18:00:00Z' WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);

        CareReport report = await this.ReportAsync(organization, 0, 2).ConfigureAwait(true);

        Assert.Equal(new CareNow(5, 4, 1, s_day.AddDays(1).AddHours(3)), report.Now);
        Assert.Equal(new CareFigures(5, 5, 4, 4, 1_200_000, 5_580_000, 1, 2, 3), report.Totals);
        Assert.Equal([s_day, s_day.AddDays(1)], report.Days.Select(static d => d.StartUtc));
        Assert.Equal(new CareFigures(5, 4, 3, 3, 600_000, 1_560_000, 1, 2, 3), report.Days[0].Figures);
        // The message of the second account's long wait was received on day 1; its reply at midnight belongs to day 2.
        Assert.Equal(new CareFigures(0, 1, 1, 1, 7_200_000, 7_200_000, 0, 0, 0), report.Days[1].Figures);
        Assert.Equal(
            [
                new CareMember(an.Value, "An", false, 2, 2, 360_000, 1),
                new CareMember(binh.Value, "Binh", false, 2, 2, 4_500_000, 0),
            ],
            report.Members.OrderBy(static m => m.DisplayName, StringComparer.Ordinal));
        Assert.False(report.MembersTruncated);

        CareReport filtered = await this.ReportAsync(organization, 0, 2, second).ConfigureAwait(true);
        Assert.Equal(new CareFigures(2, 2, 1, 1, 7_200_000, 7_200_000, 0, 0, 0), filtered.Totals);
        Assert.Equal((2, 1, 1), (filtered.Now.Open, filtered.Now.Unassigned, filtered.Now.Waiting));

        CareReport empty = await this.ReportAsync(organization, 30, 7).ConfigureAwait(true);
        Assert.Equal(CareFigures.Empty, empty.Totals);
        Assert.Equal(7, empty.Days.Count);
        Assert.All(empty.Days, static d => Assert.Equal(CareFigures.Empty, d.Figures));

        CareReport cut = (await _reports.ReadAsync(organization, Period(0, 2), null, 1).ConfigureAwait(true))!;
        _ = Assert.Single(cut.Members);
        Assert.True(cut.MembersTruncated);
    }

    [Fact]
    public async Task AnotherOrganization_AndAnErasedMember()
    {
        (OrganizationId a, Guid accountA) = await this.SeedAsync("iso-a").ConfigureAwait(true);
        (OrganizationId b, Guid accountB) = await this.SeedAsync("iso-b").ConfigureAwait(true);
        MemberId an = await this.SeedMemberAsync(a, "An").ConfigureAwait(true);
        await this.ExchangeAsync(a, accountA, "a", an, s_day.AddHours(1), TimeSpan.FromMinutes(1)).ConfigureAwait(true);

        CareReport other = await this.ReportAsync(b, 0, 1).ConfigureAwait(true);
        Assert.Equal(CareFigures.Empty, other.Totals);
        Assert.Equal(new CareNow(0, 0, 0, null), other.Now);
        Assert.Empty(other.Members);
        Assert.Null(await _reports.ReadAsync(b, Period(0, 1), accountA, 200).ConfigureAwait(true));
        Assert.Null(await _reports.ReadAsync(a, Period(0, 1), accountB, 200).ConfigureAwait(true));

        await this.ExecAsync($"UPDATE member SET display_name = '', erased_at = now() WHERE organization_id = '{a.Value}' AND id = '{an.Value}';").ConfigureAwait(true);
        CareReport report = await this.ReportAsync(a, 0, 1).ConfigureAwait(true);
        CareMember erased = Assert.Single(report.Members);
        Assert.Equal((an.Value, string.Empty, true, 1), (erased.MemberId, erased.DisplayName, erased.IsErased, erased.AnsweredWaits));

        PostgresDataSubjectExportReader export = new(_runtime);
        DataSubjectExportAnsweredWait wait = Assert.Single(await export.ListExportAnsweredWaitsAsync(a, an).ConfigureAwait(true));
        Assert.Equal((s_day.AddHours(1), s_day.AddHours(1).AddMinutes(1)), (wait.StartedAt, wait.EndedAt));
        Assert.Equal(1, Assert.Single(await export.ListExportReplyCountsAsync(a, an).ConfigureAwait(true)).Replies);
        Assert.Empty(await export.ListExportAnsweredWaitsAsync(b, an).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_DeletesOnlyOldFigures_AndNothingUnderLegalHold()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("purge").ConfigureAwait(true);
        await this.ExchangeAsync(organization, account, "old", MemberId.NewVersion7(), s_day.AddDays(-401), TimeSpan.FromMinutes(1)).ConfigureAwait(true);
        await this.ExchangeAsync(organization, account, "new", MemberId.NewVersion7(), s_day, TimeSpan.FromMinutes(1)).ConfigureAwait(true);
        PostgresRetentionStore retention = new(_runtime, _time);

        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Value}';").ConfigureAwait(true);
        Assert.Equal(0, await retention.PurgeCareFiguresAsync(organization, s_day.AddDays(-400), 100).ConfigureAwait(true));
        await this.ExecAsync($"UPDATE organization SET legal_hold = false WHERE id = '{organization.Value}';").ConfigureAwait(true);

        // One wait, and the customer's and the member's counter.
        Assert.Equal(3, await retention.PurgeCareFiguresAsync(organization, s_day.AddDays(-400), 100).ConfigureAwait(true));
        Assert.Equal(1L, await this.WaitsAsync(organization).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_care_count WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    private static CareReportPeriod Period(int firstDay, int days)
    {
        long from = s_day.AddDays(firstDay).ToUnixTimeMilliseconds();
        Assert.True(CareReportPeriod.TryCreate(from, from + (long)TimeSpan.FromDays(days).TotalMilliseconds, Offset, out CareReportPeriod period));
        return period;
    }

    private async Task<CareReport> ReportAsync(OrganizationId organization, int firstDay, int days, Guid? account = null)
        => (await _reports.ReadAsync(organization, Period(firstDay, days), account, 200).ConfigureAwait(false))!;

    private async Task<Guid> ReceiveAsync(
        OrganizationId organization,
        Guid account,
        string thread,
        string providerMessageId,
        DateTimeOffset sentAt,
        bool isSelf = false,
        ChannelConversationKind kind = ChannelConversationKind.Direct)
    {
        _time.Now = sentAt;
        ApplyInboundResult result = await _inbound.ApplyInboundMessageAsync(organization, new InboundMessageInput
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = thread,
            DisplayName = "Customer",
            ProviderMessageId = providerMessageId,
            Body = "hi",
            SentAt = sentAt,
            IsSelf = isSelf,
            Kind = kind,
        }).ConfigureAwait(false);
        return result.ConversationId;
    }

    private Task<AppendOutboundResult?> ReplyAsync(OrganizationId organization, Guid conversation, MemberId member, Guid clientMessage)
        => _outbound.AppendOutboundMessageAsync(organization, conversation, clientMessage, member, "answer", null, null, false, []);

    private async Task ExchangeAsync(OrganizationId organization, Guid account, string thread, MemberId member, DateTimeOffset asked, TimeSpan wait)
    {
        Guid conversation = await this.ReceiveAsync(organization, account, thread, "q-" + thread, asked).ConfigureAwait(false);
        _time.Now = asked + wait;
        _ = await this.ReplyAsync(organization, conversation, member, Guid.CreateVersion7()).ConfigureAwait(false);
    }

    private async Task<(OrganizationId Organization, Guid Account)> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);").ConfigureAwait(false);
        return (organization, await this.SeedAccountAsync(organization).ConfigureAwait(false));
    }

    private async Task<Guid> SeedAccountAsync(OrganizationId organization)
    {
        Guid account = Guid.CreateVersion7();
        _ = await new PostgresChannelAccountStore(_runtime).UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return account;
    }

    private async Task<MemberId> SeedMemberAsync(OrganizationId organization, string name)
    {
        MemberId member = MemberId.NewVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', '{name}', 1, 1);").ConfigureAwait(false);
        return member;
    }

    private Task<long> WaitsAsync(OrganizationId organization)
        => this.ScalarAsync<long>($"SELECT count(*) FROM omni_answered_wait WHERE organization_id = '{organization.Value}';");

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand cmd = _admin.CreateCommand(sql);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        using NpgsqlCommand cmd = _admin.CreateCommand(sql);
        return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    // Exchanges are seeded out of order, which FakeTimeProvider refuses.
    private sealed class SettableTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = s_day;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
