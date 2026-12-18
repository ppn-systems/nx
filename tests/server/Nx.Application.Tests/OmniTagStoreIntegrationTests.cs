// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Tags;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class OmniTagStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresOmniTagStore? _tags;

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
            MaxPoolSize = 100,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _tags = new PostgresOmniTagStore(_runtimeDataSource);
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
    public async Task Migration0006_AppliesTwice_Idempotent_WithForcedRls()
        => await this.Apply0006TwiceAndAssertForcedRlsAsync("omni_tag", "omni_conversation_tag").ConfigureAwait(true);

    [Fact]
    public async Task Upsert_FoldedNameIsUniqueAmongActiveTags_AndArchivingFreesTheName()
    {
        OrganizationId org = await this.SeedOrgAsync("tags").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();

        OmniTagUpsertResult created = await _tags!.UpsertAsync(org, Guid.Empty, "Khách VIP", 0xFFFF0000, by, 200, At(0)).ConfigureAwait(true);
        Assert.Equal(OmniTagWriteStatus.Ok, created.Status);
        Assert.Equal(0xFFFF0000u, created.Tag!.ColorArgb);

        Assert.Equal(OmniTagWriteStatus.Conflict, (await _tags.UpsertAsync(org, Guid.Empty, "khach vip", 1, by, 200, At(1)).ConfigureAwait(true)).Status);
        Assert.Equal(OmniTagWriteStatus.Conflict, (await _tags.UpsertAsync(org, Guid.Empty, "KHÁCH VIP", 1, by, 200, At(1)).ConfigureAwait(true)).Status);

        OmniTagUpsertResult renamed = await _tags.UpsertAsync(org, created.Tag.Id, "Khách thân thiết", 0xFF00FF00, by, 200, At(2)).ConfigureAwait(true);
        Assert.Equal("Khách thân thiết", renamed.Tag!.Name);
        Assert.Equal(OmniTagWriteStatus.NotFound, (await _tags.UpsertAsync(org, Guid.CreateVersion7(), "Ghost", 0, by, 200, At(2)).ConfigureAwait(true)).Status);

        Assert.Equal(OmniTagWriteStatus.Ok, await _tags.SetArchivedAsync(org, created.Tag.Id, true, 200, At(3)).ConfigureAwait(true));
        Assert.Empty(await _tags.ListAsync(org, false).ConfigureAwait(true));
        Assert.True(Assert.Single(await _tags.ListAsync(org, true).ConfigureAwait(true)).Archived);

        OmniTagUpsertResult reused = await _tags.UpsertAsync(org, Guid.Empty, "khach than thiet", 0, by, 200, At(4)).ConfigureAwait(true);
        Assert.Equal(OmniTagWriteStatus.Ok, reused.Status);
        Assert.Equal(OmniTagWriteStatus.Conflict, await _tags.SetArchivedAsync(org, created.Tag.Id, false, 200, At(5)).ConfigureAwait(true));
        Assert.Equal(OmniTagWriteStatus.NotFound, await _tags.SetArchivedAsync(org, Guid.CreateVersion7(), true, 200, At(5)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Upsert_RespectsActiveTagLimit_AndReorderIsOneStatementAndAllOrNothing()
    {
        OrganizationId org = await this.SeedOrgAsync("order").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid a = (await _tags!.UpsertAsync(org, Guid.Empty, "A", 0, by, 3, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid b = (await _tags.UpsertAsync(org, Guid.Empty, "B", 0, by, 3, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid c = (await _tags.UpsertAsync(org, Guid.Empty, "C", 0, by, 3, At(0)).ConfigureAwait(true)).Tag!.Id;
        Assert.Equal(OmniTagWriteStatus.LimitReached, (await _tags.UpsertAsync(org, Guid.Empty, "D", 0, by, 3, At(0)).ConfigureAwait(true)).Status);

        Assert.True(await _tags.ReorderAsync(org, [c, a, b], At(1)).ConfigureAwait(true));
        Assert.Equal([c, a, b], [.. (await _tags.ListAsync(org, false).ConfigureAwait(true)).Select(static t => t.Id)]);

        Assert.False(await _tags.ReorderAsync(org, [b, a, Guid.CreateVersion7()], At(2)).ConfigureAwait(true));
        Assert.Equal([c, a, b], [.. (await _tags.ListAsync(org, false).ConfigureAwait(true)).Select(static t => t.Id)]);
    }

    [Fact]
    public async Task ConversationTags_SetReplaces_BulkIsAtomic_AndArchivedTagsStayAttached()
    {
        OrganizationId org = await this.SeedOrgAsync("assign").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid a = (await _tags!.UpsertAsync(org, Guid.Empty, "A", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid b = (await _tags.UpsertAsync(org, Guid.Empty, "B", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid c1 = await this.NewConversationAsync(org, "c1").ConfigureAwait(true);
        Guid c2 = await this.NewConversationAsync(org, "c2").ConfigureAwait(true);

        Assert.True(await _tags.SetConversationTagsAsync(org, c1, [a, b], by, At(1)).ConfigureAwait(true));
        Assert.True(await _tags.SetConversationTagsAsync(org, c1, [b], by, At(2)).ConfigureAwait(true));
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> afterSet = await _tags.GetConversationTagIdsAsync(org, [c1, c2]).ConfigureAwait(true);
        Assert.Equal([b], afterSet[c1]);
        Assert.False(afterSet.ContainsKey(c2));
        Assert.False(await _tags.SetConversationTagsAsync(org, c1, [Guid.CreateVersion7()], by, At(3)).ConfigureAwait(true));
        Assert.False(await _tags.SetConversationTagsAsync(org, Guid.CreateVersion7(), [a], by, At(3)).ConfigureAwait(true));

        IReadOnlyList<Guid>? changed = await _tags.BulkTagAsync(org, [c1, c2], [a, b], [], by, At(4)).ConfigureAwait(true);
        Assert.Equal(2, changed!.Count);
        Assert.Empty((await _tags.BulkTagAsync(org, [c1, c2], [a, b], [], by, At(5)).ConfigureAwait(true))!);
        Assert.Equal([c1, c2], [.. (await _tags.BulkTagAsync(org, [c1, c2], [], [a], by, At(6)).ConfigureAwait(true))!.OrderBy(static id => id)]);

        // An unknown conversation or tag aborts the whole bulk operation.
        Assert.Null(await _tags.BulkTagAsync(org, [c1, Guid.CreateVersion7()], [a], [], by, At(7)).ConfigureAwait(true));
        Assert.Null(await _tags.BulkTagAsync(org, [c1, c2], [a, Guid.CreateVersion7()], [], by, At(7)).ConfigureAwait(true));
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> afterBulk = await _tags.GetConversationTagIdsAsync(org, [c1, c2]).ConfigureAwait(true);
        Assert.Equal([b], afterBulk[c1]);
        Assert.Equal([b], afterBulk[c2]);

        Assert.Equal(OmniTagWriteStatus.Ok, await _tags.SetArchivedAsync(org, b, true, 200, At(8)).ConfigureAwait(true));
        Assert.Equal([b], (await _tags.GetConversationTagIdsAsync(org, [c1]).ConfigureAwait(true))[c1]);
    }

    [Fact]
    public async Task ConversationSummaries_CarryTagIds_InListAndSingleLookups_AndStayOrgScoped()
    {
        OrganizationId org = await this.SeedOrgAsync("summary").ConfigureAwait(true);
        OrganizationId other = await this.SeedOrgAsync("summary-other").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        MemberId viewer = MemberId.NewVersion7();
        Guid a = (await _tags!.UpsertAsync(org, Guid.Empty, "A", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid b = (await _tags.UpsertAsync(org, Guid.Empty, "B", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid tagged = await this.NewConversationAsync(org, "tagged").ConfigureAwait(true);
        Guid untagged = await this.NewConversationAsync(org, "untagged").ConfigureAwait(true);
        _ = await this.NewConversationAsync(other, "foreign").ConfigureAwait(true);
        Assert.True(await _tags.SetConversationTagsAsync(org, tagged, [a, b], by, At(1)).ConfigureAwait(true));

        IReadOnlyList<OmniConversationSummary> list = await _stores!.Conversations.ListConversationsForMemberAsync(org, viewer, 50).ConfigureAwait(true);
        Assert.Equal(2, list.Count);
        Assert.Equal([.. new[] { a, b }.OrderBy(static id => id)], [.. list.Single(r => r.Conversation.Id == tagged).TagIds]);
        Assert.Empty(list.Single(r => r.Conversation.Id == untagged).TagIds);

        OmniConversationSummary? single = await _stores.Conversations.GetConversationSummaryAsync(org, viewer, tagged).ConfigureAwait(true);
        Assert.Equal(2, single!.TagIds.Count);

        // Archiving a tag keeps it attached, so lists keep reporting it.
        Assert.Equal(OmniTagWriteStatus.Ok, await _tags.SetArchivedAsync(org, b, true, 200, At(2)).ConfigureAwait(true));
        Assert.Equal(2, (await _stores.Conversations.GetConversationSummaryAsync(org, viewer, tagged).ConfigureAwait(true))!.TagIds.Count);
        _ = Assert.Single(await _stores.Conversations.ListConversationsForMemberAsync(other, viewer, 50).ConfigureAwait(true));
    }

    [Fact]
    public async Task Organizations_CannotSeeOrTouchEachOthersTags()
    {
        OrganizationId orgA = await this.SeedOrgAsync("tag-a").ConfigureAwait(true);
        OrganizationId orgB = await this.SeedOrgAsync("tag-b").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid tagA = (await _tags!.UpsertAsync(orgA, Guid.Empty, "VIP", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid conversationA = await this.NewConversationAsync(orgA, "iso-a").ConfigureAwait(true);
        Guid conversationB = await this.NewConversationAsync(orgB, "iso-b").ConfigureAwait(true);
        Assert.True(await _tags.SetConversationTagsAsync(orgA, conversationA, [tagA], by, At(1)).ConfigureAwait(true));

        Assert.Empty(await _tags.ListAsync(orgB, true).ConfigureAwait(true));
        Assert.Empty(await _tags.GetConversationTagIdsAsync(orgB, [conversationA]).ConfigureAwait(true));
        Assert.False(await _tags.SetConversationTagsAsync(orgB, conversationA, [tagA], by, At(2)).ConfigureAwait(true));
        Assert.False(await _tags.SetConversationTagsAsync(orgB, conversationB, [tagA], by, At(2)).ConfigureAwait(true));
        Assert.Null(await _tags.BulkTagAsync(orgB, [conversationB], [tagA], [], by, At(2)).ConfigureAwait(true));
        Assert.Equal(OmniTagWriteStatus.NotFound, await _tags.SetArchivedAsync(orgB, tagA, true, 200, At(2)).ConfigureAwait(true));
        Assert.False(await _tags.ReorderAsync(orgB, [tagA], At(2)).ConfigureAwait(true));
        Assert.Equal(OmniTagWriteStatus.NotFound, (await _tags.UpsertAsync(orgB, tagA, "Hijack", 0, by, 200, At(2)).ConfigureAwait(true)).Status);
        Assert.Equal("VIP", Assert.Single(await _tags.ListAsync(orgA, true).ConfigureAwait(true)).Name);
        Assert.Equal([tagA], (await _tags.GetConversationTagIdsAsync(orgA, [conversationA]).ConfigureAwait(true))[conversationA]);
    }

    private async Task<Guid> NewConversationAsync(OrganizationId org, string thread)
    {
        ChannelAccountRecord account = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        ApplyInboundResult result = await _stores.InboundMessages.ApplyInboundMessageAsync(
            org,
            new InboundMessageInput
            {
                ChannelAccountId = account.Id,
                ProviderThreadId = thread,
                ProviderUserId = "user-" + thread,
                DisplayName = "Nguyễn Văn A",
                ProviderMessageId = "msg-" + thread,
                Body = "xin chào",
                SentAt = At(0),
            }).ConfigureAwait(false);
        return result.ConversationId;
    }

    private static DateTimeOffset At(int minutes) => new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero).AddMinutes(minutes);

    private static string ReadMigration0006()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0006_omnichannel_tags_quick_replies.sql")
            ?? throw new InvalidOperationException("Missing 0006 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private async Task<OrganizationId> SeedOrgAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);
        return org;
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

    private async Task Apply0006TwiceAndAssertForcedRlsAsync(params string[] tables)
    {
        string sql = ReadMigration0006();
        for (int i = 0; i < 2; i++)
        {
            await this.ExecAsync(sql).ConfigureAwait(false);
        }

        foreach (string table in tables)
        {
            Assert.True(await this.ScalarAsync<bool>($"SELECT relforcerowsecurity FROM pg_class WHERE relname = '{table}';").ConfigureAwait(false), table);
        }
    }
}
