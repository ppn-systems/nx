// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.Tags;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// The audit rows of the tag, quick reply and availability stores, and the names the audit list resolves, against
/// PostgreSQL as the runtime role.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelAdminAuditStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _actor = MemberId.NewVersion7();
    private readonly MemberId _member = MemberId.NewVersion7();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresTagStore _tags = null!;
    private PostgresQuickReplyStore _replies = null!;
    private PostgresAgentAvailabilityStore _availability = null!;
    private PostgresIdentityAuditReader _audit = null!;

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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _tags = new PostgresTagStore(_runtimeDataSource);
        _replies = new PostgresQuickReplyStore(_runtimeDataSource);
        _availability = new PostgresAgentAvailabilityStore(_runtimeDataSource);
        _audit = new PostgresIdentityAuditReader(_runtimeDataSource);

        await this.SeedOrganizationAsync(_organization).ConfigureAwait(false);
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
    public async Task Tag_RowsFollowRealChangesOnly()
    {
        Guid tag = (await this.UpsertTagAsync(Guid.Empty, "VIP", 1, AuditAction.TagCreated).ConfigureAwait(true)).Tag!.Id;
        _ = await this.UpsertTagAsync(tag, "VIP", 1, AuditAction.TagChanged).ConfigureAwait(true);
        _ = await this.UpsertTagAsync(tag, "VIP", 2, AuditAction.TagChanged).ConfigureAwait(true);
        Assert.Equal(TagWriteStatus.Ok, await this.ArchiveTagAsync(tag, true).ConfigureAwait(true));
        Assert.Equal(TagWriteStatus.Ok, await this.ArchiveTagAsync(tag, true).ConfigureAwait(true));
        Assert.Equal(TagWriteStatus.Ok, await this.ArchiveTagAsync(tag, false).ConfigureAwait(true));
        Assert.Equal(TagWriteStatus.NotFound, await this.ArchiveTagAsync(Guid.CreateVersion7(), true).ConfigureAwait(true));

        AuditLogListItem[] rows = await this.RowsAsync(_organization).ConfigureAwait(true);
        Assert.Equal(
            [AuditAction.TagCreated, AuditAction.TagChanged, AuditAction.TagArchived, AuditAction.TagRestored],
            rows.Select(static r => r.Entry.Action));
        Assert.All(rows, row =>
        {
            Assert.Equal(tag, row.Entry.TargetId);
            Assert.Equal("VIP", row.TargetMemberDisplayName);
        });
    }

    [Fact]
    public async Task SharedQuickReply_RowsFollowRealChangesOnly_AndADeletedReplyHasNoName()
    {
        Guid id = (await this.UpsertReplyAsync(Guid.Empty, "Chào", AuditAction.QuickReplyCreated).ConfigureAwait(true)).QuickReply!.Id;
        _ = await this.UpsertReplyAsync(id, "Chào", AuditAction.QuickReplyChanged).ConfigureAwait(true);
        _ = await this.UpsertReplyAsync(id, "Xin chào", AuditAction.QuickReplyChanged).ConfigureAwait(true);
        Assert.All(await this.RowsAsync(_organization).ConfigureAwait(true), static r => Assert.Equal("Xin chào", r.TargetMemberDisplayName));

        Assert.True(await this.DeleteReplyAsync(id).ConfigureAwait(true));
        Assert.False(await this.DeleteReplyAsync(id).ConfigureAwait(true));

        AuditLogListItem[] rows = await this.RowsAsync(_organization).ConfigureAwait(true);
        Assert.Equal(
            [AuditAction.QuickReplyCreated, AuditAction.QuickReplyChanged, AuditAction.QuickReplyDeleted],
            rows.Select(static r => r.Entry.Action));
        Assert.All(rows, row =>
        {
            Assert.Equal(id, row.Entry.TargetId);
            Assert.Empty(row.TargetMemberDisplayName);
        });
    }

    [Fact]
    public async Task Availability_RowOnlyWhenTheStateChanges_WithTheMemberName()
    {
        await this.SetAvailabilityAsync(AgentAvailability.Available).ConfigureAwait(true);
        Assert.Empty(await this.RowsAsync(_organization).ConfigureAwait(true));

        await this.SetAvailabilityAsync(AgentAvailability.Away).ConfigureAwait(true);
        await this.SetAvailabilityAsync(AgentAvailability.Away).ConfigureAwait(true);

        AuditLogListItem row = Assert.Single(await this.RowsAsync(_organization).ConfigureAwait(true));
        Assert.Equal(AuditAction.AgentAvailabilityChanged, row.Entry.Action);
        Assert.Equal("Lan", row.TargetMemberDisplayName);
        Assert.Equal(AgentAvailability.Away, await _availability.GetAvailabilityAsync(_organization, _member).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(AuditAction.TagCreated)]
    [InlineData(AuditAction.TagChanged)]
    [InlineData(AuditAction.TagArchived)]
    [InlineData(AuditAction.TagRestored)]
    [InlineData(AuditAction.QuickReplyCreated)]
    [InlineData(AuditAction.QuickReplyChanged)]
    [InlineData(AuditAction.QuickReplyDeleted)]
    [InlineData(AuditAction.AgentAvailabilityChanged)]
    public async Task WhenTheCommitFails_TheRowDisappearsWithTheChange(AuditAction action)
    {
        Guid tag = (await _tags.UpsertAsync(_organization, Guid.Empty, "Base", 1, _actor, 200, s_now).ConfigureAwait(true)).Tag!.Id;
        Guid archived = (await _tags.UpsertAsync(_organization, Guid.Empty, "Old", 1, _actor, 200, s_now).ConfigureAwait(true)).Tag!.Id;
        _ = await _tags.SetArchivedAsync(_organization, archived, true, 200, s_now).ConfigureAwait(true);
        Guid reply = (await _replies.UpsertAsync(_organization, Reply(Guid.Empty, "base", "Base"), _actor, 500, 200, s_now).ConfigureAwait(true)).QuickReply!.Id;

        // A deferred constraint trigger fails the transaction at COMMIT, after the audit row was inserted.
        string table = action == AuditAction.AgentAvailabilityChanged ? "omni_agent_status"
            : action >= AuditAction.QuickReplyCreated ? "omni_quick_reply"
            : "omni_tag";
        await this.ExecAsync(
            $"""
            CREATE FUNCTION test_fail_commit() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN RAISE EXCEPTION 'commit refused'; END $f$;
            CREATE CONSTRAINT TRIGGER test_fail_commit AFTER INSERT OR UPDATE OR DELETE ON {table}
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION test_fail_commit();
            """).ConfigureAwait(true);

        Dictionary<AuditAction, Func<Task>> changes = new()
        {
            [AuditAction.TagCreated] = () => this.UpsertTagAsync(Guid.Empty, "New", 1, action),
            [AuditAction.TagChanged] = () => this.UpsertTagAsync(tag, "Renamed", 1, action),
            [AuditAction.TagArchived] = () => this.ArchiveTagAsync(tag, true),
            [AuditAction.TagRestored] = () => this.ArchiveTagAsync(archived, false),
            [AuditAction.QuickReplyCreated] = () => this.UpsertReplyAsync(Guid.Empty, "New", action, "new"),
            [AuditAction.QuickReplyChanged] = () => this.UpsertReplyAsync(reply, "Renamed", action, "base"),
            [AuditAction.QuickReplyDeleted] = () => this.DeleteReplyAsync(reply),
            [AuditAction.AgentAvailabilityChanged] = () => this.SetAvailabilityAsync(AgentAvailability.Locked),
        };
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(changes[action]).ConfigureAwait(true);

        Assert.Equal("commit refused", refused.MessageText);
        Assert.Empty(await this.RowsAsync(_organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task List_NamesRoleUnitTagAndSharedReply_OnlyInsideTheOrganization()
    {
        OrganizationId other = OrganizationId.NewVersion7();
        await this.SeedOrganizationAsync(other).ConfigureAwait(true);

        Guid role = Guid.CreateVersion7();
        Guid unit = Guid.CreateVersion7();
        Guid room = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier)
            VALUES ('{_organization.Value}', '{role}', 'tu-van', 'Tư vấn', 10, 1);
            INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{_organization.Value}', '{room}', 3, 'Lớp A', '{_member.Value}');
            INSERT INTO organization_unit (organization_id, id, kind, name, room_id, created_by)
            VALUES ('{_organization.Value}', '{unit}', 1, 'Lớp A', '{room}', '{_member.Value}');
            """).ConfigureAwait(true);
        Guid tag = (await _tags.UpsertAsync(_organization, Guid.Empty, "VIP", 1, _actor, 200, s_now).ConfigureAwait(true)).Tag!.Id;
        Guid shared = (await _replies.UpsertAsync(_organization, Reply(Guid.Empty, "chao", "Lời chào"), _actor, 500, 200, s_now).ConfigureAwait(true)).QuickReply!.Id;
        QuickReplyRecord personal = Reply(Guid.Empty, "rieng", "Riêng tư") with { Scope = QuickReplyScope.Personal, OwnerMemberId = _actor.Value };
        Guid own = (await _replies.UpsertAsync(_organization, personal, _actor, 500, 200, s_now).ConfigureAwait(true)).QuickReply!.Id;

        (AuditTargetKind Kind, Guid Id, string Name)[] targets =
        [
            (AuditTargetKind.Role, role, "Tư vấn"),
            (AuditTargetKind.OrganizationUnit, unit, "Lớp A"),
            (AuditTargetKind.Tag, tag, "VIP"),
            (AuditTargetKind.QuickReply, shared, "Lời chào"),
            (AuditTargetKind.QuickReply, own, string.Empty),
        ];
        PostgresIdentityAuditWriter writer = new(_runtimeDataSource!);
        foreach ((AuditTargetKind kind, Guid id, string _) in targets)
        {
            foreach (OrganizationId organization in new[] { _organization, other })
            {
                await writer.AppendAsync(
                    organization,
                    AuditLogEntry.Create(organization, null, AuditAction.TagChanged, s_now, targetKind: kind, targetId: id)).ConfigureAwait(true);
            }
        }

        Assert.Equal(
            targets.Select(static t => (t.Id, t.Name)),
            (await this.RowsAsync(_organization).ConfigureAwait(true)).Select(static r => (r.Entry.TargetId!.Value, r.TargetMemberDisplayName)));

        // The same ids from the other organization resolve to nothing, even for a role that bypasses row-level security.
        AuditLogListItem[] foreign = await this.RowsAsync(other).ConfigureAwait(true);
        Assert.Equal(targets.Length, foreign.Length);
        Assert.All(foreign, static r => Assert.Empty(r.TargetMemberDisplayName));
        PostgresIdentityAuditReader superuser = new(_adminDataSource!);
        Assert.All(
            await superuser.ListAuditLogAsync(other, new AuditLogQuery { Limit = 50 }).ConfigureAwait(true),
            static r => Assert.Empty(r.TargetMemberDisplayName));
    }

    private static QuickReplyRecord Reply(Guid id, string shortcut, string title)
        => new()
        {
            Id = id,
            Scope = QuickReplyScope.Organization,
            Shortcut = shortcut,
            Title = title,
            Body = "Xin chào",
            AttachmentObjectIds = [],
        };

    private AuditLogEntry Entry(AuditAction action, AuditTargetKind kind, Guid targetId)
        => AuditLogEntry.Create(_organization, _actor, action, s_now, targetKind: kind, targetId: targetId);

    private Task<TagUpsertResult> UpsertTagAsync(Guid tagId, string name, uint color, AuditAction action)
        => _tags.UpsertAsync(_organization, tagId, name, color, _actor, 200, s_now, this.Entry(action, AuditTargetKind.Tag, tagId));

    private Task<TagWriteStatus> ArchiveTagAsync(Guid tagId, bool archived)
        => _tags.SetArchivedAsync(
            _organization,
            tagId,
            archived,
            200,
            s_now,
            this.Entry(archived ? AuditAction.TagArchived : AuditAction.TagRestored, AuditTargetKind.Tag, tagId));

    private Task<QuickReplyUpsertResult> UpsertReplyAsync(Guid id, string title, AuditAction action, string shortcut = "chao")
        => _replies.UpsertAsync(_organization, Reply(id, shortcut, title), _actor, 500, 200, s_now, this.Entry(action, AuditTargetKind.QuickReply, id));

    private Task<bool> DeleteReplyAsync(Guid id)
        => _replies.DeleteAsync(_organization, id, this.Entry(AuditAction.QuickReplyDeleted, AuditTargetKind.QuickReply, id));

    private Task SetAvailabilityAsync(AgentAvailability availability)
        => _availability.SetAvailabilityAsync(
            _organization,
            _member,
            availability,
            _actor,
            AuditLogEntry.Create(_organization, _actor, AuditAction.AgentAvailabilityChanged, s_now, targetMemberId: _member));

    // Oldest first: entry ids are version 7 and rise with every write.
    private async Task<AuditLogListItem[]> RowsAsync(OrganizationId organization)
    {
        IReadOnlyList<AuditLogListItem> rows = await _audit
            .ListAuditLogAsync(organization, new AuditLogQuery { Limit = 50 })
            .ConfigureAwait(false);
        return [.. rows.Reverse()];
    }

    private Task SeedOrganizationAsync(OrganizationId organization)
    {
        string member = organization == _organization
            ? $"""
              INSERT INTO member (organization_id, id, display_name, email_normalized, password_hash, organization_role, status)
              VALUES ('{organization.Value}', '{_member.Value}', 'Lan', '{_member.Value:N}@example.test', 'unused', 1, 2);
              """
            : string.Empty;
        return this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', 'o-{organization.Value:N}', 'Organization', 1);{member}");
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
