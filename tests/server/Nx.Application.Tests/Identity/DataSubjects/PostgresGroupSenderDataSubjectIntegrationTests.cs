// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

[Trait("Category", "Integration")]
public sealed class PostgresGroupSenderDataSubjectIntegrationTests : IAsyncLifetime
{
    private const string ProviderId = "90123456789";
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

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
    public async Task Migration_AddsColumnsAndConstraint()
    {
        await SqlMigrationRunner.MigrateAsync(_adminDataSource!).ConfigureAwait(true);

        Assert.Equal(2L, await this.ScalarAsync<long>("SELECT count(*) FROM information_schema.columns WHERE table_name = 'data_subject_request' AND column_name IN ('subject_channel_account_id', 'subject_provider_user_id')").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM pg_constraint WHERE conname = 'fk_dsr_channel_account'").ConfigureAwait(true));
        Assert.Contains("kind = ANY (ARRAY[4, 5])", await this.ScalarAsync<string>("SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_dsr_subject'").ConfigureAwait(true), StringComparison.Ordinal);
        Assert.Contains("subject_provider_user_id", await this.ScalarAsync<string>("SELECT indexdef FROM pg_indexes WHERE indexname = 'ux_dsr_active'").ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Insert_GroupSenderRequest_IsIdempotentPerSender()
    {
        Seed seed = await this.SeedAsync("gs-idem").ConfigureAwait(true);
        PostgresDataSubjectStores ds = seed.Stores.DataSubjects;

        (Guid first, bool created1) = await ds.Requests.InsertAsync(seed.Request(DataSubjectRequestKind.GroupSenderErasure, ProviderId), null).ConfigureAwait(true);
        (Guid again, bool created2) = await ds.Requests.InsertAsync(seed.Request(DataSubjectRequestKind.GroupSenderErasure, ProviderId), null).ConfigureAwait(true);
        (Guid otherSender, bool created3) = await ds.Requests.InsertAsync(seed.Request(DataSubjectRequestKind.GroupSenderErasure, "someone-else"), null).ConfigureAwait(true);
        (Guid otherKind, bool created4) = await ds.Requests.InsertAsync(seed.Request(DataSubjectRequestKind.GroupSenderExport, ProviderId), null).ConfigureAwait(true);

        Assert.True(created1);
        Assert.False(created2);
        Assert.Equal(first, again);
        Assert.True(created3);
        Assert.True(created4);
        Assert.Equal(3, new HashSet<Guid> { first, otherSender, otherKind }.Count);
        DataSubjectRequest? stored = await ds.Requests.GetAsync(seed.Organization, first).ConfigureAwait(true);
        Assert.Equal(ProviderId, stored!.SubjectProviderUserId);
        Assert.Equal(seed.Account, stored.SubjectChannelAccountId);
    }

    [Fact]
    public async Task Insert_MemberRequestWithAccountId_ViolatesCheck()
    {
        Seed seed = await this.SeedAsync("gs-check").ConfigureAwait(true);
        DataSubjectRequest invalid = seed.Request(DataSubjectRequestKind.Export, null) with { SubjectMemberId = seed.Member, SubjectChannelAccountId = seed.Account };

        _ = await Assert.ThrowsAsync<PostgresException>(() => seed.Stores.DataSubjects.Requests.InsertAsync(invalid, null)).ConfigureAwait(true);
    }

    [Fact]
    public async Task State_ExistsOnlyForGroupConversationsOfThatAccount()
    {
        Seed seed = await this.SeedAsync("gs-state").ConfigureAwait(true);
        Guid direct = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: false, "direct-1").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, direct, 1, ProviderId, "Name", "direct only").ConfigureAwait(true);
        PostgresDataSubjectStateReader state = seed.Stores.DataSubjects.State;

        Assert.False((await state.GetGroupSenderStateAsync(seed.Organization, seed.Account, ProviderId).ConfigureAwait(true)).Exists);

        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "group-1").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 1, ProviderId, "Name", "in group").ConfigureAwait(true);

        DataSubjectState found = await state.GetGroupSenderStateAsync(seed.Organization, seed.Account, ProviderId).ConfigureAwait(true);
        Assert.True(found.Exists);
        Assert.False(found.Erased);
        Assert.False(found.IsLastActiveOwner);
        Assert.False((await state.GetGroupSenderStateAsync(seed.Organization, Guid.CreateVersion7(), ProviderId).ConfigureAwait(true)).Exists);
        Assert.False((await state.GetGroupSenderStateAsync(seed.Organization, seed.Account, "nobody").ConfigureAwait(true)).Exists);
    }

    [Fact]
    public async Task Export_ReturnsOnlyThatSendersGroupMessages_IncludingRecalled()
    {
        Seed seed = await this.SeedAsync("gs-export").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "group-1").ConfigureAwait(true);
        Guid direct = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: false, "direct-1").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 1, ProviderId, "Name", "one").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 2, ProviderId, "Name", "two (recalled)").ConfigureAwait(true);
        await this.ExecAsync("UPDATE omni_message SET recalled_at = now() WHERE conversation_id = @c AND seq = 2", ("c", group)).ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 3, "another", "Other", "not mine").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, direct, 1, ProviderId, "Name", "direct").ConfigureAwait(true);
        await this.ExecAsync("UPDATE omni_message SET attachment_removed_at = now() WHERE conversation_id = @c AND seq = 1", ("c", group)).ConfigureAwait(true);
        Guid otherAccount = await this.AddAccountAsync(seed.Organization, seed.Member).ConfigureAwait(true);
        Guid elsewhere = await this.AddConversationAsync(seed.Organization, otherAccount, seed.Contact, isGroup: true, "group-2").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, elsewhere, 4, ProviderId, "Name", "other account").ConfigureAwait(true);

        IReadOnlyList<DataSubjectExportGroupMessage> all = await seed.Stores.DataSubjects.Exports
            .ListGroupSenderMessagesAsync(seed.Organization, seed.Account, ProviderId, DateTimeOffset.MinValue, Guid.Empty, 10).ConfigureAwait(true);
        IReadOnlyList<DataSubjectExportGroupMessage> page = await seed.Stores.DataSubjects.Exports
            .ListGroupSenderMessagesAsync(seed.Organization, seed.Account, ProviderId, all[0].CreatedAt, all[0].MessageId, 10).ConfigureAwait(true);

        Assert.Equal(["one", "two (recalled)"], [.. all.Select(static m => m.Body)]);
        Assert.Null(all[0].RecalledAt);
        _ = Assert.NotNull(all[0].AttachmentRemovedAt);
        Assert.Null(all[1].AttachmentRemovedAt);
        Assert.True(all[1].RecalledAt is not null);
        Assert.Equal("Name", all[0].SenderDisplayName);
        Assert.Equal("two (recalled)", Assert.Single(page).Body);
    }

    [Fact]
    public async Task Anonymise_ReplacesIdAndName_KeepsBodyAndAttachment()
    {
        Seed seed = await this.SeedAsync("gs-anon").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "group-1").ConfigureAwait(true);
        Guid media = Guid.CreateVersion7();
        await this.AddMessageAsync(seed.Organization, group, 1, ProviderId, "Nguyen Van Test", "kept body").ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, NULL, 5, 'k/gs', 'f.jpg', 'image/jpeg', 5, 2, now())",
            ("o", seed.Organization.Value),
            ("i", media)).ConfigureAwait(true);
        await this.ExecAsync(
            "UPDATE omni_message SET attachment_object_id = @m, attachment_file_name = 'f.jpg', attachment_content_type = 'image/jpeg', attachment_size_bytes = 5 WHERE conversation_id = @c AND seq = 1",
            ("m", media),
            ("c", group)).ConfigureAwait(true);

        int changed = await seed.Stores.DataSubjects.Erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:abc", 100).ConfigureAwait(true);

        Assert.Equal(1, changed);
        Assert.True(await this.ScalarAsync<bool>("SELECT sender_provider_user_id = 'erased-sender:abc' AND sender_display_name IS NULL AND body = 'kept body' AND attachment_object_id = @m AND attachment_file_name = 'f.jpg' FROM omni_message WHERE conversation_id = @c AND seq = 1", ("m", media), ("c", group)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Anonymise_OtherOrganizationsSameProviderIdUntouched()
    {
        Seed a = await this.SeedAsync("gs-iso-a").ConfigureAwait(true);
        Seed b = await this.SeedAsync("gs-iso-b").ConfigureAwait(true);
        Guid groupA = await this.AddConversationAsync(a.Organization, a.Account, a.Contact, isGroup: true, "g").ConfigureAwait(true);
        Guid groupB = await this.AddConversationAsync(b.Organization, b.Account, b.Contact, isGroup: true, "g").ConfigureAwait(true);
        await this.AddMessageAsync(a.Organization, groupA, 1, ProviderId, "Name", "a").ConfigureAwait(true);
        await this.AddMessageAsync(b.Organization, groupB, 1, ProviderId, "Name", "b").ConfigureAwait(true);

        // Organization A also names organization B's account: still nothing of B changes.
        _ = await a.Stores.DataSubjects.Erasure.AnonymiseGroupSenderBatchAsync(a.Organization, a.Account, ProviderId, "erased-sender:a", 100).ConfigureAwait(true);
        int crossed = await a.Stores.DataSubjects.Erasure.AnonymiseGroupSenderBatchAsync(a.Organization, b.Account, ProviderId, "erased-sender:x", 100).ConfigureAwait(true);

        Assert.Equal(0, crossed);
        Assert.Equal("erased-sender:a", await this.ScalarAsync<string>("SELECT sender_provider_user_id FROM omni_message WHERE conversation_id = @c", ("c", groupA)).ConfigureAwait(true));
        Assert.Equal(ProviderId, await this.ScalarAsync<string>("SELECT sender_provider_user_id FROM omni_message WHERE conversation_id = @c", ("c", groupB)).ConfigureAwait(true));
        Assert.False((await a.Stores.DataSubjects.State.GetGroupSenderStateAsync(a.Organization, b.Account, ProviderId).ConfigureAwait(true)).Exists);
    }

    [Fact]
    public async Task Anonymise_DoesNotTouchDirectConversationOrOtherAccount()
    {
        Seed seed = await this.SeedAsync("gs-scope").ConfigureAwait(true);
        Guid otherAccount = await this.AddAccountAsync(seed.Organization, seed.Member).ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "g").ConfigureAwait(true);
        Guid direct = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: false, "d").ConfigureAwait(true);
        Guid elsewhere = await this.AddConversationAsync(seed.Organization, otherAccount, seed.Contact, isGroup: true, "g2").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 1, ProviderId, "Name", "group").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, direct, 1, ProviderId, "Name", "direct").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, elsewhere, 1, ProviderId, "Name", "elsewhere").ConfigureAwait(true);

        int changed = await seed.Stores.DataSubjects.Erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:t", 100).ConfigureAwait(true);

        Assert.Equal(1, changed);
        Assert.Equal(2L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message WHERE sender_provider_user_id = @p AND sender_display_name = 'Name'", ("p", ProviderId)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Anonymise_IsBatched_AndIdempotent()
    {
        Seed seed = await this.SeedAsync("gs-batch").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "g").ConfigureAwait(true);
        for (int i = 1; i <= 5; i++)
        {
            await this.AddMessageAsync(seed.Organization, group, i, ProviderId, "Name", "m" + i).ConfigureAwait(true);
        }

        PostgresDataSubjectErasureStore erasure = seed.Stores.DataSubjects.Erasure;
        int first = await erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:t", 2).ConfigureAwait(true);
        int second = await erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:t", 2).ConfigureAwait(true);
        int third = await erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:t", 2).ConfigureAwait(true);
        int again = await erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:t", 2).ConfigureAwait(true);

        Assert.Equal([2, 2, 1, 0], [first, second, third, again]);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message WHERE sender_provider_user_id = @p", ("p", ProviderId)).ConfigureAwait(true));
        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:t", 0)).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnonymiseMentions_RewritesTheSubjectsMentions_NotAnotherOrganizations_AndIsIdempotent()
    {
        Seed a = await this.SeedAsync("gs-mention-a").ConfigureAwait(true);
        Seed b = await this.SeedAsync("gs-mention-b").ConfigureAwait(true);
        Guid groupA = await this.AddConversationAsync(a.Organization, a.Account, a.Contact, isGroup: true, "g").ConfigureAwait(true);
        Guid groupB = await this.AddConversationAsync(b.Organization, b.Account, b.Contact, isGroup: true, "g").ConfigureAwait(true);
        await this.AddMessageAsync(a.Organization, groupA, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMessageAsync(a.Organization, groupA, 2, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMessageAsync(b.Organization, groupB, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMentionAsync(a.Organization, groupA, 1, 0, ProviderId).ConfigureAwait(true);
        await this.AddMentionAsync(a.Organization, groupA, 2, 0, ProviderId).ConfigureAwait(true);
        await this.AddMentionAsync(a.Organization, groupA, 2, 1, "another-user").ConfigureAwait(true);
        await this.AddMentionAsync(b.Organization, groupB, 1, 0, ProviderId).ConfigureAwait(true);

        PostgresDataSubjectErasureStore erasure = a.Stores.DataSubjects.Erasure;
        int first = await erasure.AnonymiseGroupMentionBatchAsync(a.Organization, a.Account, ProviderId, "erased-sender:m", 1, CancellationToken.None).ConfigureAwait(true);
        int second = await erasure.AnonymiseGroupMentionBatchAsync(a.Organization, a.Account, ProviderId, "erased-sender:m", 1, CancellationToken.None).ConfigureAwait(true);
        int again = await erasure.AnonymiseGroupMentionBatchAsync(a.Organization, a.Account, ProviderId, "erased-sender:m", 1, CancellationToken.None).ConfigureAwait(true);
        int crossed = await erasure.AnonymiseGroupMentionBatchAsync(a.Organization, b.Account, ProviderId, "erased-sender:x", 10, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([1, 1, 0, 0], [first, second, again, crossed]);
        Assert.Equal(2L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message_mention WHERE organization_id = @o AND provider_user_id = 'erased-sender:m'", ("o", a.Organization.Value)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message_mention WHERE organization_id = @o AND provider_user_id = 'another-user'", ("o", a.Organization.Value)).ConfigureAwait(true));
        Assert.Equal(ProviderId, await this.ScalarAsync<string>("SELECT provider_user_id FROM omni_message_mention WHERE organization_id = @o", ("o", b.Organization.Value)).ConfigureAwait(true));
    }

    [Fact]
    public async Task AnonymiseMentions_DirectConversationAndBodies_AreUntouched()
    {
        Seed seed = await this.SeedAsync("gs-mention-scope").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "g").ConfigureAwait(true);
        Guid direct = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: false, "d").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, direct, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMentionAsync(seed.Organization, group, 1, 0, ProviderId).ConfigureAwait(true);
        await this.AddMentionAsync(seed.Organization, direct, 1, 0, ProviderId).ConfigureAwait(true);
        Guid otherAccount = await this.AddAccountAsync(seed.Organization, seed.Member).ConfigureAwait(true);
        Guid elsewhere = await this.AddConversationAsync(seed.Organization, otherAccount, seed.Contact, isGroup: true, "g2").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, elsewhere, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMentionAsync(seed.Organization, elsewhere, 1, 0, ProviderId).ConfigureAwait(true);

        int changed = await seed.Stores.DataSubjects.Erasure.AnonymiseGroupMentionBatchAsync(seed.Organization, seed.Account, ProviderId, "erased-sender:m", 10, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, changed);
        Assert.Equal(ProviderId, await this.ScalarAsync<string>("SELECT provider_user_id FROM omni_message_mention WHERE conversation_id = @c", ("c", direct)).ConfigureAwait(true));
        Assert.Equal(ProviderId, await this.ScalarAsync<string>("SELECT provider_user_id FROM omni_message_mention WHERE conversation_id = @c", ("c", elsewhere)).ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message WHERE organization_id = @o AND body = '@x'", ("o", seed.Organization.Value)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListMentions_ReturnsIdsAndOffsetsOfTheSubjectOnly()
    {
        Seed seed = await this.SeedAsync("gs-mention-list").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "g").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMentionAsync(seed.Organization, group, 1, 0, ProviderId).ConfigureAwait(true);
        await this.AddMentionAsync(seed.Organization, group, 1, 1, "another-user").ConfigureAwait(true);
        Guid direct = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: false, "d").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, direct, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMentionAsync(seed.Organization, direct, 1, 0, ProviderId).ConfigureAwait(true);
        Guid otherAccount = await this.AddAccountAsync(seed.Organization, seed.Member).ConfigureAwait(true);
        Guid elsewhere = await this.AddConversationAsync(seed.Organization, otherAccount, seed.Contact, isGroup: true, "g2").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, elsewhere, 1, "someone", "Name", "@x").ConfigureAwait(true);
        await this.AddMentionAsync(seed.Organization, elsewhere, 1, 0, ProviderId).ConfigureAwait(true);

        IReadOnlyList<DataSubjectExportGroupMention> rows = await seed.Stores.DataSubjects.Exports
            .ListGroupMentionsAsync(seed.Organization, seed.Account, ProviderId, Guid.Empty, -1, 10, CancellationToken.None).ConfigureAwait(true);

        DataSubjectExportGroupMention row = Assert.Single(rows);
        Assert.Equal(group, row.ConversationId);
        Assert.Equal(1L, row.Seq);
        Assert.Equal((short)0, row.Ordinal);
        Assert.Equal(2, row.Length);
    }

    [Fact]
    public async Task SaveRequest_Terminal_NullsProviderId()
    {
        Seed seed = await this.SeedAsync("gs-null").ConfigureAwait(true);
        PostgresDataSubjectRequestStore requests = seed.Stores.DataSubjects.Requests;
        DataSubjectRequest request = seed.Request(DataSubjectRequestKind.GroupSenderErasure, ProviderId);
        _ = await requests.InsertAsync(request, null).ConfigureAwait(true);

        // A non-terminal save (phase advance) keeps the id so the run can resume.
        _ = await requests.SaveAsync(request with { Status = DataSubjectRequestStatus.Running, Phase = 1 }, null).ConfigureAwait(true);
        Assert.Equal(ProviderId, (await requests.GetAsync(seed.Organization, request.Id).ConfigureAwait(true))!.SubjectProviderUserId);

        // A completed erasure keeps the id so that the journal can repeat it, until the window ends.
        _ = await requests.SaveAsync(request with { Status = DataSubjectRequestStatus.Completed, Phase = 4, CompletedAt = s_now }, null).ConfigureAwait(true);
        Assert.Equal(ProviderId, (await requests.GetAsync(seed.Organization, request.Id).ConfigureAwait(true))!.SubjectProviderUserId);
        await requests.ClearReplayIdentifiersAsync(seed.Organization, s_now.AddSeconds(-1)).ConfigureAwait(true);
        Assert.Equal(ProviderId, (await requests.GetAsync(seed.Organization, request.Id).ConfigureAwait(true))!.SubjectProviderUserId);
        await requests.ClearReplayIdentifiersAsync(seed.Organization, s_now).ConfigureAwait(true);
        Assert.Null((await requests.GetAsync(seed.Organization, request.Id).ConfigureAwait(true))!.SubjectProviderUserId);

        DataSubjectRequest blocked = seed.Request(DataSubjectRequestKind.GroupSenderErasure, "blocked-sender");
        _ = await requests.InsertAsync(blocked, null).ConfigureAwait(true);
        _ = await requests.SaveAsync(blocked with { Status = DataSubjectRequestStatus.Blocked }, null).ConfigureAwait(true);
        Assert.Null((await requests.GetAsync(seed.Organization, blocked.Id).ConfigureAwait(true))!.SubjectProviderUserId);
    }

    [Fact]
    public async Task ListExpiredExports_IncludesGroupSenderExport()
    {
        Seed seed = await this.SeedAsync("gs-expire").ConfigureAwait(true);
        PostgresDataSubjectRequestStore requests = seed.Stores.DataSubjects.Requests;
        DataSubjectRequest request = seed.Request(DataSubjectRequestKind.GroupSenderExport, ProviderId);
        _ = await requests.InsertAsync(request, null).ConfigureAwait(true);
        _ = await requests.SaveAsync(request with { Status = DataSubjectRequestStatus.Completed, Phase = 4, CompletedAt = s_now, ExpiresAt = s_now.AddDays(7) }, null).ConfigureAwait(true);

        IReadOnlyList<DataSubjectRequest> expired = await requests.ListExpiredExportsAsync(seed.Organization, s_now.AddDays(8), 10).ConfigureAwait(true);

        Assert.Equal(request.Id, Assert.Single(expired).Id);
    }

    [Fact]
    public async Task Rls_OrganizationAHasNoViewOfOrganizationBRequests()
    {
        Seed a = await this.SeedAsync("gs-rls-a").ConfigureAwait(true);
        Seed b = await this.SeedAsync("gs-rls-b").ConfigureAwait(true);
        DataSubjectRequest request = b.Request(DataSubjectRequestKind.GroupSenderErasure, ProviderId);
        _ = await b.Stores.DataSubjects.Requests.InsertAsync(request, null).ConfigureAwait(true);

        Assert.Null(await a.Stores.DataSubjects.Requests.GetAsync(a.Organization, request.Id).ConfigureAwait(true));
        Assert.Empty(await a.Stores.DataSubjects.Requests.ListAsync(a.Organization, 10, Guid.Empty).ConfigureAwait(true));
        Assert.Equal(ProviderId, (await b.Stores.DataSubjects.Requests.GetAsync(b.Organization, request.Id).ConfigureAwait(true))!.SubjectProviderUserId);
    }

    private async Task<Seed> SeedAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{slug}@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(roles[2].Id, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(s_now),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).ConfigureAwait(false);

        Guid account = await this.AddAccountAsync(organization, member).ConfigureAwait(false);
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO omni_contact (organization_id, id, display_name) VALUES (@o, @c, 'Placeholder')", ("o", organization.Value), ("c", contact)).ConfigureAwait(false);
        return new Seed(store, organization, member, account, contact);
    }

    private async Task<Guid> AddAccountAsync(OrganizationId organization, MemberId member)
    {
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES (@o, @a, 1, 'Zalo', 2, @m)",
            ("o", organization.Value),
            ("a", account),
            ("m", member.Value)).ConfigureAwait(false);
        return account;
    }

    private async Task<Guid> AddConversationAsync(OrganizationId organization, Guid account, Guid contact, bool isGroup, string thread)
    {
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES (@o, @v, @a, @c, @t, 1, @k)",
            ("o", organization.Value),
            ("v", conversation),
            ("a", account),
            ("c", contact),
            ("t", thread),
            ("k", (short)(isGroup ? 1 : 0))).ConfigureAwait(false);
        return conversation;
    }

    private Task AddMessageAsync(OrganizationId organization, Guid conversation, long seq, string providerUserId, string displayName, string body)
        => this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state, created_at, sender_provider_user_id, sender_display_name) VALUES (@o, @v, @s, @i, 1, @b, 2, now() + (@s || ' seconds')::interval, @p, @n)",
            ("o", organization.Value),
            ("v", conversation),
            ("s", seq),
            ("i", Guid.CreateVersion7()),
            ("b", body),
            ("p", providerUserId),
            ("n", displayName));

    private Task AddMentionAsync(OrganizationId organization, Guid conversation, long seq, short ordinal, string providerUserId)
        => this.ExecAsync(
            "INSERT INTO omni_message_mention (organization_id, conversation_id, seq, ordinal, provider_user_id, offset_chars, length_chars) VALUES (@o, @v, @s, @n, @p, 0, 2)",
            ("o", organization.Value),
            ("v", conversation),
            ("s", seq),
            ("n", ordinal),
            ("p", providerUserId));

    private async Task ExecAsync(string sql, params (string Name, object Value)[] args)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach ((string name, object value) in args)
            {
                _ = cmd.Parameters.AddWithValue(name, value);
            }

            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] args)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach ((string name, object value) in args)
            {
                _ = cmd.Parameters.AddWithValue(name, value);
            }

            object? result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)result!;
        }
    }

    private sealed record Seed(PostgresIdentityStores Stores, OrganizationId Organization, MemberId Member, Guid Account, Guid Contact)
    {
        public DataSubjectRequest Request(DataSubjectRequestKind kind, string? providerUserId)
            => new()
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = kind,
                SubjectChannelAccountId = kind is DataSubjectRequestKind.GroupSenderExport or DataSubjectRequestKind.GroupSenderErasure ? this.Account : null,
                SubjectProviderUserId = providerUserId,
                Status = DataSubjectRequestStatus.Queued,
                RequestedBy = this.Member,
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
            };
    }
}
