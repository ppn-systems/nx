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
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>
/// An organization keeps a permanent active owner whatever order disable, demotion and erasure run in, and a member
/// erasure removes the member's personal quick replies. The stores run as the runtime role.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresOwnerGuardIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresIdentityStores? _store;

    private PostgresIdentityStores Store => _store!;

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
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _store = new PostgresIdentityStores(_runtimeDataSource);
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
    public async Task Erasure_AfterTheOtherOwnerWasDisabled_IsBlocked_AndWritesNothingOfTheMember()
    {
        Organization organization = await this.SeedOrganizationAsync("og-disable").ConfigureAwait(true);
        MemberId ownerA = await this.AddMemberAsync(organization, "a", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        MemberId ownerB = await this.AddMemberAsync(organization, "b", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        DataSubjectRequest eraseB = await this.QueueErasureAsync(organization, ownerA, ownerB).ConfigureAwait(true);

        MemberMutationOutcome disabled = await this.Store.Administration.DisableMemberAsync(
            organization.Id,
            ownerA,
            SessionRevokeReason.AccountDisabled,
            s_now,
            Audit(organization, ownerB, ownerA, AuditAction.MemberDisabled)).ConfigureAwait(true);
        DataSubjectRequest result = await this.Runner().RunAsync(eraseB, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, disabled.Status);
        Assert.Equal(DataSubjectRequestStatus.Blocked, result.Status);
        Assert.Equal(1L, await this.PermanentActiveOwnersAsync(organization).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT erased_at IS NULL AND email_normalized IS NOT NULL FROM member WHERE id = @m", ("m", ownerB.Value)).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = @a AND target_member_id = @m", ("a", (short)AuditAction.DataSubjectRequestBlocked), ("m", ownerB.Value)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE action = @a", ("a", (short)AuditAction.MemberErased)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_AfterTheOtherOwnerWasDemoted_IsBlocked()
    {
        Organization organization = await this.SeedOrganizationAsync("og-demote").ConfigureAwait(true);
        MemberId ownerA = await this.AddMemberAsync(organization, "a", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        MemberId ownerB = await this.AddMemberAsync(organization, "b", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        DataSubjectRequest eraseB = await this.QueueErasureAsync(organization, ownerA, ownerB).ConfigureAwait(true);

        SetMemberRolesOutcome demoted = await this.SetRolesAsync(organization, ownerA, SystemRoleCatalog.MemberSlug, null, keepsPermanentOwnerRole: false).ConfigureAwait(true);
        DataSubjectRequest result = await this.Runner().RunAsync(eraseB, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, demoted.Status);
        Assert.Equal(DataSubjectRequestStatus.Blocked, result.Status);
        Assert.Equal(1L, await this.PermanentActiveOwnersAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoQueuedErasuresOfTheTwoOwners_OneGoesThrough_TheOtherIsBlocked()
    {
        Organization organization = await this.SeedOrganizationAsync("og-both").ConfigureAwait(true);
        MemberId ownerA = await this.AddMemberAsync(organization, "a", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        MemberId ownerB = await this.AddMemberAsync(organization, "b", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        DataSubjectRequest eraseB = await this.QueueErasureAsync(organization, ownerA, ownerB).ConfigureAwait(true);
        DataSubjectRequest eraseA = await this.QueueErasureAsync(organization, ownerB, ownerA).ConfigureAwait(true);

        DataSubjectRequest first = await this.Runner().RunAsync(eraseB, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest second = await this.Runner().RunAsync(eraseA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, first.Status);
        Assert.Equal(DataSubjectRequestStatus.Blocked, second.Status);
        Assert.Equal(1L, await this.PermanentActiveOwnersAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoScrubsOfTheTwoLastOwnersAtTheSameTime_LeaveOne()
    {
        for (int round = 0; round < 5; round++)
        {
            Organization organization = await this.SeedOrganizationAsync($"og-race-{round}").ConfigureAwait(true);
            MemberId ownerA = await this.AddMemberAsync(organization, $"a{round}", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
            MemberId ownerB = await this.AddMemberAsync(organization, $"b{round}", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
            DataSubjectRequest eraseB = await this.QueueErasureAsync(organization, ownerA, ownerB).ConfigureAwait(true);
            DataSubjectRequest eraseA = await this.QueueErasureAsync(organization, ownerB, ownerA).ConfigureAwait(true);

            DataSubjectRequest[] results = await Task.WhenAll(
                Task.Run(() => this.Runner().RunAsync(eraseB, CancellationToken.None)),
                Task.Run(() => this.Runner().RunAsync(eraseA, CancellationToken.None))).ConfigureAwait(true);

            _ = Assert.Single(results, static r => r.Status == DataSubjectRequestStatus.Completed);
            _ = Assert.Single(results, static r => r.Status == DataSubjectRequestStatus.Blocked);
            Assert.Equal(1L, await this.PermanentActiveOwnersAsync(organization).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task AnExpiringOwner_DoesNotStandInForThePermanentOne()
    {
        Organization organization = await this.SeedOrganizationAsync("og-expiry").ConfigureAwait(true);
        MemberId permanent = await this.AddMemberAsync(organization, "a", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        _ = await this.AddMemberAsync(organization, "b", SystemRoleCatalog.OwnerSlug, s_now.AddDays(30)).ConfigureAwait(true);

        MemberMutationOutcome disabled = await this.Store.Administration.DisableMemberAsync(
            organization.Id,
            permanent,
            SessionRevokeReason.AccountDisabled,
            s_now,
            Audit(organization, permanent, permanent, AuditAction.MemberDisabled)).ConfigureAwait(true);
        SetMemberRolesOutcome expiring = await this.SetRolesAsync(organization, permanent, SystemRoleCatalog.OwnerSlug, s_now.AddDays(30), keepsPermanentOwnerRole: false).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Conflict, disabled.Status);
        Assert.Equal(MemberMutationStatus.Conflict, expiring.Status);
        Assert.Equal(1L, await this.PermanentActiveOwnersAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Erasure_DeletesOnlyTheMembersPersonalQuickReplies_AndKeepsSharedAttachments()
    {
        Organization organization = await this.SeedOrganizationAsync("og-qr").ConfigureAwait(true);
        MemberId admin = await this.AddMemberAsync(organization, "admin", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        MemberId subject = await this.AddMemberAsync(organization, "subject", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId colleague = await this.AddMemberAsync(organization, "colleague", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        Organization other = await this.SeedOrganizationAsync("og-qr-other").ConfigureAwait(true);
        MemberId stranger = await this.AddMemberAsync(other, "stranger", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        Guid own = await this.AddObjectAsync(organization, subject).ConfigureAwait(true);
        Guid twice = await this.AddObjectAsync(organization, subject).ConfigureAwait(true);
        Guid sent = await this.AddObjectAsync(organization, subject).ConfigureAwait(true);
        Guid published = await this.AddObjectAsync(organization, subject).ConfigureAwait(true);
        Guid mine = await this.AddQuickReplyAsync(organization, subject, "mine", own, twice, sent, published).ConfigureAwait(true);
        _ = await this.AddQuickReplyAsync(organization, subject, "mine-too", twice).ConfigureAwait(true);
        Guid theirs = await this.AddQuickReplyAsync(organization, colleague, "theirs").ConfigureAwait(true);
        Guid shared = await this.AddQuickReplyAsync(organization, null, "shared", published).ConfigureAwait(true);
        Guid foreign = await this.AddQuickReplyAsync(other, stranger, "foreign").ConfigureAwait(true);
        await this.AddMessageWithAttachmentAsync(organization, subject, sent).ConfigureAwait(true);
        DataSubjectRequest erase = await this.QueueErasureAsync(organization, admin, subject).ConfigureAwait(true);

        DataSubjectRequest done = await this.Runner().RunAsync(erase, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, done.Status);
        List<Guid> left = await this.IdsAsync("SELECT id FROM omni_quick_reply").ConfigureAwait(true);
        Assert.Equal(new[] { theirs, shared, foreign }.Order(), left.Order());
        Assert.DoesNotContain(mine, left);
        Assert.Equal(StorageObjectStatus.PendingDelete, await this.ObjectStatusAsync(own).ConfigureAwait(true));
        Assert.Equal(StorageObjectStatus.PendingDelete, await this.ObjectStatusAsync(twice).ConfigureAwait(true));
        Assert.Equal(StorageObjectStatus.Committed, await this.ObjectStatusAsync(sent).ConfigureAwait(true));
        Assert.Equal(StorageObjectStatus.Committed, await this.ObjectStatusAsync(published).ConfigureAwait(true));
    }

    [Fact]
    public async Task Export_ContainsThePersonalQuickReplies_AndNoOneElses()
    {
        Organization organization = await this.SeedOrganizationAsync("og-export").ConfigureAwait(true);
        MemberId subject = await this.AddMemberAsync(organization, "subject", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId colleague = await this.AddMemberAsync(organization, "colleague", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        Guid attachment = await this.AddObjectAsync(organization, subject).ConfigureAwait(true);
        Guid mine = await this.AddQuickReplyAsync(organization, subject, "mine", attachment).ConfigureAwait(true);
        _ = await this.AddQuickReplyAsync(organization, colleague, "theirs").ConfigureAwait(true);
        _ = await this.AddQuickReplyAsync(organization, null, "shared").ConfigureAwait(true);

        DataSubjectExportBuilder builder = new(this.Store.DataSubjects.Exports, new FakeTimeProvider(s_now));
        using MemoryStream zipStream = new();
        _ = await builder.BuildAsync(NewRequest(organization, colleague, subject, DataSubjectRequestKind.Export), zipStream, 1_000_000, CancellationToken.None).ConfigureAwait(true);

        zipStream.Position = 0;
        using ZipArchive zip = new(zipStream, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry("quick-replies.json");
        Assert.NotNull(entry);
        Stream content = await entry!.OpenAsync().ConfigureAwait(true);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable disposing = content.ConfigureAwait(true);
        using JsonDocument document = await JsonDocument.ParseAsync(content).ConfigureAwait(true);
        JsonElement only = Assert.Single(document.RootElement.EnumerateArray().ToArray());
        Assert.Equal(mine, only.GetProperty("quickReplyId").GetGuid());
        Assert.Equal("mine", only.GetProperty("shortcut").GetString());
        Assert.Equal("body of mine", only.GetProperty("body").GetString());
        Assert.Equal(attachment, Assert.Single(only.GetProperty("attachmentObjectIds").EnumerateArray().ToArray()).GetGuid());
    }

    private DataSubjectErasureRunner Runner()
        => new(this.Store.DataSubjects.Requests, this.Store.DataSubjects.State, this.Store.DataSubjects.Erasure, new NoopRealtime(), new FakeTimeProvider(s_now));

    private static DataSubjectRequest NewRequest(Organization organization, MemberId requestedBy, MemberId subject, DataSubjectRequestKind kind)
        => new()
        {
            OrganizationId = organization.Id,
            Id = Guid.CreateVersion7(s_now),
            Kind = kind,
            SubjectMemberId = subject,
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = requestedBy,
            RequestedAt = s_now,
            DueAt = s_now.AddDays(15),
            NextAttemptAt = s_now,
        };

    private async Task<DataSubjectRequest> QueueErasureAsync(Organization organization, MemberId requestedBy, MemberId subject)
    {
        _ = await this.Store.DataSubjects.Requests
            .InsertAsync(NewRequest(organization, requestedBy, subject, DataSubjectRequestKind.MemberErasure), null)
            .ConfigureAwait(false);
        return (await this.Store.DataSubjects.Requests.ClaimNextAsync(organization.Id, s_now, s_now.AddMinutes(10)).ConfigureAwait(false))!;
    }

    private static AuditLogEntry Audit(Organization organization, MemberId actor, MemberId target, AuditAction action)
        => AuditLogEntry.Create(organization.Id, actor, action, s_now, targetMemberId: target);

    private Task<SetMemberRolesOutcome> SetRolesAsync(Organization organization, MemberId member, string slug, DateTimeOffset? expiresAt, bool keepsPermanentOwnerRole)
        => this.Store.Roles.SetMemberRolesAsync(
            organization.Id,
            member,
            [new MemberRoleAssignment(organization.Role(slug), expiresAt)],
            keepsPermanentOwnerRole,
            s_now,
            Audit(organization, member, member, AuditAction.MemberRolesUpdated), basedOn: null, null);

    private async Task<Organization> SeedOrganizationAsync(string slug)
    {
        OrganizationId id = OrganizationId.NewVersion7();
        await this.Store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = id,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(id, s_now);
        await this.Store.Roles.EnsureSystemRolesSeededAsync(id, roles).ConfigureAwait(false);
        return new Organization(id, roles);
    }

    private async Task<MemberId> AddMemberAsync(Organization organization, string name, string roleSlug, DateTimeOffset? expiresAt = null)
    {
        MemberId id = MemberId.NewVersion7();
        await this.Store.Credentials.CreateProvisionedMemberAsync(
            organization.Id,
            new MemberRecord
            {
                OrganizationId = organization.Id,
                Id = id,
                DisplayName = name,
                EmailNormalized = $"{name}-{id.Value:N}@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(organization.Role(roleSlug), expiresAt)],
            Audit(organization, id, id, AuditAction.MemberProvisioned)).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> AddObjectAsync(Organization organization, MemberId uploader)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, committed_at) VALUES (@o, @i, @m, NULL, 4, @k, 'a.png', 'image/png', 5, 2, now())",
            ("o", organization.Id.Value),
            ("i", id),
            ("m", uploader.Value),
            ("k", $"k/{id:N}")).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> AddQuickReplyAsync(Organization organization, MemberId? owner, string shortcut, params Guid[] attachments)
    {
        Guid id = Guid.CreateVersion7();
        object ownerValue = owner is { } member ? member.Value : DBNull.Value;
        await this.ExecAsync(
            "INSERT INTO omni_quick_reply (organization_id, id, scope, owner_member_id, shortcut, title, body, attachment_object_ids) VALUES (@o, @i, @s, @m, @c, @c, @b, @a)",
            ("o", organization.Id.Value),
            ("i", id),
            ("s", (short)(owner is null ? 1 : 2)),
            ("m", ownerValue),
            ("c", shortcut),
            ("b", "body of " + shortcut),
            ("a", attachments)).ConfigureAwait(false);
        return id;
    }

    private async Task AddMessageWithAttachmentAsync(Organization organization, MemberId sender, Guid attachment)
    {
        Guid room = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO room (organization_id, id, kind, name, created_by) VALUES (@o, @r, 2, 'general', @m)", ("o", organization.Id.Value), ("r", room), ("m", sender.Value)).ConfigureAwait(false);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, attachment_count, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, created_at) VALUES (@o, @i, @r, 1, 1, @m, 0, 'see', 1, @a, 'a.png', 'image/png', 5, now())",
            ("o", organization.Id.Value),
            ("i", Guid.CreateVersion7()),
            ("r", room),
            ("m", sender.Value),
            ("a", attachment)).ConfigureAwait(false);
    }

    private Task<long> PermanentActiveOwnersAsync(Organization organization)
        => this.ScalarAsync<long>(
            "SELECT count(*) FROM member m JOIN member_role mr ON mr.organization_id = m.organization_id AND mr.member_id = m.id WHERE m.organization_id = @o AND m.status = 2 AND mr.role_id = @r AND mr.expires_at IS NULL",
            ("o", organization.Id.Value),
            ("r", organization.Role(SystemRoleCatalog.OwnerSlug).Value));

    private async Task<StorageObjectStatus> ObjectStatusAsync(Guid id)
        => (StorageObjectStatus)await this.ScalarAsync<short>("SELECT status FROM storage_object WHERE id = @i", ("i", id)).ConfigureAwait(false);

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

            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task<List<Guid>> IdsAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            List<Guid> ids = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    ids.Add(reader.GetGuid(0));
                }
            }

            return ids;
        }
    }

    private sealed record Organization(OrganizationId Id, IReadOnlyList<OrganizationRoleDefinition> Roles)
    {
        public RoleId Role(string slug) => this.Roles.Single(r => r.Slug == slug).Id;
    }

    private sealed class NoopRealtime : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
