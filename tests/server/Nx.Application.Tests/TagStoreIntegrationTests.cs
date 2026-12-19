// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Tags;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class TagStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresTagStore? _tags;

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
        _tags = new PostgresTagStore(_runtimeDataSource);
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
    public async Task Upsert_FoldedNameIsUniqueAmongActiveTags_AndArchivingFreesTheName()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("tags").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();

        TagUpsertResult created = await _tags!.UpsertAsync(organization, Guid.Empty, "Khách VIP", 0xFFFF0000, by, 200, At(0)).ConfigureAwait(true);
        Assert.Equal(TagWriteStatus.Ok, created.Status);
        Assert.Equal(0xFFFF0000u, created.Tag!.ColorArgb);

        Assert.Equal(TagWriteStatus.Conflict, (await _tags.UpsertAsync(organization, Guid.Empty, "khach vip", 1, by, 200, At(1)).ConfigureAwait(true)).Status);
        Assert.Equal(TagWriteStatus.Conflict, (await _tags.UpsertAsync(organization, Guid.Empty, "KHÁCH VIP", 1, by, 200, At(1)).ConfigureAwait(true)).Status);

        TagUpsertResult renamed = await _tags.UpsertAsync(organization, created.Tag.Id, "Khách thân thiết", 0xFF00FF00, by, 200, At(2)).ConfigureAwait(true);
        Assert.Equal("Khách thân thiết", renamed.Tag!.Name);
        Assert.Equal(TagWriteStatus.NotFound, (await _tags.UpsertAsync(organization, Guid.CreateVersion7(), "Ghost", 0, by, 200, At(2)).ConfigureAwait(true)).Status);

        Assert.Equal(TagWriteStatus.Ok, await _tags.SetArchivedAsync(organization, created.Tag.Id, true, 200, At(3)).ConfigureAwait(true));
        Assert.Empty(await _tags.ListAsync(organization, false).ConfigureAwait(true));
        Assert.True(Assert.Single(await _tags.ListAsync(organization, true).ConfigureAwait(true)).Archived);

        TagUpsertResult reused = await _tags.UpsertAsync(organization, Guid.Empty, "khach than thiet", 0, by, 200, At(4)).ConfigureAwait(true);
        Assert.Equal(TagWriteStatus.Ok, reused.Status);
        Assert.Equal(TagWriteStatus.Conflict, await _tags.SetArchivedAsync(organization, created.Tag.Id, false, 200, At(5)).ConfigureAwait(true));
        Assert.Equal(TagWriteStatus.NotFound, await _tags.SetArchivedAsync(organization, Guid.CreateVersion7(), true, 200, At(5)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Upsert_RespectsActiveTagLimit_AndReorderIsOneStatementAndAllOrNothing()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("order").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid a = (await _tags!.UpsertAsync(organization, Guid.Empty, "A", 0, by, 3, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid b = (await _tags.UpsertAsync(organization, Guid.Empty, "B", 0, by, 3, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid c = (await _tags.UpsertAsync(organization, Guid.Empty, "C", 0, by, 3, At(0)).ConfigureAwait(true)).Tag!.Id;
        Assert.Equal(TagWriteStatus.LimitReached, (await _tags.UpsertAsync(organization, Guid.Empty, "D", 0, by, 3, At(0)).ConfigureAwait(true)).Status);

        Assert.True(await _tags.ReorderAsync(organization, [c, a, b], At(1)).ConfigureAwait(true));
        Assert.Equal([c, a, b], [.. (await _tags.ListAsync(organization, false).ConfigureAwait(true)).Select(static t => t.Id)]);

        Assert.False(await _tags.ReorderAsync(organization, [b, a, Guid.CreateVersion7()], At(2)).ConfigureAwait(true));
        Assert.Equal([c, a, b], [.. (await _tags.ListAsync(organization, false).ConfigureAwait(true)).Select(static t => t.Id)]);
    }

    [Fact]
    public async Task ConversationTags_SetReplaces_BulkIsAtomic_AndArchivedTagsStayAttached()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("assign").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid a = (await _tags!.UpsertAsync(organization, Guid.Empty, "A", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid b = (await _tags.UpsertAsync(organization, Guid.Empty, "B", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid c1 = await this.NewConversationAsync(organization, "c1").ConfigureAwait(true);
        Guid c2 = await this.NewConversationAsync(organization, "c2").ConfigureAwait(true);

        Assert.True(await _tags.SetConversationTagsAsync(organization, c1, [a, b], by, At(1)).ConfigureAwait(true));
        Assert.True(await _tags.SetConversationTagsAsync(organization, c1, [b], by, At(2)).ConfigureAwait(true));
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> afterSet = await _tags.GetConversationTagIdsAsync(organization, [c1, c2]).ConfigureAwait(true);
        Assert.Equal([b], afterSet[c1]);
        Assert.False(afterSet.ContainsKey(c2));
        Assert.False(await _tags.SetConversationTagsAsync(organization, c1, [Guid.CreateVersion7()], by, At(3)).ConfigureAwait(true));
        Assert.False(await _tags.SetConversationTagsAsync(organization, Guid.CreateVersion7(), [a], by, At(3)).ConfigureAwait(true));

        IReadOnlyList<Guid>? changed = await _tags.BulkTagAsync(organization, [c1, c2], [a, b], [], by, At(4)).ConfigureAwait(true);
        Assert.Equal(2, changed!.Count);
        Assert.Empty((await _tags.BulkTagAsync(organization, [c1, c2], [a, b], [], by, At(5)).ConfigureAwait(true))!);
        Assert.Equal([c1, c2], [.. (await _tags.BulkTagAsync(organization, [c1, c2], [], [a], by, At(6)).ConfigureAwait(true))!.OrderBy(static id => id)]);

        // An unknown conversation or tag aborts the whole bulk operation.
        Assert.Null(await _tags.BulkTagAsync(organization, [c1, Guid.CreateVersion7()], [a], [], by, At(7)).ConfigureAwait(true));
        Assert.Null(await _tags.BulkTagAsync(organization, [c1, c2], [a, Guid.CreateVersion7()], [], by, At(7)).ConfigureAwait(true));
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> afterBulk = await _tags.GetConversationTagIdsAsync(organization, [c1, c2]).ConfigureAwait(true);
        Assert.Equal([b], afterBulk[c1]);
        Assert.Equal([b], afterBulk[c2]);

        Assert.Equal(TagWriteStatus.Ok, await _tags.SetArchivedAsync(organization, b, true, 200, At(8)).ConfigureAwait(true));
        Assert.Equal([b], (await _tags.GetConversationTagIdsAsync(organization, [c1]).ConfigureAwait(true))[c1]);
    }

    [Fact]
    public async Task ConversationSummaries_CarryTagIds_InListAndSingleLookups_AndStayOrganizationScoped()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("summary").ConfigureAwait(true);
        OrganizationId other = await this.SeedOrganizationAsync("summary-other").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        MemberId viewer = MemberId.NewVersion7();
        Guid a = (await _tags!.UpsertAsync(organization, Guid.Empty, "A", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid b = (await _tags.UpsertAsync(organization, Guid.Empty, "B", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid tagged = await this.NewConversationAsync(organization, "tagged").ConfigureAwait(true);
        Guid untagged = await this.NewConversationAsync(organization, "untagged").ConfigureAwait(true);
        _ = await this.NewConversationAsync(other, "foreign").ConfigureAwait(true);
        Assert.True(await _tags.SetConversationTagsAsync(organization, tagged, [a, b], by, At(1)).ConfigureAwait(true));

        IReadOnlyList<ConversationSummary> list = await _stores!.Conversations.ListConversationsForMemberAsync(organization, viewer, 50).ConfigureAwait(true);
        Assert.Equal(2, list.Count);
        Assert.Equal([.. new[] { a, b }.OrderBy(static id => id)], [.. list.Single(r => r.Conversation.Id == tagged).TagIds]);
        Assert.Empty(list.Single(r => r.Conversation.Id == untagged).TagIds);

        ConversationSummary? single = await _stores.Conversations.GetConversationSummaryAsync(organization, viewer, tagged).ConfigureAwait(true);
        Assert.Equal(2, single!.TagIds.Count);

        // Archiving a tag keeps it attached, so lists keep reporting it.
        Assert.Equal(TagWriteStatus.Ok, await _tags.SetArchivedAsync(organization, b, true, 200, At(2)).ConfigureAwait(true));
        Assert.Equal(2, (await _stores.Conversations.GetConversationSummaryAsync(organization, viewer, tagged).ConfigureAwait(true))!.TagIds.Count);
        _ = Assert.Single(await _stores.Conversations.ListConversationsForMemberAsync(other, viewer, 50).ConfigureAwait(true));
    }

    [Fact]
    public async Task Organizations_CannotSeeOrTouchEachOthersTags()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("tag-a").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("tag-b").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        Guid tagA = (await _tags!.UpsertAsync(organizationA, Guid.Empty, "VIP", 0, by, 200, At(0)).ConfigureAwait(true)).Tag!.Id;
        Guid conversationA = await this.NewConversationAsync(organizationA, "iso-a").ConfigureAwait(true);
        Guid conversationB = await this.NewConversationAsync(organizationB, "iso-b").ConfigureAwait(true);
        Assert.True(await _tags.SetConversationTagsAsync(organizationA, conversationA, [tagA], by, At(1)).ConfigureAwait(true));

        Assert.Empty(await _tags.ListAsync(organizationB, true).ConfigureAwait(true));
        Assert.Empty(await _tags.GetConversationTagIdsAsync(organizationB, [conversationA]).ConfigureAwait(true));
        Assert.False(await _tags.SetConversationTagsAsync(organizationB, conversationA, [tagA], by, At(2)).ConfigureAwait(true));
        Assert.False(await _tags.SetConversationTagsAsync(organizationB, conversationB, [tagA], by, At(2)).ConfigureAwait(true));
        Assert.Null(await _tags.BulkTagAsync(organizationB, [conversationB], [tagA], [], by, At(2)).ConfigureAwait(true));
        Assert.Equal(TagWriteStatus.NotFound, await _tags.SetArchivedAsync(organizationB, tagA, true, 200, At(2)).ConfigureAwait(true));
        Assert.False(await _tags.ReorderAsync(organizationB, [tagA], At(2)).ConfigureAwait(true));
        Assert.Equal(TagWriteStatus.NotFound, (await _tags.UpsertAsync(organizationB, tagA, "Hijack", 0, by, 200, At(2)).ConfigureAwait(true)).Status);
        Assert.Equal("VIP", Assert.Single(await _tags.ListAsync(organizationA, true).ConfigureAwait(true)).Name);
        Assert.Equal([tagA], (await _tags.GetConversationTagIdsAsync(organizationA, [conversationA]).ConfigureAwait(true))[conversationA]);
    }

    private async Task<Guid> NewConversationAsync(OrganizationId organization, string thread)
    {
        ChannelAccountRecord account = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        ApplyInboundResult result = await _stores.InboundMessages.ApplyInboundMessageAsync(
            organization,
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

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return organization;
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
}
