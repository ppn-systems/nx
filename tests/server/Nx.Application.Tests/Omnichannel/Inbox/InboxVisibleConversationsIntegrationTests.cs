// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

/// <summary>
/// PostgreSQL tests for <see cref="PostgresInboxQueryStore.ListVisibleConversationIdsAsync"/>: the set-based visibility
/// statement agrees with <see cref="VisibilityPolicy"/> and with the inbox rows, stays inside the organization, and costs
/// the same number of client-to-server turns for one id as for a hundred.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class InboxVisibleConversationsIntegrationTests : IAsyncLifetime
{
    private const int Repeats = 5;

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresOmnichannelTestStores _stores = null!;
    private PostgresInboxQueryStore _query = null!;
    private PostgresRoutingSettingsStore _routing = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _stores = new PostgresOmnichannelTestStores(_harness.Runtime);
        _query = new PostgresInboxQueryStore(_harness.Runtime);
        _routing = new PostgresRoutingSettingsStore(_harness.Runtime);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();
        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task ListVisible_MatrixOfModesAssigneesAndMembers_MatchesVisibilityPolicy()
    {
        Matrix m = await this.SeedMatrixAsync("matrix").ConfigureAwait(true);

        foreach (MemberId member in m.Members)
        {
            HashSet<Guid> expected = [.. m.Rows.Where(r => VisibilityPolicy.CanSee(r.Mode, false, r.Assignees, member.Value)).Select(static r => r.Id)];
            IReadOnlyList<Guid> actual = await _query.ListVisibleConversationIdsAsync(m.Organization, member, true, m.AllIds).ConfigureAwait(true);
            Assert.Equal(expected, [.. actual]);
            Assert.Equal(actual.Count, actual.Distinct().Count());

            IReadOnlyList<Guid> all = await _query.ListVisibleConversationIdsAsync(m.Organization, member, false, m.AllIds).ConfigureAwait(true);
            Assert.Equal(16, all.Count);
            Assert.Equal([.. m.AllIds.Order()], [.. all.Order()]);
        }
    }

    [Fact]
    public async Task ListVisible_AgreesWithGetRowsAndVisibilityMode_ForEveryMember()
    {
        Matrix m = await this.SeedMatrixAsync("parity").ConfigureAwait(true);

        foreach (MemberId member in m.Members)
        {
            HashSet<Guid> expected = [.. m.Rows.Where(r => VisibilityPolicy.CanSee(r.Mode, false, r.Assignees, member.Value)).Select(static r => r.Id)];
            IReadOnlyList<Guid> ids = await _query.ListVisibleConversationIdsAsync(m.Organization, member, true, m.AllIds).ConfigureAwait(true);
            Assert.Equal(expected, [.. ids]);

            IReadOnlyList<ConversationSummary> rows = await _query.GetRowsAsync(m.Organization, member, [.. ids]).ConfigureAwait(true);
            Assert.Equal([.. ids.Order()], [.. rows.Select(static r => r.Conversation.Id).Order()]);
        }
    }

    [Fact]
    public async Task ListVisible_UnknownIdsAndOtherOrganizationIds_AreIgnored()
    {
        Matrix a = await this.SeedMatrixAsync("iso-a").ConfigureAwait(true);
        Matrix b = await this.SeedMatrixAsync("iso-b").ConfigureAwait(true);
        Guid visibleA = a.Rows[0].Id;
        Guid ofB = b.Rows[0].Id;
        long before = await this.FingerprintAsync(a.Organization).ConfigureAwait(true);

        IReadOnlyList<Guid> mixed = await _query
            .ListVisibleConversationIdsAsync(a.Organization, a.Members[0], false, [visibleA, Guid.CreateVersion7(), ofB])
            .ConfigureAwait(true);
        Assert.Equal([visibleA], mixed);

        foreach (bool apply in new[] { true, false })
        {
            Assert.Empty(await _query.ListVisibleConversationIdsAsync(b.Organization, b.Members[0], apply, a.AllIds).ConfigureAwait(true));
        }

        Assert.Equal(before, await this.FingerprintAsync(a.Organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListVisible_EmptyList_ReturnsEmpty_AndMoreThanHundredIds_Throws()
    {
        Matrix m = await this.SeedMatrixAsync("bounds").ConfigureAwait(true);

        Assert.Empty(await _query.ListVisibleConversationIdsAsync(m.Organization, m.Members[0], true, []).ConfigureAwait(true));
        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _query.ListVisibleConversationIdsAsync(m.Organization, m.Members[0], true, [.. Enumerable.Range(0, 101).Select(static _ => Guid.CreateVersion7())]))
            .ConfigureAwait(true);
    }

    [Fact]
    public async Task ListVisible_HundredIds_CostsTheSameTurnsAsOneId_AndAsOneGetConversation()
    {
        Matrix m = await this.SeedMatrixAsync("turns").ConfigureAwait(true);
        PostgresInboxQueryStore relayedQuery = new(_relayed);
        PostgresConversationStore relayedConversations = new(_relayed);
        Guid[] hundred = [.. m.AllIds, .. Enumerable.Range(0, 84).Select(static _ => Guid.CreateVersion7())];
        Assert.Equal(100, hundred.Length);

        int one = await this.MeasureTurnsAsync(async () => _ = await relayedQuery.ListVisibleConversationIdsAsync(m.Organization, m.Members[0], true, [m.AllIds[0]]).ConfigureAwait(false)).ConfigureAwait(true);
        int many = await this.MeasureTurnsAsync(async () => _ = await relayedQuery.ListVisibleConversationIdsAsync(m.Organization, m.Members[0], true, hundred).ConfigureAwait(false)).ConfigureAwait(true);
        int get = await this.MeasureTurnsAsync(async () => _ = await relayedConversations.GetConversationAsync(m.Organization, m.AllIds[0]).ConfigureAwait(false)).ConfigureAwait(true);

        Assert.Equal(one, many);
        Assert.Equal(get, many);
    }

    private async Task<int> MeasureTurnsAsync(Func<Task> action)
    {
        await action().ConfigureAwait(false);
        int[] counts = new int[Repeats];
        for (int i = 0; i < Repeats; i++)
        {
            _relay.Reset();
            await action().ConfigureAwait(false);
            counts[i] = _relay.Turns;
        }

        Array.Sort(counts);
        return counts[Repeats / 2];
    }

    private async Task<long> FingerprintAsync(OrganizationId organization)
        => await _harness.AdminScalarAsync<long>(
            """
            SELECT (SELECT count(*) FROM omni_conversation WHERE organization_id = $1) * 1000
                 + (SELECT COALESCE(sum(cardinality(assignee_member_ids)), 0) FROM omni_conversation WHERE organization_id = $1)
                 + (SELECT COALESCE(sum(visibility), 0) FROM omni_routing_settings WHERE organization_id = $1) * 100000;
            """,
            organization.Value).ConfigureAwait(false);

    // One organization, four accounts (no settings row, All, AssignedAndUnassigned, AssignedOnly), four conversations each.
    private async Task<Matrix> SeedMatrixAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync(slug, 3).ConfigureAwait(false);
        MemberId m1 = members[0];
        MemberId m2 = members[1];
        VisibilityMode?[] modes = [null, VisibilityMode.All, VisibilityMode.AssignedAndUnassigned, VisibilityMode.AssignedOnly];
        List<Row> rows = [];
        foreach (VisibilityMode? mode in modes)
        {
            ChannelAccountRecord account = await _stores.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = "Zalo",
                State = ChannelAccountState.Active,
                CreatedByMemberId = m1,
            }).ConfigureAwait(false);
            if (mode is { } explicitMode)
            {
                _ = await _routing.SaveSettingsAsync(organization, new RoutingSettings { ChannelAccountId = account.Id, Visibility = explicitMode }, [], false, m1).ConfigureAwait(false);
            }

            Guid[][] assignees = [[], [m1.Value], [m2.Value], [m1.Value, m2.Value]];
            foreach (Guid[] assigned in assignees)
            {
                int n = ++_seq;
                ApplyInboundResult result = await _stores.InboundMessages.ApplyInboundMessageAsync(
                    organization,
                    new InboundMessageInput
                    {
                        ChannelAccountId = account.Id,
                        ProviderThreadId = "t" + n,
                        ProviderUserId = "u" + n,
                        DisplayName = "Khách " + n,
                        ProviderMessageId = "m" + n,
                        Body = "xin chào",
                        SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero).AddMinutes(n),
                    }).ConfigureAwait(false);
                if (assigned.Length > 0)
                {
                    Assert.NotNull(await _stores.Conversations.SetConversationAssigneesAsync(organization, result.ConversationId, assigned, MemberId.NewVersion7()).ConfigureAwait(false));
                }

                rows.Add(new Row(result.ConversationId, mode ?? VisibilityMode.All, assigned));
            }
        }

        return new Matrix(organization, members, rows, [.. rows.Select(static r => r.Id)]);
    }

    private sealed record Row(Guid Id, VisibilityMode Mode, Guid[] Assignees);

    private sealed record Matrix(OrganizationId Organization, List<MemberId> Members, List<Row> Rows, Guid[] AllIds);
}
