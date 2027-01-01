// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Application.Identity.DataSubjects;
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
public sealed class PostgresContactExportIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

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
    public async Task Export_HoldsTheCustomerWithThoseMergedIn_FromBothChannels_AndNothingElse()
    {
        Seed seed = await this.SeedAsync("cx-all").ConfigureAwait(true);
        Customer customer = await this.SeedCustomerAsync(seed).ConfigureAwait(true);

        // Asked for by the id that was merged away: the whole customer comes out.
        using ZipArchive zip = await ExportAsync(seed, customer.Merged).ConfigureAwait(true);

        JsonElement[] contacts = await RowsAsync(zip, "contacts.json").ConfigureAwait(true);
        Assert.Equal([seed.Contact, customer.Merged], [.. contacts.Select(static c => c.GetProperty("contactId").GetGuid())]);
        Assert.Equal(["Zalo name", "Page name"], [.. (await RowsAsync(zip, "identities.json").ConfigureAwait(true)).Select(static i => i.GetProperty("name").GetString()!)]);
        Assert.Equal(
            ["ZaloPersonal", "FacebookPage"],
            [.. (await RowsAsync(zip, "conversations.json").ConfigureAwait(true)).Select(static c => c.GetProperty("channel").GetString()!)]);

        JsonElement[] messages = await RowsAsync(zip, "messages-0001.json").ConfigureAwait(true);
        Assert.Equal(
            [("customer", "question"), ("agent", "answer"), ("customer", "taken back"), ("customer", "from the page")],
            [.. messages.Select(static m => (m.GetProperty("from").GetString()!, m.GetProperty("body").GetString()!))]);
        Assert.NotEqual(JsonValueKind.Null, messages[2].GetProperty("recalledAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, messages[0].GetProperty("recalledAt").ValueKind);

        JsonElement note = Assert.Single(await RowsAsync(zip, "internal-notes-0001.json").ConfigureAwait(true));
        Assert.Equal("prefers mornings", note.GetProperty("body").GetString());
        Assert.Equal("agent", note.GetProperty("from").GetString());
        JsonElement attachment = Assert.Single(await RowsAsync(zip, "attachments.json").ConfigureAwait(true));
        Assert.Equal("quote.pdf", attachment.GetProperty("fileName").GetString());
        Assert.Equal(JsonValueKind.String, attachment.GetProperty("attachmentRemovedByAdministratorAt").ValueKind);
        Assert.Equal("Important", Assert.Single(await RowsAsync(zip, "tags.json").ConfigureAwait(true)).GetProperty("name").GetString());
        Assert.Equal("Quoted", Assert.Single(await RowsAsync(zip, "deals.json").ConfigureAwait(true)).GetProperty("step").GetString());
        Assert.Equal("call back", Assert.Single(await RowsAsync(zip, "follow-ups.json").ConfigureAwait(true)).GetProperty("note").GetString());

        // Nothing of a group, of another customer, or that names a member.
        string everything = await EverythingAsync(zip).ConfigureAwait(true);
        Assert.DoesNotContain("in the group", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("somebody else", everything, StringComparison.Ordinal);
        Assert.DoesNotContain(seed.Member.Value.ToString(), everything, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"Member\"", everything, StringComparison.Ordinal);
    }

    // A customer added by hand has a deal on no channel account.
    [Fact]
    public async Task Export_ADealOfACustomerWithoutAConversation_SaysItHasNoChannel()
    {
        Seed seed = await this.SeedAsync("cx-by-hand").ConfigureAwait(true);
        Guid stage = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO omni_deal_stage (organization_id, id, name, created_at, updated_at) VALUES (@o, @s, 'Quoted', now(), now())", ("o", seed.Organization.Value), ("s", stage)).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, need, outcome, lost_reason, opened_by, opened_at, changed_at) VALUES (@o, gen_random_uuid(), @c, @s, 'a course', 0, 0, @m, now(), now())",
            ("o", seed.Organization.Value),
            ("c", seed.Contact),
            ("s", stage),
            ("m", seed.Member.Value)).ConfigureAwait(true);

        using ZipArchive zip = await ExportAsync(seed, seed.Contact).ConfigureAwait(true);

        Assert.Equal(JsonValueKind.Null, Assert.Single(await RowsAsync(zip, "deals.json").ConfigureAwait(true)).GetProperty("channel").ValueKind);
    }

    [Fact]
    public async Task Export_MoreMessagesThanAPage_AreAllThere_InFilesOfTheLimit()
    {
        Seed seed = await this.SeedAsync("cx-pages").ConfigureAwait(true);
        Guid conversation = await this.AddConversationAsync(seed, seed.Account, seed.Contact, isGroup: false, "t-1").ConfigureAwait(true);
        int total = DataSubjectExportBuilder.MessagesPerFile + 1;
        await this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state, attachment_file_name, attachment_content_type, attachment_size_bytes) SELECT @o, @v, n, gen_random_uuid(), 1, 'm' || n, 2, 'f' || n, 'text/plain', 1 FROM generate_series(1, @n) n",
            ("o", seed.Organization.Value),
            ("v", conversation),
            ("n", total)).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO omni_follow_up (organization_id, id, contact_id, conversation_id, kind, note, due_at, member_id, created_by_member_id, created_at, cancelled_at) SELECT @o, gen_random_uuid(), @c, @v, 1, '', now(), @m, @m, now(), now() FROM generate_series(1, 2001) n",
            ("o", seed.Organization.Value),
            ("c", seed.Contact),
            ("v", conversation),
            ("m", seed.Member.Value)).ConfigureAwait(true);

        Guid stage = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO omni_deal_stage (organization_id, id, name, created_at, updated_at) VALUES (@o, @s, 'Quoted', now(), now())", ("o", seed.Organization.Value), ("s", stage)).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, need, amount, outcome, lost_reason, opened_by, closed_by, opened_at, changed_at, closed_at) SELECT @o, gen_random_uuid(), @c, @s, @a, '', 1, 1, 0, @m, @m, now(), now(), now() FROM generate_series(1, 2001) n",
            ("o", seed.Organization.Value),
            ("c", seed.Contact),
            ("s", stage),
            ("a", seed.Account),
            ("m", seed.Member.Value)).ConfigureAwait(true);

        using ZipArchive zip = await ExportAsync(seed, seed.Contact).ConfigureAwait(true);

        Assert.Equal(total, (await RowsAsync(zip, "attachments.json").ConfigureAwait(true)).Select(static a => a.GetProperty("messageId").GetGuid()).Distinct().Count());
        Assert.Equal(2001, (await RowsAsync(zip, "deals.json").ConfigureAwait(true)).Select(static d => d.GetProperty("dealId").GetGuid()).Distinct().Count());
        JsonElement[] first = await RowsAsync(zip, "messages-0001.json").ConfigureAwait(true);
        JsonElement[] second = await RowsAsync(zip, "messages-0002.json").ConfigureAwait(true);
        Assert.Equal(DataSubjectExportBuilder.MessagesPerFile, first.Length);
        Assert.Equal(total, first.Concat(second).Select(static m => m.GetProperty("seq").GetInt64()).Distinct().Count());
        Assert.Equal(2001, (await RowsAsync(zip, "follow-ups.json").ConfigureAwait(true)).Select(static f => f.GetProperty("followUpId").GetGuid()).Distinct().Count());
    }

    [Fact]
    public async Task Export_AsksForAnotherOrganizationsContact_FindsNothing()
    {
        Seed mine = await this.SeedAsync("cx-iso-a").ConfigureAwait(true);
        Seed theirs = await this.SeedAsync("cx-iso-b").ConfigureAwait(true);
        _ = await this.SeedCustomerAsync(theirs).ConfigureAwait(true);
        PostgresDataSubjectStores ds = mine.Stores.DataSubjects;

        Assert.False((await ds.State.GetContactStateAsync(mine.Organization, theirs.Contact).ConfigureAwait(true)).Exists);
        using ZipArchive zip = await ExportAsync(mine, theirs.Contact).ConfigureAwait(true);
        Assert.Empty(await RowsAsync(zip, "contacts.json").ConfigureAwait(true));
        Assert.Empty(await RowsAsync(zip, "identities.json").ConfigureAwait(true));
        Assert.Empty(await RowsAsync(zip, "conversations.json").ConfigureAwait(true));
        Assert.Empty(await RowsAsync(zip, "deals.json").ConfigureAwait(true));
    }

    [Fact]
    public async Task Export_AccountsForEveryColumnOfContactDealAndFollowUp()
    {
        Seed seed = await this.SeedAsync("cx-columns").ConfigureAwait(true);
        Customer customer = await this.SeedCustomerAsync(seed).ConfigureAwait(true);
        using ZipArchive zip = await ExportAsync(seed, seed.Contact).ConfigureAwait(true);

        // The property of the export that carries each column. A new column is either added here and to the export, or to
        // the list of what is left out, with its reason.
        await this.AssertColumnsAsync(
            "omni_contact",
            (await RowsAsync(zip, "contacts.json").ConfigureAwait(true)).Single(c => c.GetProperty("contactId").GetGuid() == customer.Merged),
            new Dictionary<string, string>
            {
                ["id"] = "contactId",
                ["merged_into_id"] = "mergedInto",
                ["display_name"] = "name",
                ["display_name_override"] = "nameGivenByOrganization",
                ["provider_display_name"] = "nameFromChannel",
                ["phone"] = "phone",
                ["phone_source"] = "phoneSource",
                ["avatar_object_id"] = "hasPicture",
                ["created_at"] = "createdAt",
                ["updated_at"] = "updatedAt",
                ["birth_day"] = "birthDay",
                ["birth_month"] = "birthMonth",
                ["birth_year"] = "birthYear",
                ["email"] = "email",
                ["gender"] = "gender",
            },
            // The tenant; the digits of the phone; a hash of the picture's address; set only when nothing is exported; the counter
            // of concurrent edits; members are never named; a copy of the conversations' times; the name folded for search.
            ["organization_id", "phone_digits", "avatar_source_hash", "erased_at", "details_version", "created_by_member_id", "last_message_at", "name_folded"]).ConfigureAwait(true);
        await this.AssertColumnsAsync(
            "omni_deal",
            Assert.Single(await RowsAsync(zip, "deals.json").ConfigureAwait(true)),
            new Dictionary<string, string>
            {
                ["id"] = "dealId",
                ["contact_id"] = "contactId",
                ["stage_id"] = "step",
                ["channel_account_id"] = "channel",
                ["need"] = "need",
                ["amount"] = "amount",
                ["outcome"] = "outcome",
                ["lost_reason"] = "lostReason",
                ["opened_at"] = "openedAt",
                ["changed_at"] = "changedAt",
                ["closed_at"] = "closedAt",
            },
            // The tenant; members are never named; the counter of concurrent edits.
            ["organization_id", "opened_by", "closed_by", "version"]).ConfigureAwait(true);
        await this.AssertColumnsAsync(
            "omni_follow_up",
            Assert.Single(await RowsAsync(zip, "follow-ups.json").ConfigureAwait(true)),
            new Dictionary<string, string>
            {
                ["id"] = "followUpId",
                ["contact_id"] = "contactId",
                ["conversation_id"] = "conversationId",
                ["kind"] = "kind",
                ["note"] = "note",
                ["due_at"] = "dueAt",
                ["created_at"] = "createdAt",
                ["fired_at"] = "remindedAt",
                ["done_at"] = "doneAt",
                ["cancelled_at"] = "cancelledAt",
            },
            ["organization_id", "member_id", "created_by_member_id", "done_by_member_id", "version"]).ConfigureAwait(true);
    }

    [Fact]
    public async Task Insert_TwoAtOnce_MakeOneRequest_AndAMemberSubjectIsRefused()
    {
        Seed seed = await this.SeedAsync("cx-twice").ConfigureAwait(true);
        PostgresDataSubjectStores ds = seed.Stores.DataSubjects;

        (Guid Id, bool Created)[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => ds.Requests.InsertAsync(seed.Request(), null))).ConfigureAwait(true);

        Guid id = Assert.Single(results.Select(static r => r.Id).Distinct());
        Assert.Equal(1, results.Count(static r => r.Created));
        Assert.Equal(seed.Contact, (await ds.Requests.GetAsync(seed.Organization, id).ConfigureAwait(true))!.SubjectContactId);
        _ = await Assert.ThrowsAsync<PostgresException>(
            () => ds.Requests.InsertAsync(seed.Request() with { SubjectContactId = null, SubjectMemberId = seed.Member }, null)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ContactErasure_CancelsTheExports_AlsoOfAContactMergedIn()
    {
        Seed seed = await this.SeedAsync("cx-erase").ConfigureAwait(true);
        Seed other = await this.SeedAsync("cx-erase-other").ConfigureAwait(true);
        Customer customer = await this.SeedCustomerAsync(seed).ConfigureAwait(true);
        PostgresDataSubjectStores ds = seed.Stores.DataSubjects;
        (Guid queued, _) = await ds.Requests.InsertAsync(seed.Request(), null).ConfigureAwait(true);
        DataSubjectRequest done = seed.Request() with { SubjectContactId = customer.Merged };
        _ = await ds.Requests.InsertAsync(done, null).ConfigureAwait(true);
        Guid zip = done.Id;
        await this.ExecAsync(
            "INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, @m, 6, 'k/cx', 'c.zip', 'application/zip', 5, 2, now())",
            ("o", seed.Organization.Value),
            ("i", zip),
            ("m", seed.Member.Value)).ConfigureAwait(true);
        await this.ExecAsync("UPDATE data_subject_request SET status = 3, result_object_id = @i, expires_at = now() + interval '1 day' WHERE id = @i", ("i", zip)).ConfigureAwait(true);
        (Guid untouched, _) = await other.Stores.DataSubjects.Requests.InsertAsync(other.Request(), null).ConfigureAwait(true);

        await ds.Erasure.ScrubContactAsync(seed.Organization, seed.Contact, s_now).ConfigureAwait(true);

        DataSubjectRequest cancelled = (await ds.Requests.GetAsync(seed.Organization, queued).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Failed, cancelled.Status);
        Assert.Equal((byte)DataSubjectFailureCode.Cancelled, cancelled.FailureCode);
        Assert.Equal(DataSubjectRequestStatus.Expired, (await ds.Requests.GetAsync(seed.Organization, zip).ConfigureAwait(true))!.Status);
        Assert.Equal((short)3, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", zip)).ConfigureAwait(true));
        Assert.Equal(DataSubjectRequestStatus.Queued, (await other.Stores.DataSubjects.Requests.GetAsync(other.Organization, untouched).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task ReceivedFriendRequests_AreExportedWithoutText_AndErasureClosesThemAndForgetsThePerson()
    {
        Seed seed = await this.SeedAsync("cx-friend").ConfigureAwait(true);
        Seed other = await this.SeedAsync("cx-friend-other").ConfigureAwait(true);
        Guid conversation = await this.AddConversationAsync(seed, seed.Account, seed.Contact, isGroup: false, "uid-friend").ConfigureAwait(true);
        Guid theirs = await this.AddConversationAsync(other, other.Account, other.Contact, isGroup: false, "uid-friend").ConfigureAwait(true);
        foreach ((Seed owner, Guid thread) in new[] { (seed, conversation), (other, theirs) })
        {
            await this.AddMessageAsync(owner, thread, 1, 1, "xin ket ban").ConfigureAwait(true);
            await this.ExecAsync(
                "INSERT INTO omni_friend_invite (organization_id, conversation_id, seq, state, control_id, requested_at) VALUES (@o, @v, 1, 1, 'ctl', now())",
                ("o", owner.Organization.Value),
                ("v", thread)).ConfigureAwait(true);
            await this.AddMessageAsync(owner, thread, 2, 1, "lan truoc").ConfigureAwait(true);
            await this.ExecAsync(
                "INSERT INTO omni_friend_invite (organization_id, conversation_id, seq, state, control_id, requested_at, closed_at) VALUES (@o, @v, 2, 5, 'ctl-old', now(), now())",
                ("o", owner.Organization.Value),
                ("v", thread)).ConfigureAwait(true);
            await this.ExecAsync("UPDATE omni_conversation SET is_stranger = true WHERE organization_id = @o", ("o", owner.Organization.Value)).ConfigureAwait(true);
        }

        PostgresDataSubjectStores ds = seed.Stores.DataSubjects;
        IReadOnlyList<DataSubjectExportContactFriendRequest> exported = await ds.Exports
            .ListExportContactFriendRequestsAsync(seed.Organization, [conversation, theirs], Guid.Empty, 0, 10)
            .ConfigureAwait(true);
        await ds.Erasure.ScrubContactAsync(seed.Organization, seed.Contact, s_now).ConfigureAwait(true);

        Assert.Equal([conversation, conversation], exported.Select(e => e.ConversationId));
        const string ControlIds = "SELECT count(control_id) FROM omni_friend_invite WHERE organization_id = @o";
        Assert.Equal(0L, await this.ScalarAsync<long>(ControlIds, ("o", seed.Organization.Value)).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>(ControlIds, ("o", other.Organization.Value)).ConfigureAwait(true));
        const string Card = "SELECT concat_ws('|', i.state, i.control_id IS NULL, i.answer_request_id IS NULL, c.is_stranger) FROM omni_friend_invite i JOIN omni_conversation c ON c.organization_id = i.organization_id AND c.id = i.conversation_id WHERE i.organization_id = @o AND i.seq = 1";
        Assert.Equal("6|t|t|f", await this.ScalarAsync<string>(Card, ("o", seed.Organization.Value)).ConfigureAwait(true));
        Assert.Equal("1|f|t|t", await this.ScalarAsync<string>(Card, ("o", other.Organization.Value)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_OfAContactThatWasMergedAway_AlsoCancelsTheExportOfTheOneItJoined()
    {
        Seed seed = await this.SeedAsync("cx-erase-merged").ConfigureAwait(true);
        Customer customer = await this.SeedCustomerAsync(seed).ConfigureAwait(true);
        PostgresDataSubjectStores ds = seed.Stores.DataSubjects;
        (Guid ofSurvivor, _) = await ds.Requests.InsertAsync(seed.Request(), null).ConfigureAwait(true);
        await this.AddExportObjectAsync(seed, ofSurvivor).ConfigureAwait(true);
        await this.ExecAsync("UPDATE data_subject_request SET status = 3, result_object_id = @i, expires_at = now() + interval '1 day' WHERE id = @i", ("i", ofSurvivor)).ConfigureAwait(true);

        await ds.Erasure.ScrubContactAsync(seed.Organization, customer.Merged, s_now).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Expired, (await ds.Requests.GetAsync(seed.Organization, ofSurvivor).ConfigureAwait(true))!.Status);
        Assert.Equal((short)3, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", ofSurvivor)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_WhileAnExportIsRunning_RefusesItsCompletion_AndQueuesItsFile()
    {
        Seed seed = await this.SeedAsync("cx-erase-running").ConfigureAwait(true);
        PostgresDataSubjectStores ds = seed.Stores.DataSubjects;
        (Guid id, _) = await ds.Requests.InsertAsync(seed.Request(), null).ConfigureAwait(true);
        DataSubjectRequest running = (await ds.Requests.ClaimNextAsync(seed.Organization, s_now, s_now.AddMinutes(5)).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Running, running.Status);
        await this.AddExportObjectAsync(seed, id).ConfigureAwait(true);

        await ds.Erasure.ScrubContactAsync(seed.Organization, seed.Contact, s_now).ConfigureAwait(true);

        bool completed = await ds.Requests.CompleteExportAsync(
            running with { Status = DataSubjectRequestStatus.Completed, CompletedAt = s_now, ExpiresAt = s_now.AddDays(1), LockedUntil = null, ResultObjectId = new StorageObjectId(id), ResultSizeBytes = 5 },
            AuditLogEntry.Create(seed.Organization, seed.Member, AuditAction.DataSubjectExportGenerated, s_now, targetKind: AuditTargetKind.DataSubjectRequest, targetId: id),
            s_now).ConfigureAwait(true);
        Assert.False(completed);
        Assert.Equal(DataSubjectRequestStatus.Failed, (await ds.Requests.GetAsync(seed.Organization, id).ConfigureAwait(true))!.Status);
        Assert.Equal((short)3, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", id)).ConfigureAwait(true));
    }

    private Task AddExportObjectAsync(Seed seed, Guid id)
        => this.ExecAsync(
            "INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, @m, 6, 'k/' || @i::text, 'c.zip', 'application/zip', 5, 2, now())",
            ("o", seed.Organization.Value),
            ("i", id),
            ("m", seed.Member.Value));

    [Fact]
    public async Task ExpiredContactExports_AreListedForDeletion()
    {
        Seed seed = await this.SeedAsync("cx-expire").ConfigureAwait(true);
        PostgresDataSubjectStores ds = seed.Stores.DataSubjects;
        (Guid id, _) = await ds.Requests.InsertAsync(seed.Request(), null).ConfigureAwait(true);
        await this.ExecAsync("UPDATE data_subject_request SET status = 3, expires_at = @t WHERE id = @i", ("t", s_now.AddDays(-1)), ("i", id)).ConfigureAwait(true);

        Assert.Equal(id, Assert.Single(await ds.Requests.ListExpiredExportsAsync(seed.Organization, s_now, 10).ConfigureAwait(true)).Id);
    }

    private static async Task<ZipArchive> ExportAsync(Seed seed, Guid contact)
    {
        MemoryStream stream = new();
        DataSubjectExportBuilder builder = new(seed.Stores.DataSubjects.Exports, TimeProvider.System);
        // A cap far above what any test seeds, so that a page key that stops advancing fails instead of running for ever.
        _ = await builder.BuildAsync(seed.Request() with { SubjectContactId = contact }, stream, 64L * 1024 * 1024, CancellationToken.None).ConfigureAwait(false);
        stream.Position = 0;
        return new ZipArchive(stream, ZipArchiveMode.Read);
    }

    private static async Task<JsonElement[]> RowsAsync(ZipArchive zip, string name)
    {
        using Stream stream = await zip.GetEntry(name)!.OpenAsync().ConfigureAwait(false);
        using JsonDocument document = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        return [.. document.RootElement.EnumerateArray().Select(static e => e.Clone())];
    }

    private static async Task<string> EverythingAsync(ZipArchive zip)
    {
        System.Text.StringBuilder text = new();
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using StreamReader reader = new(await entry.OpenAsync().ConfigureAwait(false));
            _ = text.Append(await reader.ReadToEndAsync().ConfigureAwait(false));
        }

        return text.ToString();
    }

    private async Task AssertColumnsAsync(string table, JsonElement row, Dictionary<string, string> exported, string[] leftOut)
    {
        string columns = await this.ScalarAsync<string>(
            "SELECT string_agg(column_name, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @t",
            ("t", table)).ConfigureAwait(false);

        Assert.Equal([.. exported.Keys.Concat(leftOut).Order(StringComparer.Ordinal)], [.. columns.Split(',').Order(StringComparer.Ordinal)]);
        foreach ((string column, string property) in exported)
        {
            // A follow-up is done or cancelled, never both.
            Assert.True(
                row.TryGetProperty(property, out JsonElement value) && (column == "cancelled_at" || value.ValueKind != JsonValueKind.Null),
                $"{table}: {property} is missing from the export");
        }
    }

    // One customer on two channels (a contact merged into the seeded one), a group, a recalled message, a note, a file, a
    // tag, a deal and a follow-up, plus another customer that must stay out.
    private async Task<Customer> SeedCustomerAsync(Seed seed)
    {
        Guid organization = seed.Organization.Value;
        Guid merged = Guid.CreateVersion7();
        Guid stranger = Guid.CreateVersion7();
        Guid page = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES (@o, @a, 2, 'Page', 2, @m)",
            ("o", organization),
            ("a", page),
            ("m", seed.Member.Value)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_contact (organization_id, id, display_name, display_name_override, provider_display_name, phone, phone_source, merged_into_id) VALUES (@o, @c, 'Customer', 'Given', 'Channel', '0900000000', 2, @r)",
            ("o", organization),
            ("c", merged),
            ("r", seed.Contact)).ConfigureAwait(false);
        await this.ExecAsync("UPDATE omni_contact SET avatar_object_id = gen_random_uuid() WHERE id = @c", ("c", merged)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO omni_contact (organization_id, id, display_name) VALUES (@o, @c, 'somebody else')", ("o", organization), ("c", stranger)).ConfigureAwait(false);
        foreach ((Guid contact, Guid account, string name) in new[] { (seed.Contact, seed.Account, "Zalo name"), (merged, page, "Page name") })
        {
            await this.ExecAsync(
                "INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name) VALUES (@o, gen_random_uuid(), @c, @a, @p, @n)",
                ("o", organization),
                ("c", contact),
                ("a", account),
                ("p", name),
                ("n", name)).ConfigureAwait(false);
        }

        Guid zalo = await this.AddConversationAsync(seed, seed.Account, seed.Contact, isGroup: false, "d-1").ConfigureAwait(false);
        Guid fromPage = await this.AddConversationAsync(seed, page, merged, isGroup: false, "d-2").ConfigureAwait(false);
        Guid group = await this.AddConversationAsync(seed, seed.Account, seed.Contact, isGroup: true, "g-1").ConfigureAwait(false);
        Guid theirs = await this.AddConversationAsync(seed, seed.Account, stranger, isGroup: false, "d-3").ConfigureAwait(false);
        await this.AddMessageAsync(seed, zalo, 1, 1, "question").ConfigureAwait(false);
        await this.AddMessageAsync(seed, zalo, 2, 2, "answer").ConfigureAwait(false);
        await this.AddMessageAsync(seed, zalo, 3, 1, "taken back").ConfigureAwait(false);
        await this.AddMessageAsync(seed, zalo, 4, 3, "prefers mornings").ConfigureAwait(false);
        await this.AddMessageAsync(seed, fromPage, 1, 1, "from the page").ConfigureAwait(false);
        await this.AddMessageAsync(seed, group, 1, 1, "in the group").ConfigureAwait(false);
        await this.AddMessageAsync(seed, theirs, 1, 1, "somebody else writes").ConfigureAwait(false);
        await this.ExecAsync("UPDATE omni_message SET recalled_at = now() WHERE conversation_id = @c AND seq = 3", ("c", zalo)).ConfigureAwait(false);
        await this.ExecAsync("UPDATE omni_message SET attachment_file_name = 'quote.pdf', attachment_content_type = 'application/pdf', attachment_size_bytes = 9, attachment_removed_at = now() WHERE conversation_id = @c AND seq = 2", ("c", zalo)).ConfigureAwait(false);

        Guid tag = Guid.CreateVersion7();
        Guid stage = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO omni_tag (organization_id, id, name) VALUES (@o, @t, 'Important')", ("o", organization), ("t", tag)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO omni_conversation_tag (organization_id, conversation_id, tag_id) VALUES (@o, @v, @t)", ("o", organization), ("v", zalo), ("t", tag)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO omni_deal_stage (organization_id, id, name, created_at, updated_at) VALUES (@o, @s, 'Quoted', now(), now())", ("o", organization), ("s", stage)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, need, amount, outcome, lost_reason, opened_by, closed_by, opened_at, changed_at, closed_at) VALUES (@o, gen_random_uuid(), @c, @s, @a, 'a course', 500000, 2, 1, @m, @m, now(), now(), now())",
            ("o", organization),
            ("c", merged),
            ("s", stage),
            ("a", page),
            ("m", seed.Member.Value)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_follow_up (organization_id, id, contact_id, conversation_id, kind, note, due_at, member_id, created_by_member_id, created_at, fired_at, done_at, done_by_member_id) VALUES (@o, gen_random_uuid(), @c, @v, 2, 'call back', now(), @m, @m, now(), now(), now(), @m)",
            ("o", organization),
            ("c", seed.Contact),
            ("v", zalo),
            ("m", seed.Member.Value)).ConfigureAwait(false);
        return new Customer(merged);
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

    private async Task<Guid> AddConversationAsync(Seed seed, Guid account, Guid contact, bool isGroup, string thread)
    {
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind, last_message_at) VALUES (@o, @v, @a, @c, @t, 1, @k, now())",
            ("o", seed.Organization.Value),
            ("v", conversation),
            ("a", account),
            ("c", contact),
            ("t", thread),
            ("k", (short)(isGroup ? 1 : 0))).ConfigureAwait(false);
        return conversation;
    }

    private Task AddMessageAsync(Seed seed, Guid conversation, long seq, short direction, string body)
        => this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state, sender_member_id) VALUES (@o, @v, @s, gen_random_uuid(), @d, @b, 2, @m)",
            ("o", seed.Organization.Value),
            ("v", conversation),
            ("s", seq),
            ("d", direction),
            ("b", body),
            ("m", direction == 1 ? DBNull.Value : seed.Member.Value));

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

    private sealed record Customer(Guid Merged);

    private sealed record Seed(PostgresIdentityStores Stores, OrganizationId Organization, MemberId Member, Guid Account, Guid Contact)
    {
        public DataSubjectRequest Request()
            => new()
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.ContactExport,
                SubjectContactId = this.Contact,
                Status = DataSubjectRequestStatus.Queued,
                RequestedBy = this.Member,
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
            };
    }
}
