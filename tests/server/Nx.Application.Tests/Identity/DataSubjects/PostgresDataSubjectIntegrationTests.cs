// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.OrganizationUnits;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

[Trait("Category", "Integration")]
public sealed class PostgresDataSubjectIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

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
    public async Task Migration_IsIdempotent_AndForcesRls()
    {
        await SqlMigrationRunner.MigrateAsync(_adminDataSource!).ConfigureAwait(true);

        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT relforcerowsecurity FROM pg_class WHERE relname = 'data_subject_request';", conn);
            Assert.Equal(true, await cmd.ExecuteScalarAsync().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Insert_IsIdempotentPerActiveRequest_ListsNewestFirst_AndClaimsWithLease()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-flow").ConfigureAwait(true);
        PostgresDataSubjectStores ds = store.DataSubjects;

        DataSubjectRequest first = NewRequest(organization, member, DataSubjectRequestKind.Export, s_now);
        (Guid id1, bool created1) = await ds.Requests.InsertAsync(first, null).ConfigureAwait(true);
        (Guid id2, bool created2) = await ds.Requests.InsertAsync(NewRequest(organization, member, DataSubjectRequestKind.Export, s_now), null).ConfigureAwait(true);
        _ = await ds.Requests.InsertAsync(NewRequest(organization, member, DataSubjectRequestKind.MemberErasure, s_now.AddMinutes(1)), null).ConfigureAwait(true);

        Assert.True(created1);
        Assert.False(created2);
        Assert.Equal(id1, id2);

        IReadOnlyList<DataSubjectRequest> list = await ds.Requests.ListAsync(organization, 10, Guid.Empty).ConfigureAwait(true);
        Assert.Equal(2, list.Count);
        Assert.Equal(DataSubjectRequestKind.MemberErasure, list[0].Kind);
        IReadOnlyList<DataSubjectRequest> older = await ds.Requests.ListAsync(organization, 10, list[0].Id).ConfigureAwait(true);
        Assert.Equal(id1, Assert.Single(older).Id);

        DataSubjectRequest? claimed = await ds.Requests.ClaimNextAsync(organization, s_now.AddMinutes(2), s_now.AddMinutes(12)).ConfigureAwait(true);
        Assert.NotNull(claimed);
        Assert.Equal(DataSubjectRequestStatus.Running, claimed.Status);
        Assert.Equal(1, claimed.Attempts);

        // Lease not yet expired: the other request is claimable, this one is not.
        DataSubjectRequest? second = await ds.Requests.ClaimNextAsync(organization, s_now.AddMinutes(3), s_now.AddMinutes(13)).ConfigureAwait(true);
        Assert.NotNull(second);
        Assert.NotEqual(claimed.Id, second.Id);
        Assert.Null(await ds.Requests.ClaimNextAsync(organization, s_now.AddMinutes(4), s_now.AddMinutes(14)).ConfigureAwait(true));

        // Expired lease is reclaimed.
        DataSubjectRequest? reclaimed = await ds.Requests.ClaimNextAsync(organization, s_now.AddMinutes(30), s_now.AddMinutes(40)).ConfigureAwait(true);
        Assert.NotNull(reclaimed);
        Assert.Equal(2, reclaimed.Attempts);

        AuditLogEntry audit = AuditLogEntry.Create(organization, member, AuditAction.DataSubjectExportGenerated, s_now, targetMemberId: member, targetKind: AuditTargetKind.DataSubjectRequest, targetId: reclaimed.Id);
        bool changed = await ds.Requests.SaveAsync(reclaimed with { Status = DataSubjectRequestStatus.Completed, CompletedAt = s_now, LockedUntil = null }, audit).ConfigureAwait(true);
        bool again = await ds.Requests.SaveAsync(reclaimed with { Status = DataSubjectRequestStatus.Completed, CompletedAt = s_now, LockedUntil = null }, audit).ConfigureAwait(true);
        Assert.True(changed);
        Assert.False(again);
        DataSubjectRequest? stored = await ds.Requests.GetAsync(organization, reclaimed.Id).ConfigureAwait(true);
        Assert.Equal(DataSubjectRequestStatus.Completed, stored!.Status);
    }

    [Fact]
    public async Task SubjectState_LegalHold_AndErasedFlags_AreReadPerOrganization()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-state").ConfigureAwait(true);
        PostgresDataSubjectStores ds = store.DataSubjects;

        DataSubjectState state = await ds.State.GetMemberStateAsync(organization, member, s_now).ConfigureAwait(true);
        DataSubjectState missing = await ds.State.GetMemberStateAsync(organization, MemberId.NewVersion7(), s_now).ConfigureAwait(true);

        Assert.True(state.Exists);
        Assert.False(state.Erased);
        Assert.False(missing.Exists);
        Assert.False(await ds.State.IsOrganizationOnLegalHoldAsync(organization).ConfigureAwait(true));
        Assert.False(await ds.State.IsMemberErasedAsync(organization, member).ConfigureAwait(true));
        Assert.False((await ds.State.GetContactStateAsync(organization, Guid.NewGuid()).ConfigureAwait(true)).Exists);
    }

    [Fact]
    public async Task CrossOrganization_CreateListGet_AreInvisible()
    {
        (PostgresIdentityStores store, OrganizationId organizationA, MemberId memberA) = await this.SeedAsync("ds-iso-a").ConfigureAwait(true);
        (_, OrganizationId organizationB, MemberId memberB) = await this.SeedAsync("ds-iso-b").ConfigureAwait(true);
        PostgresDataSubjectStores ds = store.DataSubjects;
        (Guid idA, _) = await ds.Requests.InsertAsync(NewRequest(organizationA, memberA, DataSubjectRequestKind.Export, s_now), null).ConfigureAwait(true);

        Assert.Empty(await ds.Requests.ListAsync(organizationB, 10, Guid.Empty).ConfigureAwait(true));
        Assert.Null(await ds.Requests.GetAsync(organizationB, idA).ConfigureAwait(true));
        Assert.False((await ds.State.GetMemberStateAsync(organizationB, memberA, s_now).ConfigureAwait(true)).Exists);
        Assert.Null(await ds.Requests.ClaimNextAsync(organizationB, s_now.AddDays(1), s_now.AddDays(2)).ConfigureAwait(true));
        Assert.True((await ds.State.GetMemberStateAsync(organizationB, memberB, s_now).ConfigureAwait(true)).Exists);
    }

    [Fact]
    public async Task Erasure_RemovesAllPii_AndFreesEmail()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-erase").ConfigureAwait(true);
        MemberSeed seed = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);
        DataSubjectErasureRunner runner = new(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now));

        DataSubjectRequest done = await runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, done.Status);
        Assert.Equal(string.Empty, await this.ScalarAsync<string>("SELECT display_name FROM member WHERE id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT email_normalized IS NULL AND password_hash IS NULL FROM member WHERE id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT phone_number = '' AND bio_description = '' AND avatar_object_id IS NULL AND cover_object_id IS NULL AND last_seen_at IS NULL FROM member WHERE id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal((short)3, await this.ScalarAsync<short>("SELECT status FROM member WHERE id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT erased_at IS NOT NULL FROM member WHERE id = @m", ("m", member.Value)).ConfigureAwait(true));
        foreach (string table in new[] { "member_role", "push_device" })
        {
            Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM {table} WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true));
        }

        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM friendship WHERE member_low_id = @m OR member_high_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM friend_request WHERE sender_id = @m OR recipient_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM room_invitation WHERE inviter_id = @m OR invitee_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM conversation_label WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM device_session_token_lookup WHERE organization_id = @o", ("o", organization.Value)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT bool_and(revoked_at IS NOT NULL AND device_name = '') FROM device_session WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal((short)StorageObjectStatus.PendingDelete, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", seed.Avatar)).ConfigureAwait(true));
        Assert.Equal((short)StorageObjectStatus.Committed, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", seed.ChatAttachment)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = @a AND target_member_id = @m", ("a", (short)AuditAction.MemberErased), ("m", member.Value)).ConfigureAwait(true));

        // The address is free again.
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        MemberId reprovisioned = MemberId.NewVersion7();
        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = reprovisioned,
                DisplayName = "Again",
                EmailNormalized = "ds-erase@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(roles[2].Id, null)],
            AuditLogEntry.Create(organization, reprovisioned, AuditAction.MemberProvisioned, s_now, targetMemberId: reprovisioned)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Erasure_RemovesMemberFromOrganizationUnits()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-units").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        Guid o = organization.Value;
        Guid m = member.Value;
        Guid bystander = Guid.CreateVersion7();
        Guid unit = Guid.CreateVersion7();
        Guid managedRoom = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES (@o, @x, 'Bystander', 'by@x.vn', 1, 2, now())",
            ("o", o),
            ("x", bystander)).ConfigureAwait(true);
        await this.ExecAsync("INSERT INTO room (organization_id, id, kind, name, created_by, member_count) VALUES (@o, @r, 3, 'unit room', @m, 2)", ("o", o), ("r", managedRoom), ("m", m)).ConfigureAwait(true);
        await this.ExecAsync("INSERT INTO organization_unit (organization_id, id, kind, name, room_id, created_by) VALUES (@o, @u, 3, 'Team', @r, @m)", ("o", o), ("u", unit), ("r", managedRoom), ("m", m)).ConfigureAwait(true);
        foreach (Guid who in new[] { m, bystander })
        {
            await this.ExecAsync("INSERT INTO organization_unit_member (organization_id, unit_id, member_id, assigned_by) VALUES (@o, @u, @w, @m)", ("o", o), ("u", unit), ("w", who), ("m", m)).ConfigureAwait(true);
            await this.ExecAsync("INSERT INTO room_member (organization_id, room_id, member_id) VALUES (@o, @r, @w)", ("o", o), ("r", managedRoom), ("w", who)).ConfigureAwait(true);
        }

        long roomMembershipsBefore = await this.ScalarAsync<long>("SELECT count(*) FROM room_member WHERE member_id = @m", ("m", m)).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);
        DataSubjectErasureRunner runner = new(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now));

        _ = await runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM organization_unit_member WHERE member_id = @m", ("m", m)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM organization_unit_member WHERE member_id = @b", ("b", bystander)).ConfigureAwait(true));
        Assert.Equal(roomMembershipsBefore, await this.ScalarAsync<long>("SELECT count(*) FROM room_member WHERE member_id = @m", ("m", m)).ConfigureAwait(true));

        // A unit sync neither re-adds the erased member to the unit nor keeps (or re-adds) it in the managed room.
        OrganizationUnitMutationOutcome synced = await new PostgresOrganizationUnitStore(_runtimeDataSource!)
            .ChangeUnitMembersAsync(organization, new MemberId(bystander), unit, [new MemberId(bystander)], [], s_now)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, synced.Status);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM organization_unit_member WHERE member_id = @m", ("m", m)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM room_member WHERE room_id = @r AND member_id = @m", ("r", managedRoom), ("m", m)).ConfigureAwait(true));

        // Assigning the erased member again is refused.
        OrganizationUnitMutationOutcome refused = await new PostgresOrganizationUnitStore(_runtimeDataSource!)
            .ChangeUnitMembersAsync(organization, new MemberId(bystander), unit, [new MemberId(bystander), member], [], s_now)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, refused.Status);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM organization_unit_member WHERE member_id = @m", ("m", m)).ConfigureAwait(true));

        // Re-running the removal is a no-op.
        Assert.Equal(0, await store.DataSubjects.Erasure.RemoveMemberOrganizationUnitAssignmentsBatchAsync(organization, member, 100).ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_DeletesTheSubjectsReactions_AndKeepsOthers()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-react").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        Guid o = organization.Value;
        Guid m = member.Value;
        Guid other = await this.ScalarAsync<Guid>("SELECT id FROM member WHERE organization_id = @o AND id <> @m ORDER BY id LIMIT 1", ("o", o), ("m", m)).ConfigureAwait(true);
        Guid room = await this.ScalarAsync<Guid>("SELECT room_id FROM message WHERE sender_id = @m LIMIT 1", ("m", m)).ConfigureAwait(true);
        Guid message = await this.ScalarAsync<Guid>("SELECT id FROM message WHERE sender_id = @m AND seq = 1", ("m", m)).ConfigureAwait(true);
        foreach (Guid who in new[] { m, other })
        {
            await this.ExecAsync(
                "INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at) VALUES (@o, @r, @i, @w, 'x', now())",
                ("o", o),
                ("r", room),
                ("i", message),
                ("w", who)).ConfigureAwait(true);
        }

        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);
        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE member_id = @m", ("m", m)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE member_id = @w", ("w", other)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_LeavesMessageRowsAndChatAttachmentsUnchanged()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-anon").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        string before = await this.MessageFingerprintAsync(member).ConfigureAwait(true);
        Assert.NotEmpty(before);
        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);

        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(before, await this.MessageFingerprintAsync(member).ConfigureAwait(true));

        // The erased member's confirmations go; what they announced to everybody stays.
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM announcement_receipt WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM announcement WHERE author_member_id = @m", ("m", member.Value)).ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync<long>("SELECT count(*) FROM message WHERE sender_id = @m", ("m", member.Value)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Export_ReadsAllSections_IncludingRecalled_AndBuildsZip()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-export").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.Export).ConfigureAwait(true);
        DataSubjectExportBuilder builder = new(store.DataSubjects.Exports, new FakeTimeProvider(s_now));

        using MemoryStream buffer = new();
        DataSubjectExportResult result = await builder.BuildAsync(request, buffer, DataSubjectPolicy.DefaultExportMaxBytes, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(await this.ScalarAsync<long>("SELECT count(*) FROM message WHERE organization_id = @o AND sender_id = @m", ("o", organization.Value), ("m", member.Value)).ConfigureAwait(true), result.MessageCount);
        buffer.Position = 0;
        using ZipArchive zip = new(buffer, ZipArchiveMode.Read);
        string[] names = [.. zip.Entries.Select(static e => e.FullName).Order(StringComparer.Ordinal)];
        Assert.Equal(
            ["agent-availability.json", "agent-places.json", "announcement-confirmations.json", "announcements.json", "answered-waits.json", "attachments.json", "audit-events.json", "board-items.json", "channel-poll-actions.json", "contacts.json", "conversation-labels.json", "conversation-reads.json", "deal-pipeline-memberships.json", "deal-pipelines.json", "devices.json", "friend-requests.json", "hidden-messages.json", "manifest.json", "memberships.json", "mentions.json", "messages-0001.json", "organization-units.json", "poll-votes.json", "polls.json", "privacy-acknowledgements.json", "profile.json", "quick-replies.json", "reactions.json", "reply-counts.json", "room-invitations.json", "sessions.json"],
            names);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            Stream stream = await entry.OpenAsync().ConfigureAwait(true);
            await using (stream.ConfigureAwait(true))
            {
                using StreamReader reader = new(stream, Encoding.UTF8);
                string text = await reader.ReadToEndAsync().ConfigureAwait(true);
                Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("token_hash", text, StringComparison.OrdinalIgnoreCase);
                using JsonDocument doc = JsonDocument.Parse(text);
                if (entry.FullName is "announcements.json" or "announcement-confirmations.json")
                {
                    Assert.Equal(1, doc.RootElement.GetArrayLength());
                }

                if (entry.FullName == "messages-0001.json")
                {
                    Assert.Equal(3, doc.RootElement.GetArrayLength());
                    Assert.Contains(doc.RootElement.EnumerateArray(), static m => m.GetProperty("recalledAt").ValueKind != JsonValueKind.Null);
                }
            }
        }
    }

    [Fact]
    public async Task Export_HoldsWhatTheMemberWrote_AndNothingOfOthers()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-wrote").ConfigureAwait(true);
        (_, OrganizationId elsewhere, _) = await this.SeedAsync("ds-wrote-b").ConfigureAwait(true);
        WrittenSeed seed = await this.SeedWrittenAsync(organization, member).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.Export).ConfigureAwait(true);

        using MemoryStream buffer = new();
        _ = await new DataSubjectExportBuilder(store.DataSubjects.Exports, new FakeTimeProvider(s_now))
            .BuildAsync(request, buffer, DataSubjectPolicy.DefaultExportMaxBytes, CancellationToken.None).ConfigureAwait(true);
        buffer.Position = 0;
        using ZipArchive zip = new(buffer, ZipArchiveMode.Read);

        using JsonDocument board = await ReadEntryAsync(zip, "board-items.json").ConfigureAwait(true);
        Assert.Equal([seed.NoteId, seed.ReminderInDeletedRoomId], board.RootElement.EnumerateArray().Select(static e => e.GetProperty("boardItemId").GetGuid()));
        JsonElement note = board.RootElement[0];
        Assert.Equal(seed.Room, note.GetProperty("roomId").GetGuid());
        Assert.Equal(1, note.GetProperty("kind").GetInt16());
        Assert.Equal("own note", note.GetProperty("title").GetString());
        Assert.Equal("own content", note.GetProperty("content").GetString());
        Assert.Equal(JsonValueKind.Null, note.GetProperty("dueAt").ValueKind);
        Assert.True(note.GetProperty("pinned").GetBoolean());
        Assert.Equal("2026-12-17T10:00:00Z", note.GetProperty("createdAt").GetString());
        Assert.Equal("2026-12-17T11:00:00Z", note.GetProperty("updatedAt").GetString());
        JsonElement reminder = board.RootElement[1];
        Assert.Equal(seed.DeletedRoom, reminder.GetProperty("roomId").GetGuid());
        Assert.Equal("2026-12-20T08:00:00Z", reminder.GetProperty("dueAt").GetString());
        Assert.False(reminder.GetProperty("pinned").GetBoolean());

        using JsonDocument requests = await ReadEntryAsync(zip, "friend-requests.json").ConfigureAwait(true);
        Assert.Equal(2, requests.RootElement.GetArrayLength());
        JsonElement sent = requests.RootElement[0];
        Assert.Equal("sent", sent.GetProperty("direction").GetString());
        Assert.Equal(seed.Other, sent.GetProperty("otherMemberId").GetGuid());
        Assert.Equal("own greeting", sent.GetProperty("greeting").GetString());
        Assert.Equal("own source", sent.GetProperty("source").GetString());
        Assert.Equal(2, sent.GetProperty("status").GetInt16());
        Assert.Equal("2026-12-17T10:00:00Z", sent.GetProperty("createdAt").GetString());
        Assert.Equal("2026-12-17T11:00:00Z", sent.GetProperty("updatedAt").GetString());
        JsonElement received = requests.RootElement[1];
        Assert.Equal("received", received.GetProperty("direction").GetString());
        Assert.Equal(seed.Third, received.GetProperty("otherMemberId").GetGuid());
        Assert.False(received.TryGetProperty("greeting", out _));
        Assert.False(received.TryGetProperty("source", out _));

        // Not only unwritten: the statement does not hand the other person's words to the process.
        IReadOnlyList<DataSubjectExportFriendRequest> rows = await store.DataSubjects.Exports
            .ListExportFriendRequestsAsync(organization, member).ConfigureAwait(true);
        Assert.Null(rows[1].Greeting);
        Assert.Null(rows[1].Source);

        using JsonDocument labels = await ReadEntryAsync(zip, "conversation-labels.json").ConfigureAwait(true);
        JsonElement label = Assert.Single(labels.RootElement.EnumerateArray());
        Assert.Equal(seed.LabelId, label.GetProperty("labelId").GetGuid());
        Assert.Equal("own label", label.GetProperty("name").GetString());
        Assert.Equal(3, label.GetProperty("colorIndex").GetInt16());
        Assert.Equal(7, label.GetProperty("sortOrder").GetInt32());
        Assert.Equal("2026-12-17T10:00:00Z", label.GetProperty("updatedAt").GetString());

        using JsonDocument reactions = await ReadEntryAsync(zip, "reactions.json").ConfigureAwait(true);
        JsonElement reaction = Assert.Single(reactions.RootElement.EnumerateArray());
        Assert.Equal(seed.Room, reaction.GetProperty("roomId").GetGuid());
        Assert.Equal(seed.Message, reaction.GetProperty("messageId").GetGuid());
        Assert.Equal("own", reaction.GetProperty("emoji").GetString());
        Assert.Equal("2026-12-17T10:00:00Z", reaction.GetProperty("reactedAt").GetString());

        // A superuser reads past row-level security, so only the organization in each statement keeps these empty.
        PostgresDataSubjectExportReader unguarded = new(_adminDataSource!);
        Assert.Empty(await unguarded.ListExportBoardItemsAsync(elsewhere, member).ConfigureAwait(true));
        Assert.Empty(await unguarded.ListExportFriendRequestsAsync(elsewhere, member).ConfigureAwait(true));
        Assert.Empty(await unguarded.ListExportConversationLabelsAsync(elsewhere, member).ConfigureAwait(true));
        Assert.Empty(await unguarded.ListExportReactionsAsync(elsewhere, member).ConfigureAwait(true));
        Assert.Equal(2, (await unguarded.ListExportBoardItemsAsync(organization, member).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task Erasure_KeepsTheBoardItem_WithoutTheAuthorsName()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-board").ConfigureAwait(true);
        WrittenSeed seed = await this.SeedWrittenAsync(organization, member).ConfigureAwait(true);
        PostgresRoomBoardStore board = new(_runtimeDataSource!);
        RoomBoardItemRecord before = Assert.Single(await board.ListRoomBoardItemsAsync(organization, new RoomId(seed.Room)).ConfigureAwait(true), i => i.AuthorId == member);
        Assert.Equal("Member", before.AuthorName);
        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);

        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        RoomBoardItemRecord after = Assert.Single(await board.ListRoomBoardItemsAsync(organization, new RoomId(seed.Room)).ConfigureAwait(true), i => i.AuthorId == member);
        Assert.Equal(seed.NoteId, after.Id.Value);
        Assert.Equal("own content", after.Content);
        Assert.Equal(string.Empty, after.AuthorName);
    }

    [Fact]
    public async Task CompleteExport_CommitsObjectAndRequest_AndExpiryQueuesDeletion()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-complete").ConfigureAwait(true);
        PostgresDataSubjectStores ds = store.DataSubjects;
        DataSubjectRequest request = await ClaimedAsync(ds.Requests, organization, member, DataSubjectRequestKind.Export).ConfigureAwait(true);
        StorageObjectId objectId = new(request.Id);
        StorageObjectRecord pending = new()
        {
            OrganizationId = organization,
            Id = objectId,
            UploaderId = member,
            Purpose = StorageObjectPurpose.DataExport,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(organization, StorageObjectPurpose.DataExport, objectId),
            OriginalFileName = "member-export.zip",
            ContentType = "application/zip",
            SizeBytes = 10,
            CreatedAt = s_now,
        };
        await ds.Requests.EnsureExportObjectAsync(pending).ConfigureAwait(true);
        await ds.Requests.EnsureExportObjectAsync(pending with { SizeBytes = 20 }).ConfigureAwait(true);
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object WHERE id = @i", ("i", objectId.Value)).ConfigureAwait(true));

        DataSubjectRequest completed = request with
        {
            Status = DataSubjectRequestStatus.Completed,
            Phase = 4,
            CompletedAt = s_now,
            ExpiresAt = s_now.AddDays(7),
            LockedUntil = null,
            ResultObjectId = objectId,
            ResultSizeBytes = 20,
        };
        AuditLogEntry audit = AuditLogEntry.Create(organization, member, AuditAction.DataSubjectExportGenerated, s_now, targetMemberId: member, targetKind: AuditTargetKind.DataSubjectRequest, targetId: request.Id);
        Assert.True(await ds.Requests.CompleteExportAsync(completed, audit, s_now).ConfigureAwait(true));
        Assert.False(await ds.Requests.CompleteExportAsync(completed, audit, s_now).ConfigureAwait(true));

        Assert.Equal((short)StorageObjectStatus.Committed, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", objectId.Value)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = @a", ("a", (short)AuditAction.DataSubjectExportGenerated)).ConfigureAwait(true));
        Assert.Empty(await ds.Requests.ListExpiredExportsAsync(organization, s_now.AddDays(6), 10).ConfigureAwait(true));
        DataSubjectRequest expired = Assert.Single(await ds.Requests.ListExpiredExportsAsync(organization, s_now.AddDays(8), 10).ConfigureAwait(true));

        Assert.True(await ds.Requests.QueueObjectDeletionAsync(organization, objectId, s_now.AddDays(8)).ConfigureAwait(true));
        Assert.True(await ds.Requests.SaveAsync(expired with { Status = DataSubjectRequestStatus.Expired }, null).ConfigureAwait(true));
        Assert.Equal((short)StorageObjectStatus.PendingDelete, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", objectId.Value)).ConfigureAwait(true));

        // A stale copy can never move a finished request back to running.
        Assert.False(await ds.Requests.SaveAsync(request with { Status = DataSubjectRequestStatus.Running }, null).ConfigureAwait(true));
        Assert.Equal(DataSubjectRequestStatus.Expired, (await ds.Requests.GetAsync(organization, request.Id).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task CrossOrganization_ExportAndErasure_AreInvisible()
    {
        (PostgresIdentityStores store, OrganizationId organizationA, MemberId memberA) = await this.SeedAsync("ds-iso-x-a").ConfigureAwait(true);
        (_, OrganizationId organizationB, _) = await this.SeedAsync("ds-iso-x-b").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organizationA, memberA).ConfigureAwait(true);
        PostgresDataSubjectStores ds = store.DataSubjects;

        Assert.Null(await ds.Exports.GetExportProfileAsync(organizationB, memberA).ConfigureAwait(true));
        Assert.Empty(await ds.Exports.ListExportMessagesAsync(organizationB, memberA, DateTimeOffset.MinValue, Guid.Empty, 100).ConfigureAwait(true));
        Assert.Empty(await ds.Exports.ListExportAttachmentsAsync(organizationB, memberA).ConfigureAwait(true));
        Assert.Empty(await ds.Exports.ListExportSessionsAsync(organizationB, memberA).ConfigureAwait(true));
        Assert.Empty((await ds.Erasure.ScrubMemberAsync(organizationB, memberA, s_now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted).ConfigureAwait(true)).RevokedSessions);
        Assert.Equal(0, await ds.Erasure.DeleteMemberRelationsBatchAsync(organizationB, memberA, 100).ConfigureAwait(true));
        Assert.Equal(0, await ds.Erasure.QueueMemberProfileObjectsAsync(organizationB, memberA, s_now).ConfigureAwait(true));

        Assert.False(await ds.State.IsMemberErasedAsync(organizationA, memberA).ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync<long>("SELECT count(*) FROM message WHERE sender_id = @m", ("m", memberA.Value)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_ScrubsContactAndIdentities_AndBlanksInboundOnly()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId admin) = await this.SeedAsync("ds-contact").ConfigureAwait(true);
        ContactSeed seed = await this.SeedContactAsync(organization, admin).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedContactAsync(store.DataSubjects.Requests, organization, admin, seed.ContactId).ConfigureAwait(true);
        await this.ExecAsync("UPDATE omni_message SET attachment_removed_at = now(), attachment_removed_by = @m WHERE direction = 1 AND seq = 1", ("m", admin.Value)).ConfigureAwait(true);

        DataSubjectRequest done = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, done.Status);
        Assert.True(await this.ScalarAsync<bool>("SELECT attachment_removed_at IS NULL AND attachment_removed_by IS NULL FROM omni_message WHERE direction = 1 AND seq = 1").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT display_name = '' AND display_name_override IS NULL AND provider_display_name = '' AND phone IS NULL AND avatar_object_id IS NULL AND avatar_source_hash IS NULL AND erased_at IS NOT NULL FROM omni_contact WHERE id = @c", ("c", seed.ContactId)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT display_name = '' AND erased_at IS NOT NULL FROM omni_contact WHERE id = @c", ("c", seed.MergedContactId)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT display_name = '' AND avatar_url IS NULL AND provider_user_id = 'erased:' || id::text FROM omni_channel_identity WHERE contact_id = @c", ("c", seed.ContactId)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT body = '' AND attachment_object_id IS NULL AND attachment_file_name = '' AND attachment_size_bytes = 0 FROM omni_message WHERE direction = 1 AND seq = 1", ("c", seed.ContactId)).ConfigureAwait(true));
        Assert.Equal((short)StorageObjectStatus.PendingDelete, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", seed.InboundMedia)).ConfigureAwait(true));
        Assert.Equal((short)StorageObjectStatus.PendingDelete, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", seed.AvatarMedia)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = @a AND target_id = @c", ("a", (short)AuditAction.ContactErased), ("c", seed.ContactId)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_LeavesOutboundAndNotesUntouched()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId admin) = await this.SeedAsync("ds-contact-out").ConfigureAwait(true);
        ContactSeed seed = await this.SeedContactAsync(organization, admin).ConfigureAwait(true);
        string before = await this.ScalarAsync<string>("SELECT string_agg(seq || ':' || body, '|' ORDER BY seq) FROM omni_message WHERE direction IN (2, 3)").ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedContactAsync(store.DataSubjects.Requests, organization, admin, seed.ContactId).ConfigureAwait(true);

        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("2:reply|3:internal note", before);
        Assert.Equal(before, await this.ScalarAsync<string>("SELECT string_agg(seq || ':' || body, '|' ORDER BY seq) FROM omni_message WHERE direction IN (2, 3)").ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_ReplacesProviderUserId_SoNewInboundCreatesNewContact()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId admin) = await this.SeedAsync("ds-contact-new").ConfigureAwait(true);
        ContactSeed seed = await this.SeedContactAsync(organization, admin).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedContactAsync(store.DataSubjects.Requests, organization, admin, seed.ContactId).ConfigureAwait(true);
        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Guid freshContact = Guid.NewGuid();
        await this.ExecAsync("INSERT INTO omni_contact (organization_id, id, display_name) VALUES (@o, @c, 'Fresh')", ("o", organization.Value), ("c", freshContact)).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name) VALUES (@o, @i, @c, @a, 'zalo-123', 'Fresh')",
            ("o", organization.Value),
            ("i", Guid.NewGuid()),
            ("c", freshContact),
            ("a", seed.AccountId)).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_channel_identity WHERE provider_user_id = 'zalo-123'").ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_UnderLegalHold_IsBlocked()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId admin) = await this.SeedAsync("ds-contact-hold").ConfigureAwait(true);
        ContactSeed seed = await this.SeedContactAsync(organization, admin).ConfigureAwait(true);
        await this.ExecAsync("UPDATE organization SET legal_hold = true WHERE id = @o", ("o", organization.Value)).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedContactAsync(store.DataSubjects.Requests, organization, admin, seed.ContactId).ConfigureAwait(true);

        DataSubjectRequest result = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Blocked, result.Status);
        Assert.False(await this.ScalarAsync<bool>("SELECT erased_at IS NOT NULL FROM omni_contact WHERE id = @c", ("c", seed.ContactId)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = @a", ("a", (short)AuditAction.DataSubjectRequestBlocked)).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactErasure_Rerun_IsNoOp()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId admin) = await this.SeedAsync("ds-contact-rerun").ConfigureAwait(true);
        ContactSeed seed = await this.SeedContactAsync(organization, admin).ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedContactAsync(store.DataSubjects.Requests, organization, admin, seed.ContactId).ConfigureAwait(true);
        DataSubjectErasureRunner runner = new(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now));
        _ = await runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);
        string snapshot = await this.ContactSnapshotAsync().ConfigureAwait(true);

        // A stale copy of the request (phase 0) replays every phase against already-erased rows.
        _ = await runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(snapshot, await this.ContactSnapshotAsync().ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = @a", ("a", (short)AuditAction.ContactErased)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Timeline_AfterErasure_FlagsSenderErased_AndBodiesAreUnchanged()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-timeline").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        Guid room = await this.ScalarAsync<Guid>("SELECT room_id FROM room_member WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true);
        Guid other = await this.ScalarAsync<Guid>("SELECT id FROM member WHERE email_normalized = 'other@x.vn'").ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, created_at) VALUES (@o, @i, @r, 4, 4, @x, 0, 'from other', now())",
            ("o", organization.Value),
            ("i", Guid.CreateVersion7()),
            ("r", room),
            ("x", other)).ConfigureAwait(true);

        IReadOnlyList<(Guid Sender, bool Erased, string? Body)> before = await this.ReadTimelineAsync(organization, room, member).ConfigureAwait(true);
        Assert.All(before, row => Assert.False(row.Erased));

        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);
        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        IReadOnlyList<(Guid Sender, bool Erased, string? Body)> after = await this.ReadTimelineAsync(organization, room, member).ConfigureAwait(true);
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < after.Count; i++)
        {
            Assert.Equal(before[i].Sender, after[i].Sender);
            Assert.Equal(before[i].Body, after[i].Body);
            Assert.Equal(after[i].Sender == member.Value, after[i].Erased);
        }
    }

    [Fact]
    public async Task ContactErasure_ScrubsInboundEventPayloadAndThreadId_KeepsDedupeRows()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId admin) = await this.SeedAsync("ds-contact-events").ConfigureAwait(true);
        ContactSeed seed = await this.SeedContactAsync(organization, admin).ConfigureAwait(true);
        Guid processed = Guid.CreateVersion7();
        Guid unrelated = Guid.CreateVersion7();
        Guid pending = Guid.CreateVersion7();
        foreach ((Guid id, string key, string payload, string processedAt) in new[]
        {
            (processed, "evt-1", "{\"sender\":{\"id\":\"zalo-123\"},\"text\":\"xin chào\"}", "now()"),
            (unrelated, "evt-2", "{\"sender\":{\"id\":\"zalo-999\"},\"text\":\"other customer\"}", "now()"),
            (pending, "evt-3", "{\"sender\":{\"id\":\"zalo-123\"},\"text\":\"still queued\"}", "NULL"),
        })
        {
            await this.ExecAsync(
                $"INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, processed_at) VALUES (@o, @i, @a, @k, @p::jsonb, {processedAt})",
                ("o", organization.Value),
                ("i", id),
                ("a", seed.AccountId),
                ("k", key),
                ("p", payload)).ConfigureAwait(true);
        }

        DataSubjectRequest request = await ClaimedContactAsync(store.DataSubjects.Requests, organization, admin, seed.ContactId).ConfigureAwait(true);
        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("{}", await this.ScalarAsync<string>("SELECT payload::text FROM omni_inbound_event WHERE id = @i", ("i", processed)).ConfigureAwait(true));
        Assert.Contains("zalo-999", await this.ScalarAsync<string>("SELECT payload::text FROM omni_inbound_event WHERE id = @i", ("i", unrelated)).ConfigureAwait(true), StringComparison.Ordinal);
        Assert.Contains("still queued", await this.ScalarAsync<string>("SELECT payload::text FROM omni_inbound_event WHERE id = @i", ("i", pending)).ConfigureAwait(true), StringComparison.Ordinal);
        Assert.Equal(3L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_inbound_event WHERE organization_id = @o", ("o", organization.Value)).ConfigureAwait(true));
        Assert.Equal("evt-1", await this.ScalarAsync<string>("SELECT provider_event_key FROM omni_inbound_event WHERE id = @i", ("i", processed)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT provider_thread_id = 'erased:' || id::text FROM omni_conversation WHERE contact_id = @c", ("c", seed.ContactId)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_CancelsExports_AndQueuesTheirZipObjectsForDeletion()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-erase-exports").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        DataSubjectRequest erasure = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);
        Guid zip = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, @m, 6, 'k/zip', 'z.zip', 'application/zip', 5, 2, now())",
            ("o", organization.Value),
            ("i", zip),
            ("m", member.Value)).ConfigureAwait(true);
        DataSubjectRequest finished = NewRequest(organization, member, DataSubjectRequestKind.Export, s_now.AddMinutes(-5));
        DataSubjectRequest queued = NewRequest(organization, member, DataSubjectRequestKind.Export, s_now.AddMinutes(-1));
        _ = await store.DataSubjects.Requests.InsertAsync(finished, null).ConfigureAwait(true);
        _ = await store.DataSubjects.Requests.SaveAsync(
            finished with { Status = DataSubjectRequestStatus.Completed, ResultObjectId = new StorageObjectId(zip), ExpiresAt = s_now.AddDays(3), CompletedAt = s_now },
            null).ConfigureAwait(true);
        _ = await store.DataSubjects.Requests.InsertAsync(queued, null).ConfigureAwait(true);

        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(erasure, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal((short)StorageObjectStatus.PendingDelete, await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", zip)).ConfigureAwait(true));
        Assert.Equal((short)DataSubjectRequestStatus.Expired, await this.ScalarAsync<short>("SELECT status FROM data_subject_request WHERE id = @i", ("i", finished.Id)).ConfigureAwait(true));
        Assert.Equal((short)DataSubjectRequestStatus.Failed, await this.ScalarAsync<short>("SELECT status FROM data_subject_request WHERE id = @i", ("i", queued.Id)).ConfigureAwait(true));
        Assert.Equal((short)DataSubjectFailureCode.Cancelled, await this.ScalarAsync<short>("SELECT failure_code FROM data_subject_request WHERE id = @i", ("i", queued.Id)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Save_IsCompareAndSet_PhaseNeverMovesBackwards_AndFinishedRequestsStayFinished()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-cas").ConfigureAwait(true);
        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);
        _ = await store.DataSubjects.Requests.SaveAsync(request with { Phase = 3 }, null).ConfigureAwait(true);

        _ = await store.DataSubjects.Requests.SaveAsync(request with { Phase = 1, Status = DataSubjectRequestStatus.Queued }, null).ConfigureAwait(true);

        DataSubjectRequest afterStale = (await store.DataSubjects.Requests.GetAsync(organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal((short)3, afterStale.Phase);

        _ = await store.DataSubjects.Requests.SaveAsync(afterStale with { Status = DataSubjectRequestStatus.Completed, Phase = 4, CompletedAt = s_now }, null).ConfigureAwait(true);
        bool revived = await store.DataSubjects.Requests.SaveAsync(request with { Phase = 1, Status = DataSubjectRequestStatus.Queued }, null).ConfigureAwait(true);

        Assert.False(revived);
        DataSubjectRequest final = (await store.DataSubjects.Requests.GetAsync(organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Completed, final.Status);
        Assert.Equal((short)4, final.Phase);
    }

    [Fact]
    public async Task Scrub_RevokesEverySessionInTheSameTransaction_AndRerunReportsNoneButStaysRevoked()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-revoke").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);

        IReadOnlyList<DeviceSessionId> first = (await store.DataSubjects.Erasure.ScrubMemberAsync(organization, member, s_now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted).ConfigureAwait(true)).RevokedSessions;
        IReadOnlyList<DeviceSessionId> second = (await store.DataSubjects.Erasure.ScrubMemberAsync(organization, member, s_now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted).ConfigureAwait(true)).RevokedSessions;

        _ = Assert.Single(first);
        Assert.Empty(second);
        Assert.True(await this.ScalarAsync<bool>("SELECT bool_and(revoked_at IS NOT NULL) FROM device_session WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true));
    }

    [Fact]
    public async Task SearchMessagesAllRooms_FlagsSenderErased_LikeTheOtherReadPaths()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("ds-search").ConfigureAwait(true);
        _ = await this.SeedMemberDataAsync(organization, member).ConfigureAwait(true);
        Guid room = await this.ScalarAsync<Guid>("SELECT room_id FROM room_member WHERE member_id = @m", ("m", member.Value)).ConfigureAwait(true);
        Guid other = await this.ScalarAsync<Guid>("SELECT id FROM member WHERE email_normalized = 'other@x.vn'").ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, created_at) VALUES (@o, @i, @r, 5, 5, @x, 0, 'hello again', now())",
            ("o", organization.Value),
            ("i", Guid.CreateVersion7()),
            ("r", room),
            ("x", other)).ConfigureAwait(true);
        Nx.Infrastructure.Persistence.Chat.Messages.PostgresMessageSearchStore search = new(_runtimeDataSource!);

        IReadOnlyList<Nx.Domain.Chat.Messages.MessageRecord> before = await search.SearchMessagesAllRoomsAsync(organization, member, "hello", null, null, null, 50).ConfigureAwait(true);
        Assert.Equal(2, before.Count);
        Assert.All(before, static m => Assert.False(m.SenderErased));

        DataSubjectRequest request = await ClaimedAsync(store.DataSubjects.Requests, organization, member, DataSubjectRequestKind.MemberErasure).ConfigureAwait(true);
        _ = await new DataSubjectErasureRunner(store.DataSubjects.Requests, store.DataSubjects.State, store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now)).RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        IReadOnlyList<Nx.Domain.Chat.Messages.MessageRecord> after = await search.SearchMessagesAllRoomsAsync(organization, member, "hello", null, null, null, 50).ConfigureAwait(true);
        Assert.Equal(2, after.Count);
        Assert.All(after, m => Assert.Equal(m.SenderId == member, m.SenderErased));
        Assert.Contains(after, static m => m.SenderErased);
        Assert.Contains(after, static m => !m.SenderErased);
    }

    private async Task<IReadOnlyList<(Guid Sender, bool Erased, string? Body)>> ReadTimelineAsync(OrganizationId organization, Guid room, MemberId viewer)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(Nx.Infrastructure.Persistence.Chat.Messages.RoomTimelineSql.GetRoomHistoryBefore, conn);
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = organization.Value });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = room });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = 100L });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = 100L });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = viewer.Value });
            List<(Guid, bool, string?)> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    Nx.Domain.Chat.Messages.MessageRecord row = await Nx.Infrastructure.Persistence.Chat.ChatDataReaderMapper.ReadMessageRowAsync(reader, CancellationToken.None).ConfigureAwait(false);
                    rows.Add((row.SenderId.Value, row.SenderErased, row.Body));
                }
            }

            return rows;
        }
    }

    private static DataSubjectRequest NewRequest(OrganizationId organization, MemberId subject, DataSubjectRequestKind kind, DateTimeOffset requestedAt)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(requestedAt),
            Kind = kind,
            SubjectMemberId = subject,
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = subject,
            RequestedAt = requestedAt,
            DueAt = requestedAt.AddDays(15),
            NextAttemptAt = requestedAt,
        };

    private static async Task<DataSubjectRequest> ClaimedAsync(PostgresDataSubjectRequestStore ds, OrganizationId organization, MemberId subject, DataSubjectRequestKind kind)
    {
        _ = await ds.InsertAsync(NewRequest(organization, subject, kind, s_now), null).ConfigureAwait(false);
        return (await ds.ClaimNextAsync(organization, s_now, s_now.AddMinutes(10)).ConfigureAwait(false))!;
    }

    private static async Task<DataSubjectRequest> ClaimedContactAsync(PostgresDataSubjectRequestStore ds, OrganizationId organization, MemberId admin, Guid contactId)
    {
        DataSubjectRequest request = NewRequest(organization, admin, DataSubjectRequestKind.ContactErasure, s_now) with { SubjectMemberId = null, SubjectContactId = contactId };
        _ = await ds.InsertAsync(request, null).ConfigureAwait(false);
        return (await ds.ClaimNextAsync(organization, s_now, s_now.AddMinutes(10)).ConfigureAwait(false))!;
    }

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

    private Task<string> MessageFingerprintAsync(MemberId member)
        => this.ScalarAsync<string>(
            "SELECT COALESCE(string_agg(id || '|' || seq || '|' || mod_seq || '|' || sender_id || '|' || COALESCE(body, '<null>') || '|' || COALESCE(attachment_object_id::text, '<null>') || '|' || created_at, ';' ORDER BY seq), '') FROM message WHERE sender_id = @m",
            ("m", member.Value));

    private Task<string> ContactSnapshotAsync()
        => this.ScalarAsync<string>(
            "SELECT (SELECT string_agg(c.id || c.display_name || COALESCE(c.erased_at::text, '') || c.updated_at, ';' ORDER BY c.id) FROM omni_contact c) || '#' || (SELECT string_agg(i.id || i.provider_user_id || i.display_name, ';' ORDER BY i.id) FROM omni_channel_identity i) || '#' || (SELECT string_agg(m.seq || m.body || COALESCE(m.attachment_object_id::text, ''), ';' ORDER BY m.seq) FROM omni_message m) || '#' || (SELECT string_agg(s.id || s.status::text, ';' ORDER BY s.id) FROM storage_object s)");

    private async Task<MemberSeed> SeedMemberDataAsync(OrganizationId organization, MemberId member)
    {
        Guid o = organization.Value;
        Guid m = member.Value;
        Guid other = Guid.CreateVersion7();
        Guid room = Guid.CreateVersion7();
        Guid avatar = Guid.CreateVersion7();
        Guid chat = Guid.CreateVersion7();
        Guid session = Guid.CreateVersion7();
        Guid low = other.CompareTo(m) < 0 ? other : m;
        Guid high = other.CompareTo(m) < 0 ? m : other;

        await this.ExecAsync(
            "INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES (@o, @x, 'Other', 'other@x.vn', 1, 2, now())",
            ("o", o),
            ("x", other)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO room (organization_id, id, kind, name, created_by) VALUES (@o, @r, 2, 'general', @m)", ("o", o), ("r", room), ("m", m)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO room_member (organization_id, room_id, member_id) VALUES (@o, @r, @m)", ("o", o), ("r", room), ("m", m)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, @m, NULL, 1, 'k/avatar', 'a.png', 'image/png', 5, 2, now())",
            ("o", o),
            ("i", avatar),
            ("m", m)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, @m, @r, 4, 'k/chat', 'doc.pdf', 'application/pdf', 5, 2, now())",
            ("o", o),
            ("i", chat),
            ("m", m),
            ("r", room)).ConfigureAwait(false);
        await this.ExecAsync(
            "UPDATE member SET phone_number = '0909000111', bio_description = 'bio', avatar_object_id = @a, last_seen_at = now() WHERE id = @m",
            ("a", avatar),
            ("m", m)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, created_at) VALUES (@o, @i, @r, 1, 1, @m, 0, 'hello', now() - interval '3 minutes')",
            ("o", o),
            ("i", Guid.CreateVersion7()),
            ("r", room),
            ("m", m)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, attachment_count, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, created_at) VALUES (@o, @i, @r, 2, 2, @m, 0, 'see file', 1, @a, 'doc.pdf', 'application/pdf', 5, now() - interval '2 minutes')",
            ("o", o),
            ("i", Guid.CreateVersion7()),
            ("r", room),
            ("m", m),
            ("a", chat)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, recalled_at, recalled_by, created_at) VALUES (@o, @i, @r, 3, 3, @m, 0, NULL, now(), @m, now() - interval '1 minute')",
            ("o", o),
            ("i", Guid.CreateVersion7()),
            ("r", room),
            ("m", m)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at) VALUES (@o, @s, @m, @d, 'iPhone', decode('0102030405', 'hex'), now() + interval '1 day', now() + interval '30 days')",
            ("o", o),
            ("s", session),
            ("m", m),
            ("d", Guid.NewGuid())).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO device_session_token_lookup (token_hash, organization_id, session_id) VALUES (decode('0a0b0c', 'hex'), @o, @s)", ("o", o), ("s", session)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO push_device (organization_id, id, member_id, device_session_id, provider, platform, token) VALUES (@o, @i, @m, @s, 1, 1, 'tok')", ("o", o), ("i", Guid.CreateVersion7()), ("m", m), ("s", session)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO friendship (organization_id, member_low_id, member_high_id) VALUES (@o, @l, @h)", ("o", o), ("l", low), ("h", high)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO friend_request (organization_id, id, sender_id, recipient_id) VALUES (@o, @i, @m, @x)", ("o", o), ("i", Guid.CreateVersion7()), ("m", m), ("x", other)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO room_invitation (organization_id, id, room_id, inviter_id, invitee_id) VALUES (@o, @i, @r, @x, @m)", ("o", o), ("i", Guid.CreateVersion7()), ("r", room), ("x", other), ("m", m)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO conversation_label (organization_id, member_id, id, name) VALUES (@o, @m, @i, 'Work')", ("o", o), ("m", m), ("i", Guid.CreateVersion7())).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason) VALUES (@o, @i, @m, @r, 1, 1)", ("o", o), ("i", Guid.CreateVersion7()), ("m", m), ("r", room)).ConfigureAwait(false);
        Guid announcement = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO announcement (organization_id, id, author_member_id, title, body, level, starts_at, ends_at, created_at, updated_at) VALUES (@o, @i, @m, 'Holiday', 'Closed', 1, now(), now() + interval '1 day', now(), now())", ("o", o), ("i", announcement), ("m", m)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO announcement_receipt (organization_id, announcement_id, member_id, created_at) VALUES (@o, @i, @m, now())", ("o", o), ("i", announcement), ("m", m)).ConfigureAwait(false);
        return new MemberSeed(avatar, chat);
    }

    private async Task<ContactSeed> SeedContactAsync(OrganizationId organization, MemberId admin)
    {
        Guid o = organization.Value;
        Guid account = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        Guid merged = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        Guid inboundMedia = Guid.CreateVersion7();
        Guid avatarMedia = Guid.CreateVersion7();

        await this.ExecAsync(
            "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES (@o, @a, 1, 'Zalo', 2, @m)",
            ("o", o),
            ("a", account),
            ("m", admin.Value)).ConfigureAwait(false);
        foreach ((Guid id, string key) in new[] { (inboundMedia, "k/in"), (avatarMedia, "k/av") })
        {
            await this.ExecAsync(
                "INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, NULL, 5, @k, 'f.jpg', 'image/jpeg', 5, 2, now())",
                ("o", o),
                ("i", id),
                ("k", key)).ConfigureAwait(false);
        }

        await this.ExecAsync(
            "INSERT INTO omni_contact (organization_id, id, display_name, display_name_override, provider_display_name, phone, avatar_object_id, avatar_source_hash) VALUES (@o, @c, 'Khách A', 'Anh A', 'Khach A', '0909111222', @a, 'hash')",
            ("o", o),
            ("c", contact),
            ("a", avatarMedia)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_contact (organization_id, id, display_name, merged_into_id) VALUES (@o, @c, 'Khách A cũ', @t)",
            ("o", o),
            ("c", merged),
            ("t", contact)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name, avatar_url) VALUES (@o, @i, @c, @a, 'zalo-123', 'Khách A', 'https://cdn.example/a.png')",
            ("o", o),
            ("i", Guid.CreateVersion7()),
            ("c", contact),
            ("a", account)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state) VALUES (@o, @v, @a, @c, 'thread-1', 1)",
            ("o", o),
            ("v", conversation),
            ("a", account),
            ("c", contact)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state) VALUES (@o, @v, 1, @i, 1, 'xin chào', @m, 'f.jpg', 'image/jpeg', 5, 2)",
            ("o", o),
            ("v", conversation),
            ("i", Guid.CreateVersion7()),
            ("m", inboundMedia)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state) VALUES (@o, @v, 2, @i, 2, 'reply', 2)",
            ("o", o),
            ("v", conversation),
            ("i", Guid.CreateVersion7())).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state) VALUES (@o, @v, 3, @i, 3, 'internal note', 2)",
            ("o", o),
            ("v", conversation),
            ("i", Guid.CreateVersion7())).ConfigureAwait(false);
        return new ContactSeed(account, contact, merged, inboundMedia, avatarMedia);
    }

    private sealed record MemberSeed(Guid Avatar, Guid ChatAttachment);

    private sealed record ContactSeed(Guid AccountId, Guid ContactId, Guid MergedContactId, Guid InboundMedia, Guid AvatarMedia);

    private sealed class NoopRealtime : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private static async Task<JsonDocument> ReadEntryAsync(ZipArchive zip, string name)
    {
        Stream stream = await zip.GetEntry(name)!.OpenAsync().ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        }
    }

    private sealed record WrittenSeed(Guid Room, Guid DeletedRoom, Guid Other, Guid Third, Guid Message, Guid NoteId, Guid ReminderInDeletedRoomId, Guid LabelId);

    // The member and two others in one room, each of the four kinds written by the member and by somebody else.
    private async Task<WrittenSeed> SeedWrittenAsync(OrganizationId organization, MemberId member)
    {
        Guid o = organization.Value;
        Guid m = member.Value;
        WrittenSeed seed = new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7());
        DateTimeOffset at = s_now.AddHours(-2);
        DateTimeOffset later = s_now.AddHours(-1);
        foreach ((Guid id, string mail) in new[] { (seed.Other, "other"), (seed.Third, "third") })
        {
            await this.ExecAsync(
                "INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, created_at) VALUES (@o, @x, 'Other', @e, 1, 2, now())",
                ("o", o),
                ("x", id),
                ("e", $"{mail}-{o:N}@x.vn")).ConfigureAwait(false);
        }

        await this.ExecAsync("INSERT INTO room (organization_id, id, kind, name, created_by) VALUES (@o, @r, 3, 'room', @m)", ("o", o), ("r", seed.Room), ("m", m)).ConfigureAwait(false);
        await this.ExecAsync("INSERT INTO room (organization_id, id, kind, name, created_by, archived_at) VALUES (@o, @r, 3, 'gone', @m, now())", ("o", o), ("r", seed.DeletedRoom), ("m", m)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, created_at) VALUES (@o, @i, @r, 1, 1, @w, 0, 'hello', now())",
            ("o", o),
            ("r", seed.Room),
            ("i", seed.Message),
            ("w", seed.Other)).ConfigureAwait(false);

        const string Board = "INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at) VALUES (@o, @i, @r, @w, @k, @t, @c, @d, @p, @a, @u)";
        foreach ((Guid id, Guid room, Guid author, short kind, string title, string content, object due, bool pinned, DateTimeOffset created) in new[]
        {
            (seed.NoteId, seed.Room, m, (short)1, "own note", "own content", (object)DBNull.Value, true, at),
            (seed.ReminderInDeletedRoomId, seed.DeletedRoom, m, (short)2, "own reminder", "", new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero), false, later),
            (Guid.CreateVersion7(), seed.Room, seed.Other, (short)1, "their note", "their content", DBNull.Value, false, at),
        })
        {
            await this.ExecAsync(Board, ("o", o), ("i", id), ("r", room), ("w", author), ("k", kind), ("t", title), ("c", content), ("d", due), ("p", pinned), ("a", created), ("u", later)).ConfigureAwait(false);
        }

        const string Request = "INSERT INTO friend_request (organization_id, id, sender_id, recipient_id, greeting, source, status, created_at, updated_at) VALUES (@o, @i, @s, @r, @g, @c, @t, @a, @u)";
        foreach ((Guid sender, Guid recipient, string greeting, string source, short status, DateTimeOffset created) in new[]
        {
            (m, seed.Other, "own greeting", "own source", (short)2, at),
            (seed.Third, m, "received greeting", "their source", (short)1, later),
            (seed.Other, seed.Third, "greeting between others", "their source", (short)1, at),
        })
        {
            await this.ExecAsync(Request, ("o", o), ("i", Guid.CreateVersion7()), ("s", sender), ("r", recipient), ("g", greeting), ("c", source), ("t", status), ("a", created), ("u", later)).ConfigureAwait(false);
        }

        foreach ((Guid owner, Guid id, string name) in new[] { (m, seed.LabelId, "own label"), (seed.Other, Guid.CreateVersion7(), "their label") })
        {
            await this.ExecAsync(
                "INSERT INTO conversation_label (organization_id, member_id, id, name, color_index, sort_order, updated_at) VALUES (@o, @w, @i, @n, 3, 7, @a)",
                ("o", o),
                ("w", owner),
                ("i", id),
                ("n", name),
                ("a", at)).ConfigureAwait(false);
        }

        foreach ((Guid who, string emoji) in new[] { (m, "own"), (seed.Other, "theirs") })
        {
            await this.ExecAsync(
                "INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at) VALUES (@o, @r, @i, @w, @e, @a)",
                ("o", o),
                ("r", seed.Room),
                ("i", seed.Message),
                ("w", who),
                ("e", emoji),
                ("a", at)).ConfigureAwait(false);
        }

        return seed;
    }

    private async Task<(PostgresIdentityStores Store, OrganizationId Organization, MemberId Member)> SeedAsync(string slug)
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
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(true);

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
            }).ConfigureAwait(true);

        return (store, organization, member);
    }
}
