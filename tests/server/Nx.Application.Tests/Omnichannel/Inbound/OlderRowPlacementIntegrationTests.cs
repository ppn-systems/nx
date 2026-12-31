// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>Placement of provider rows older than everything stored: before the first row, with a non-positive <c>seq</c> and no derived effects.</summary>
[Trait("Category", "Integration")]
public sealed class OlderRowPlacementIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_t1 = new(2026, 12, 20, 8, 1, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_t2 = new(2026, 12, 20, 8, 2, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_t3 = new(2026, 12, 20, 8, 3, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_t4 = new(2026, 12, 20, 8, 4, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_t5 = new(2026, 12, 20, 8, 5, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);

        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        NpgsqlConnection conn = await _adminDataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                        CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                    END IF;
                END
                $$;
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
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
    public async Task OlderRows_AreStoredBeforeTheFirstRow_WithNonPositiveSeq_AndNoDerivedEffects()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("older-a").ConfigureAwait(true);
        ApplyInboundResult r3 = await this.ApplyAsync(organization, account, "m3", s_t3).ConfigureAwait(true);
        ApplyInboundResult r4 = await this.ApplyAsync(organization, account, "m4", s_t4).ConfigureAwait(true);
        ApplyInboundResult r5 = await this.ApplyAsync(organization, account, "m5", s_t5).ConfigureAwait(true);
        Assert.Equal([1L, 2L, 3L], [r3.Seq, r4.Seq, r5.Seq]);
        ConversationRecord before = (await _stores!.Conversations.GetConversationAsync(organization, r3.ConversationId).ConfigureAwait(true))!;

        // Enqueue order newest first: each older row is stored below the one before it.
        ApplyInboundResult r2 = await this.ApplyAsync(organization, account, "m2", s_t2).ConfigureAwait(true);
        ApplyInboundResult r1 = await this.ApplyAsync(organization, account, "m1", s_t1).ConfigureAwait(true);

        Assert.True(r2.Created);
        Assert.Equal(InboundPlacement.Prepended, r2.Placement);
        Assert.Equal(-1, r2.Seq);
        Assert.Equal(InboundPlacement.Prepended, r1.Placement);
        Assert.Equal(-2, r1.Seq);
        Assert.Equal(InboundPlacement.Appended, r5.Placement);

        IReadOnlyList<ChannelMessageRecord> forward = await _stores.Messages.GetOlderMessagesAsync(organization, r3.ConversationId, long.MaxValue, 50, default).ConfigureAwait(true);
        Assert.Equal([-2L, -1L, 1L, 2L, 3L], forward.Select(static m => m.Seq));

        IReadOnlyList<ChannelMessageRecord> older = await _stores.Messages.GetOlderMessagesAsync(organization, r3.ConversationId, 1, 10, default).ConfigureAwait(true);
        Assert.Equal([-2L, -1L], older.Select(static m => m.Seq));
        Assert.Equal([s_t1, s_t2], older.Select(static m => m.CreatedAt.ToUniversalTime()));

        ConversationRecord after = (await _stores.Conversations.GetConversationAsync(organization, r3.ConversationId).ConfigureAwait(true))!;
        Assert.Equal(before.LastSeq, after.LastSeq);
        Assert.Equal(before.WaitingSince, after.WaitingSince);
        Assert.Equal(before.LastInboundAt, after.LastInboundAt);
        Assert.Equal(before.LastMessageAt, after.LastMessageAt);

        ProviderMessageAnchor? anchor = await _stores.Messages.GetOldestProviderMessageAnchorAsync(organization, r3.ConversationId, default).ConfigureAwait(true);
        Assert.Equal("m1", anchor?.ProviderMessageId);

        ApplyInboundResult replay = await this.ApplyAsync(organization, account, "m2", s_t2).ConfigureAwait(true);
        Assert.False(replay.Created);
        Assert.Equal(-1, replay.Seq);
        long rows = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        Assert.Equal(5, rows);
    }

    [Fact]
    public async Task OlderRowOfAnotherOrganizationsConversation_IsNotFound()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("older-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("older-iso-b").ConfigureAwait(true);
        ApplyInboundResult first = await this.ApplyAsync(organizationA, accountA, "m3", s_t3).ConfigureAwait(true);
        _ = await this.ApplyAsync(organizationA, accountA, "m2", s_t2).ConfigureAwait(true);

        IReadOnlyList<ChannelMessageRecord> asB = await _stores!.Messages.GetOlderMessagesAsync(organizationB, first.ConversationId, 5, 10, default).ConfigureAwait(true);
        ProviderMessageAnchor? anchorAsB = await _stores.Messages.GetOldestProviderMessageAnchorAsync(organizationB, first.ConversationId, default).ConfigureAwait(true);

        Assert.Empty(asB);
        Assert.Null(anchorAsB);
        Assert.NotEmpty(await _stores.Messages.GetOlderMessagesAsync(organizationA, first.ConversationId, 5, 10, default).ConfigureAwait(true));
    }

    private Task<ApplyInboundResult> ApplyAsync(OrganizationId organization, Guid account, string providerMessageId, DateTimeOffset sentAt)
        => _stores!.InboundMessages.ApplyInboundMessageAsync(
            organization,
            new InboundMessageInput
            {
                ChannelAccountId = account,
                ProviderThreadId = "g-1",
                ProviderUserId = GroupIdentityKey.For("g-1"),
                DisplayName = "Nhóm bán hàng",
                ProviderMessageId = providerMessageId,
                Body = "nội dung " + providerMessageId,
                SentAt = sentAt,
                Kind = ChannelConversationKind.Group,
                GroupMemberCount = 5,
                SenderProviderUserId = "u-7",
                SenderDisplayName = "Lan",
            });

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (organization, accountId);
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
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }
}
