// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Application.Identity;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.OrganizationUnits;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>PostgreSQL-backed organization unit tests: forced RLS, exact reconcile, idempotency, audit and concurrency.</summary>
[Trait("Category", "Integration")]
public sealed class OrganizationUnitStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresOrganizationUnitStore? _units;
    private PostgresIdentityStores? _identity;
    private readonly RecordingOrganizationUnitRealtime _realtime = new();
    private OrganizationUnitService? _service;

    public async Task InitializeAsync()
    {
        await this._postgres.StartAsync().ConfigureAwait(false);
        string adminConn = this._postgres.GetConnectionString();
        this._admin = PostgresDataSourceFactory.Create(adminConn);
        await SqlMigrationRunner.MigrateAsync(this._admin).ConfigureAwait(false);

        NpgsqlConnection conn = await this._admin.OpenConnectionAsync().ConfigureAwait(false);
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

        NpgsqlConnectionStringBuilder runtime = new(adminConn) { Username = "nx_runtime", Password = "nx_runtime_test" };
        this._runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        this._units = new PostgresOrganizationUnitStore(this._runtime);
        this._identity = new PostgresIdentityStores(this._runtime);
        this._service = new OrganizationUnitService(this._units, this._realtime, this._realtime, TimeProvider.System, NullLogger.Instance, Substitute.For<IRoomStore>());
    }

    public async Task DisposeAsync()
    {
        if (this._runtime is not null)
        {
            await this._runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (this._admin is not null)
        {
            await this._admin.DisposeAsync().ConfigureAwait(false);
        }

        await this._postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Migration_IsIdempotent_AndTablesHaveForcedRls()
    {
        await SqlMigrationRunner.MigrateAsync(this._admin!).ConfigureAwait(true);
        string migration = await System.IO.File.ReadAllTextAsync(this.FindMigrationPath()).ConfigureAwait(true);
        await this.ExecAsync(migration).ConfigureAwait(true);
        await this.ExecAsync(migration).ConfigureAwait(true);

        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname IN ('organization_unit', 'organization_unit_member') AND relrowsecurity AND relforcerowsecurity").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM pg_policies WHERE policyname IN ('nx_organization_unit_organization_isolation', 'nx_organization_unit_member_organization_isolation')").ConfigureAwait(true));
    }

    [Fact]
    public async Task RlsIsolation_OrganizationBSessionSeesNoOrganizationAUnitsOrAssignments()
    {
        Organization a = await this.SeedOrganizationAsync("rls-a", 2).ConfigureAwait(true);
        Organization b = await this.SeedOrganizationAsync("rls-b", 1).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(a.Id, a.Admin, OrganizationUnitKind.Class, "A1", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(a.Id, a.Admin, unit.UnitId, a.Members, [], s_now).ConfigureAwait(true);

        NpgsqlConnection conn = await this._runtime!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand pin = new("SELECT set_config('nx.organization_id', $1, true)", conn, tx))
                {
                    _ = pin.Parameters.AddWithValue(b.Id.Value.ToString("D"));
                    _ = await pin.ExecuteScalarAsync().ConfigureAwait(true);
                }

                using (NpgsqlCommand units = new("SELECT count(*) FROM organization_unit", conn, tx))
                {
                    Assert.Equal(0L, (long)(await units.ExecuteScalarAsync().ConfigureAwait(true))!);
                }

                using (NpgsqlCommand members = new("SELECT count(*) FROM organization_unit_member", conn, tx))
                {
                    Assert.Equal(0L, (long)(await members.ExecuteScalarAsync().ConfigureAwait(true))!);
                }

                using NpgsqlCommand insert = new(
                    "INSERT INTO organization_unit (organization_id, id, kind, name, room_id, created_by) VALUES ($1, $2, 1, 'x', $3, $4)",
                    conn,
                    tx);
                _ = insert.Parameters.AddWithValue(a.Id.Value);
                _ = insert.Parameters.AddWithValue(Guid.CreateVersion7());
                _ = insert.Parameters.AddWithValue(Guid.CreateVersion7());
                _ = insert.Parameters.AddWithValue(a.Admin.Value);
                PostgresException ex = await Assert.ThrowsAsync<PostgresException>(insert.ExecuteNonQueryAsync).ConfigureAwait(true);
                Assert.Equal("42501", ex.SqlState);
            }
        }

        Assert.Empty(await this._units.ListUnitsAsync(b.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task CrossOrganization_SetUnitMembers_WithOtherOrganizationUnitId_IsNotFound_NoRowsChanged()
    {
        Organization a = await this.SeedOrganizationAsync("xo-a", 2).ConfigureAwait(true);
        Organization b = await this.SeedOrganizationAsync("xo-b", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(a.Id, a.Admin, OrganizationUnitKind.Team, "T", s_now).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(b.Id, b.Admin, unit.UnitId, b.Members, [], s_now).ConfigureAwait(true);
        OrganizationUnitMutationOutcome delete = await this._units.DeleteUnitAsync(b.Id, b.Admin, unit.UnitId, s_now).ConfigureAwait(true);
        OrganizationUnitMutationOutcome rename = await this._units.RenameUnitAsync(b.Id, b.Admin, unit.UnitId, "stolen", s_now).ConfigureAwait(true);
        (OpStatus listStatus, _) = await this._units.ListUnitMembersAsync(b.Id, unit.UnitId).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, set.Status);
        Assert.Equal(OpStatus.NotFound, delete.Status);
        Assert.Equal(OpStatus.NotFound, rename.Status);
        Assert.Equal(OpStatus.NotFound, listStatus);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member").ConfigureAwait(true));
        Assert.Equal("T", (await this._units.ListUnitsAsync(a.Id).ConfigureAwait(true)).Single().Name);
    }

    [Fact]
    public async Task CrossOrganization_MemberIdFromOtherOrganization_IsInvalid_NoRowsChanged()
    {
        Organization a = await this.SeedOrganizationAsync("xm-a", 2).ConfigureAwait(true);
        Organization b = await this.SeedOrganizationAsync("xm-b", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(a.Id, a.Admin, OrganizationUnitKind.Team, "T", s_now).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(a.Id, a.Admin, unit.UnitId, [a.Members[0], b.Members[0]], [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_NewUnit_AddsRoomMembersAndCount()
    {
        Organization organization = await this.SeedOrganizationAsync("set-new", 3).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "Lop 10A1", s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE room SET last_seq = 7 WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(3, set.Added);
        Assert.Equal(0, set.Removed);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room WHERE id = $1 AND kind = 3 AND managed_source = 'organization_unit:class' AND name = 'Lop 10A1' AND member_count = 3 AND last_seq = 7 AND meta_ver = 1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND joined_seq = 7 AND role = 1", unit.RoomId.Value).ConfigureAwait(true));
        (OpStatus _, IReadOnlyList<MemberId> assignedIds) = await this._units.ListUnitMembersAsync(organization.Id, unit.UnitId).ConfigureAwait(true);
        Assert.True(
            organization.Members.Select(m => m.Value).ToHashSet().SetEquals(assignedIds.Select(m => m.Value)),
            "assignments equal the desired set");
        Assert.Equal(3L, await this.ScalarAsync("SELECT count(*) FROM room_member rm JOIN organization_unit_member um ON um.member_id = rm.member_id AND um.unit_id = $1 WHERE rm.room_id = $2", unit.UnitId, unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_RemovesDroppedMembers_AndEvictsStrayManualRow()
    {
        Organization organization = await this.SeedOrganizationAsync("set-drop", 4).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "10A2", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[0], organization.Members[1], organization.Members[2]], [], s_now).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level) VALUES ($1, $2, $3, 1, now(), 0, 0, 0, 0)",
            organization.Id.Value,
            unit.RoomId.Value,
            organization.Members[3].Value).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [], [organization.Members[2]], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(1, set.Removed);
        Assert.Contains(organization.Members[2], set.RoomRemovedMemberIds);
        Assert.Contains(organization.Members[3], set.RoomRemovedMemberIds);
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_MemberInTwoUnits_KeepsBothRooms()
    {
        Organization organization = await this.SeedOrganizationAsync("set-two", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome one = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "C", s_now).ConfigureAwait(true);
        OrganizationUnitMutationOutcome two = await this._units.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Campus, "Campus", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, one.UnitId, organization.Members, [], s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, two.UnitId, [organization.Members[0]], [], s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, one.UnitId, [], [.. organization.Members.Where(m => m != organization.Members[1])], s_now).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", two.RoomId.Value, organization.Members[0].Value).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", one.RoomId.Value, organization.Members[0].Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", one.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_UnknownMember_IsInvalid_AndRollsBackEverything()
    {
        Organization organization = await this.SeedOrganizationAsync("set-bad", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "T", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[0]], [], s_now).ConfigureAwait(true);
        long auditBefore = await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[1], MemberId.NewVersion7()], [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE unit_id = $1 AND member_id = $2", unit.UnitId, organization.Members[0].Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(auditBefore, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_AboveMax_IsInvalid()
    {
        Organization organization = await this.SeedOrganizationAsync("set-max", 1).ConfigureAwait(true);
        RequestContext ctx = OrganizationUnitHarness.ContextFor(organization.Id, organization.Admin, OrganizationRole.Admin);
        (_, Guid unitId, _) = await this._service!.UpsertUnitAsync(ctx, Guid.Empty, OrganizationUnitKind.Team, "T").ConfigureAwait(true);

        (OpStatus status, _, _) = await this._service.ChangeUnitMembersAsync(ctx, unitId, [.. Enumerable.Range(0, OrganizationUnitRules.MaxAssignedMembers + 1).Select(_ => MemberId.NewVersion7())], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member").ConfigureAwait(true));
    }

    [Fact]
    public async Task RenameUnit_UpdatesRoomNameAndBumpsMetaVer_NotMembers()
    {
        Organization organization = await this.SeedOrganizationAsync("rename", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "Old", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);

        OrganizationUnitMutationOutcome renamed = await this._units.RenameUnitAsync(organization.Id, organization.Admin, unit.UnitId, "New", s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, renamed.Status);
        Assert.Equal(2, renamed.MetadataVersion);
        Assert.Equal(2, renamed.AffectedMemberIds.Count);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room WHERE id = $1 AND name = 'New' AND meta_ver = 2 AND member_count = 2", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal("New", (await this._units.ListUnitsAsync(organization.Id).ConfigureAwait(true)).Single().Name);
    }

    [Fact]
    public async Task DuplicateName_SameKind_IsConflict_DifferentKind_Allowed()
    {
        Organization organization = await this.SeedOrganizationAsync("dup", 1).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "Sales", s_now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await this._units.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "SALES", s_now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this._units.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Campus, "Sales", s_now).ConfigureAwait(true)).Status);
        Assert.Equal(await this.ScalarAsync("SELECT count(*) FROM organization_unit").ConfigureAwait(true), await this.ScalarAsync("SELECT count(*) FROM room WHERE managed_source LIKE 'organization_unit:%'").ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteUnit_ArchivesRoom_KeepsMembersMessagesAndManagedSource_DropsAssignments()
    {
        Organization organization = await this.SeedOrganizationAsync("del", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "Gone", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body) VALUES ($1, $2, $3, 1, 1, $4, 0, 'hello')",
            organization.Id.Value,
            Guid.CreateVersion7(),
            unit.RoomId.Value,
            organization.Members[0].Value).ConfigureAwait(true);

        OrganizationUnitMutationOutcome deleted = await this._units.DeleteUnitAsync(organization.Id, organization.Admin, unit.UnitId, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, deleted.Status);
        Assert.Equal(2, deleted.AffectedMemberIds.Count);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room WHERE id = $1 AND archived_at IS NOT NULL AND managed_source = 'organization_unit:class' AND meta_ver = 2", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM message WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));

        long audits = await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitDeleted).ConfigureAwait(true);
        Assert.Equal(1L, audits);
        Assert.Equal(OpStatus.NotFound, (await this._units.DeleteUnitAsync(organization.Id, organization.Admin, unit.UnitId, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(audits, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitDeleted).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteUnit_PushesRoomDeletedToEveryFormerMember_AfterCommit()
    {
        Organization organization = await this.SeedOrganizationAsync("del-push", 3).ConfigureAwait(true);
        RequestContext ctx = OrganizationUnitHarness.ContextFor(organization.Id, organization.Admin, OrganizationRole.Admin);
        (_, Guid unitId, RoomId roomId) = await this._service!.UpsertUnitAsync(ctx, Guid.Empty, OrganizationUnitKind.Class, "P").ConfigureAwait(true);
        _ = await this._service.ChangeUnitMembersAsync(ctx, unitId, organization.Members, []).ConfigureAwait(true);

        // A delete that cannot commit (unknown unit) publishes nothing.
        int before = this._realtime.Events.Count(e => e.Kind == RoomListChangeKind.RoomDeleted);
        Assert.Equal(OpStatus.NotFound, await this._service.DeleteUnitAsync(ctx, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(before, this._realtime.Events.Count(e => e.Kind == RoomListChangeKind.RoomDeleted));

        Assert.Equal(OpStatus.Ok, await this._service.DeleteUnitAsync(ctx, unitId).ConfigureAwait(true));
        Assert.Equal(before + 3, this._realtime.Events.Count(e => e.Kind == RoomListChangeKind.RoomDeleted && e.Room == roomId));
    }

    [Fact]
    public async Task SetUnitMembers_SameSetTwice_SecondCallReturnsAddedZeroRemovedZero_WritesNoSecondAuditRow_NoNotifications()
    {
        Organization organization = await this.SeedOrganizationAsync("idem", 3).ConfigureAwait(true);
        RequestContext ctx = OrganizationUnitHarness.ContextFor(organization.Id, organization.Admin, OrganizationRole.Admin);
        (_, Guid unitId, _) = await this._service!.UpsertUnitAsync(ctx, Guid.Empty, OrganizationUnitKind.Team, "I").ConfigureAwait(true);
        (_, int firstAdded, _) = await this._service.ChangeUnitMembersAsync(ctx, unitId, organization.Members, []).ConfigureAwait(true);
        int events = this._realtime.Events.Count;

        (OpStatus status, int added, int removed) = await this._service.ChangeUnitMembersAsync(ctx, unitId, organization.Members, []).ConfigureAwait(true);

        Assert.Equal(3, firstAdded);
        Assert.Equal((OpStatus.Ok, 0, 0), (status, added, removed));
        Assert.Equal(1L, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true));
        Assert.Equal(events, this._realtime.Events.Count);
    }

    [Fact]
    public async Task SetUnitMembers_InputWithDuplicateIds_IsDeduplicated()
    {
        Organization organization = await this.SeedOrganizationAsync("dedup", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "D", s_now).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[0], organization.Members[0], organization.Members[1], organization.Members[0]], [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(2, set.Added);
        Assert.Equal(2L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_AfterManualDrift_RepeatCallHealsMemberCount()
    {
        Organization organization = await this.SeedOrganizationAsync("drift", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "Dr", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE room SET member_count = 99 WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true);

        OrganizationUnitMutationOutcome again = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);

        Assert.Equal(0, again.Added);
        Assert.Equal(2L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task ChangeUnitMembers_TwoConcurrentCallsSameUnit_BothChangesSurvive()
    {
        Organization organization = await this.SeedOrganizationAsync("conc-same", 6).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "Race", s_now).ConfigureAwait(true);
        MemberId kept = organization.Members[0];
        MemberId x = organization.Members[1];
        MemberId y = organization.Members[2];
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [kept, y], [], s_now).ConfigureAwait(true);

        for (int round = 0; round < 20; round++)
        {
            _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [y], [x], s_now).ConfigureAwait(true);
            bool addFirst = round % 2 == 0;
            OrganizationUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, addFirst ? [x] : [], addFirst ? [] : [y], s_now)),
                Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, addFirst ? [] : [x], addFirst ? [y] : [], s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.Equal(OpStatus.Ok, r.Status));
            HashSet<Guid> assigned = await this.GuidSetAsync("SELECT member_id FROM organization_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true);
            HashSet<Guid> inRoom = await this.GuidSetAsync("SELECT member_id FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true);
            Assert.Equal([kept.Value, x.Value], assigned.Order());
            Assert.Equal([kept.Value, x.Value], inRoom.Order());
            Assert.Equal(2L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
        }
    }

    // Two administrators opened the unit while Y was in it and X was not: one adds X, the other removes Y, in either order.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangeUnitMembers_SecondSaveFromAnOlderPage_KeepsWhatTheFirstChanged_WithEventsOfTheRealChangeOnly(bool addFirst)
    {
        Organization organization = await this.SeedOrganizationAsync("two-admins", 3).ConfigureAwait(true);
        RequestContext ctx = OrganizationUnitHarness.ContextFor(organization.Id, organization.Admin, OrganizationRole.Admin);
        (_, Guid unitId, RoomId roomId) = await this._service!.UpsertUnitAsync(ctx, Guid.Empty, OrganizationUnitKind.Class, "Two").ConfigureAwait(true);
        MemberId z = organization.Members[0];
        MemberId x = organization.Members[1];
        MemberId y = organization.Members[2];
        _ = await this._service.ChangeUnitMembersAsync(ctx, unitId, [z, y], []).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO room_invitation (organization_id, id, room_id, inviter_id, invitee_id, status, created_at, updated_at) VALUES ($1, $2, $3, $4, $5, 1, now(), now())",
            organization.Id.Value,
            Guid.CreateVersion7(),
            roomId.Value,
            z.Value,
            x.Value).ConfigureAwait(true);
        int events = this._realtime.Events.Count;

        (OpStatus first, int firstAdded, int firstRemoved) = await this._service.ChangeUnitMembersAsync(ctx, unitId, addFirst ? [x] : [], addFirst ? [] : [y]).ConfigureAwait(true);
        (OpStatus second, int secondAdded, int secondRemoved) = await this._service.ChangeUnitMembersAsync(ctx, unitId, addFirst ? [] : [x], addFirst ? [y] : []).ConfigureAwait(true);

        Assert.Equal(addFirst ? (OpStatus.Ok, 1, 0) : (OpStatus.Ok, 0, 1), (first, firstAdded, firstRemoved));
        Assert.Equal(addFirst ? (OpStatus.Ok, 0, 1) : (OpStatus.Ok, 1, 0), (second, secondAdded, secondRemoved));
        Assert.Equal(new[] { z.Value, x.Value }.Order(), (await this.GuidSetAsync("SELECT member_id FROM organization_unit_member WHERE unit_id = $1", unitId).ConfigureAwait(true)).Order());
        Assert.Equal(new[] { z.Value, x.Value }.Order(), (await this.GuidSetAsync("SELECT member_id FROM room_member WHERE room_id = $1", roomId.Value).ConfigureAwait(true)).Order());
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_invitation WHERE invitee_id = $1 AND status = 2", x.Value).ConfigureAwait(true));
        (RoomListChangeKind Kind, MemberId Member)[] changes = [.. this._realtime.Events.Skip(events).Select(e => (e.Kind, e.Member))];
        Assert.Equal(2, changes.Length);
        Assert.Contains((RoomListChangeKind.Joined, x), changes);
        Assert.Contains((RoomListChangeKind.Left, y), changes);
    }

    [Fact]
    public async Task ChangeUnitMembers_AddingWhoIsInAndRemovingWhoIsNot_ChangesNothingAndIsNoError()
    {
        Organization organization = await this.SeedOrganizationAsync("noop-both", 2).ConfigureAwait(true);
        Organization other = await this.SeedOrganizationAsync("noop-other", 1).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "N", s_now).ConfigureAwait(true);
        MemberId a = organization.Members[0];
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a], [], s_now).ConfigureAwait(true);

        OrganizationUnitMutationOutcome again = await this._units
            .ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a], [organization.Members[1], other.Members[0], MemberId.NewVersion7()], s_now)
            .ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, 0, 0), (again.Status, again.Added, again.Removed));
        Assert.Empty(again.RoomAddedMemberIds);
        Assert.Empty(again.RoomRemovedMemberIds);
        Assert.Equal(1L, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true));
        Assert.Equal([a.Value], await this.GuidSetAsync("SELECT member_id FROM organization_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
    }

    [Fact]
    public async Task ChangeUnitMembers_CapIsOfTheResultingSet_AtTheLimit_OneAbove_AndWithARemoval()
    {
        Organization organization = await this.SeedOrganizationAsync("cap", 4).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "Full", s_now).ConfigureAwait(true);
        MemberId a = organization.Members[0];
        MemberId b = organization.Members[1];
        MemberId c = organization.Members[2];
        await this.ExecAsync(
            """
            WITH seeded AS (
                INSERT INTO member (organization_id, id, email_normalized, display_name, organization_role, capabilities, status, created_at)
                SELECT $1, gen_random_uuid(), 'cap-' || n || '@cap.test', 'Cap ' || n, 1, 0, 2, now()
                FROM generate_series(1, $3) AS n
                RETURNING id)
            INSERT INTO organization_unit_member (organization_id, unit_id, member_id, assigned_by, assigned_at)
            SELECT $1, $2, id, $4, now() FROM seeded
            """,
            organization.Id.Value,
            unit.UnitId,
            OrganizationUnitRules.MaxAssignedMembers - 1,
            organization.Admin.Value).ConfigureAwait(true);
        const string size = "SELECT count(*) FROM organization_unit_member WHERE unit_id = $1";

        OrganizationUnitMutationOutcome atLimit = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a], [], s_now).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 1), (atLimit.Status, atLimit.Added));

        OrganizationUnitMutationOutcome above = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [b], [], s_now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, above.Status);
        Assert.Equal(OrganizationUnitRules.MaxAssignedMembers, await this.ScalarAsync(size, unit.UnitId).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE member_id = $1", b.Value).ConfigureAwait(true));

        OrganizationUnitMutationOutcome swap = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [b], [a], s_now).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 1, 1), (swap.Status, swap.Added, swap.Removed));
        Assert.Equal(OrganizationUnitRules.MaxAssignedMembers, await this.ScalarAsync(size, unit.UnitId).ConfigureAwait(true));

        // One more than a removal makes room for is still one above.
        OrganizationUnitMutationOutcome overSwap = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a, c], [b], s_now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, overSwap.Status);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE member_id = $1", b.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_ConcurrentWithDeleteUnit_NeverLeavesActiveRoomWithoutUnit()
    {
        Organization organization = await this.SeedOrganizationAsync("conc-del", 4).ConfigureAwait(true);

        for (int round = 0; round < 20; round++)
        {
            OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, $"Del{round}", s_now).ConfigureAwait(true);
            OrganizationUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now)),
                Task.Run(() => this._units.DeleteUnitAsync(organization.Id, organization.Admin, unit.UnitId, s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.True(r.Status is OpStatus.Ok or OpStatus.NotFound));
            Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room r WHERE r.managed_source LIKE 'organization_unit:%' AND r.archived_at IS NULL AND NOT EXISTS (SELECT 1 FROM organization_unit u WHERE u.room_id = r.id)").ConfigureAwait(true));
            Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task SetUnitMembers_DifferentUnitsOverlappingMembers_BothSucceedWithoutDeadlock()
    {
        Organization organization = await this.SeedOrganizationAsync("conc-over", 8).ConfigureAwait(true);
        OrganizationUnitMutationOutcome one = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "One", s_now).ConfigureAwait(true);
        OrganizationUnitMutationOutcome two = await this._units.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "Two", s_now).ConfigureAwait(true);

        for (int round = 0; round < 20; round++)
        {
            MemberId[] setOne = [.. organization.Members.Take(6)];
            MemberId[] setTwo = [.. organization.Members.Skip(2)];
            OrganizationUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, one.UnitId, round % 2 == 0 ? setOne : setTwo, [], s_now)),
                Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, two.UnitId, round % 2 == 0 ? setTwo : setOne, [], s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.Equal(OpStatus.Ok, r.Status));
        }

        Assert.Equal(await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE unit_id = $1", one.UnitId).ConfigureAwait(true), await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", one.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE unit_id = $1", two.UnitId).ConfigureAwait(true), await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", two.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task CreateUnit_TwoConcurrentSameName_ExactlyOneCreated_OtherConflict_NoOrphanRoom()
    {
        Organization organization = await this.SeedOrganizationAsync("conc-create", 1).ConfigureAwait(true);

        for (int round = 0; round < 10; round++)
        {
            string name = $"Same{round}";
            OrganizationUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, name, s_now)),
                Task.Run(() => this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, name, s_now))).ConfigureAwait(true);

            Assert.Equal(1, results.Count(r => r.Status == OpStatus.Ok));
            Assert.Equal(1, results.Count(r => r.Status == OpStatus.Conflict));
        }

        Assert.Equal(10L, await this.ScalarAsync("SELECT count(*) FROM organization_unit").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room r WHERE r.managed_source LIKE 'organization_unit:%' AND NOT EXISTS (SELECT 1 FROM organization_unit u WHERE u.room_id = r.id)").ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_DisabledMember_IsInvalid_AndRollsBackEverything()
    {
        Organization organization = await this.SeedOrganizationAsync("dis-new", 3).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "D", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[0]], [], s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3 WHERE id = $1", organization.Members[1].Value).ConfigureAwait(true);
        long auditBefore = await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", organization.Id.Value).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[0], organization.Members[1], organization.Members[2]], [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(auditBefore, await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", organization.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_InvitedMember_IsAssignable()
    {
        Organization organization = await this.SeedOrganizationAsync("invited", 1).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 1 WHERE id = $1", organization.Members[0].Value).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "I", s_now).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[0]], [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(1, set.Added);
    }

    [Fact]
    public async Task SetUnitMembers_ErasedStyleScrubbedMember_IsInvalid()
    {
        Organization organization = await this.SeedOrganizationAsync("scrub", 1).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3, display_name = '', email_normalized = NULL WHERE id = $1", organization.Members[0].Value).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "S", s_now).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [organization.Members[0]], [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_AlreadyAssignedMemberDisabledLater_AddingAgainSucceeds_AndItCanBeRemoved()
    {
        Organization organization = await this.SeedOrganizationAsync("tolerate", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "T", s_now).ConfigureAwait(true);
        MemberId a = organization.Members[0];
        MemberId b = organization.Members[1];
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a, b], [], s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3 WHERE id = $1", b.Value).ConfigureAwait(true);

        OrganizationUnitMutationOutcome resend = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a, b], [], s_now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, resend.Status);
        Assert.Equal(0, resend.Added);
        Assert.Equal(0, resend.Removed);

        OrganizationUnitMutationOutcome omit = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [], [b], s_now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, omit.Status);
        Assert.Equal(1, omit.Removed);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", unit.RoomId.Value, b.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_DisabledMemberNotYetAssigned_InSecondUnit_IsInvalid()
    {
        Organization organization = await this.SeedOrganizationAsync("tolerate-2", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome one = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "One", s_now).ConfigureAwait(true);
        OrganizationUnitMutationOutcome two = await this._units.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "Two", s_now).ConfigureAwait(true);
        MemberId b = organization.Members[1];
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, one.UnitId, [b], [], s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3 WHERE id = $1", b.Value).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, two.UnitId, [b], [], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
    }

    [Fact]
    public async Task SetUnitMembers_ConcurrentDisableCommittedFirst_ReturnsInvalid_NoAssignment()
    {
        Organization organization = await this.SeedOrganizationAsync("conc-dis", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "C", s_now).ConfigureAwait(true);
        MemberId a = organization.Members[0];
        MemberId b = organization.Members[1];
        long auditBefore = await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true);

        OrganizationDbSession disable = await OrganizationDbSession.OpenAsync(this._runtime!, organization.Id).ConfigureAwait(true);
        await using (disable.ConfigureAwait(true))
        {
            using (NpgsqlCommand update = new("UPDATE member SET status = 3 WHERE organization_id = $1 AND id = $2", disable.Connection, disable.Transaction))
            {
                _ = update.Parameters.AddWithValue(organization.Id.Value);
                _ = update.Parameters.AddWithValue(b.Value);
                _ = await update.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Task<OrganizationUnitMutationOutcome> set = Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a, b], [], s_now));
            _ = await Assert.ThrowsAsync<TimeoutException>(() => set.WaitAsync(TimeSpan.FromMilliseconds(500))).ConfigureAwait(true);

            await disable.CommitAsync().ConfigureAwait(true);

            OrganizationUnitMutationOutcome outcome = await set.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, outcome.Status);
        }

        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM organization_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(auditBefore, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_TwoConcurrentOverlappingSets_BothSucceed_NoMemberRowDeadlock()
    {
        Organization organization = await this.SeedOrganizationAsync("conc-share", 4).ConfigureAwait(true);
        OrganizationUnitMutationOutcome one = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "One", s_now).ConfigureAwait(true);
        OrganizationUnitMutationOutcome two = await this._units.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, "Two", s_now).ConfigureAwait(true);

        for (int round = 0; round < 20; round++)
        {
            MemberId[] abc = [.. organization.Members.Take(3)];
            MemberId[] bcd = [.. organization.Members.Skip(1)];
            OrganizationUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, one.UnitId, round % 2 == 0 ? abc : bcd, [], s_now)),
                Task.Run(() => this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, two.UnitId, round % 2 == 0 ? bcd : abc, [], s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.Equal(OpStatus.Ok, r.Status));
        }
    }

    [Fact]
    public async Task Audit_StrayRoomMemberEviction_WritesOneRow_WithRoomRemovedCount()
    {
        Organization organization = await this.SeedOrganizationAsync("audit-stray", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "S", s_now).ConfigureAwait(true);
        MemberId a = organization.Members[0];
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a], [], s_now).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level) VALUES ($1, $2, $3, 1, now(), 0, 0, 0, 0)",
            organization.Id.Value,
            unit.RoomId.Value,
            organization.Members[1].Value).ConfigureAwait(true);
        long before = await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a], [], s_now).ConfigureAwait(true);

        Assert.Equal((0, 0), (set.Added, set.Removed));
        Assert.Equal(before + 1, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true));
        List<string> details = await this.StringsAsync("SELECT detail_json::text FROM audit_log WHERE organization_id = $1 AND action = $2 ORDER BY created_at DESC, id DESC LIMIT 1", organization.Id.Value, (short)AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true);
        Assert.Equal("{\"added\": 0, \"removed\": 0, \"roomAdded\": 0, \"roomRemoved\": 1}", Assert.Single(details));
        Assert.Equal(1L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task Audit_RoomRowMissingForAssignee_ReAdd_WritesOneRow_WithRoomAddedCount()
    {
        Organization organization = await this.SeedOrganizationAsync("audit-readd", 1).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "R", s_now).ConfigureAwait(true);
        MemberId a = organization.Members[0];
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a], [], s_now).ConfigureAwait(true);
        await this.ExecAsync("DELETE FROM room_member WHERE room_id = $1 AND member_id = $2", unit.RoomId.Value, a.Value).ConfigureAwait(true);
        long before = await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true);

        OrganizationUnitMutationOutcome set = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [a], [], s_now).ConfigureAwait(true);

        Assert.Equal((0, 0), (set.Added, set.Removed));
        Assert.Equal(before + 1, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true));
        List<string> details = await this.StringsAsync("SELECT detail_json::text FROM audit_log WHERE organization_id = $1 AND action = $2 ORDER BY created_at DESC, id DESC LIMIT 1", organization.Id.Value, (short)AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true);
        Assert.Equal("{\"added\": 0, \"removed\": 0, \"roomAdded\": 1, \"roomRemoved\": 0}", Assert.Single(details));
    }

    [Fact]
    public async Task Audit_CreateRenameSetDelete_WritesOneRowEach_WithIdsOnlyDetail()
    {
        Organization organization = await this.SeedOrganizationAsync("audit", 2).ConfigureAwait(true);
        const string unitName = "SecretClassName";
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Class, unitName, s_now).ConfigureAwait(true);
        _ = await this._units.RenameUnitAsync(organization.Id, organization.Admin, unit.UnitId, unitName + "2", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);
        _ = await this._units.DeleteUnitAsync(organization.Id, organization.Admin, unit.UnitId, s_now).ConfigureAwait(true);

        foreach (AuditAction action in new[] { AuditAction.OrganizationUnitCreated, AuditAction.OrganizationUnitUpdated, AuditAction.OrganizationUnitMembersChanged, AuditAction.OrganizationUnitDeleted })
        {
            Assert.Equal(1L, await this.AuditCountAsync(organization.Id, action).ConfigureAwait(true));
        }

        Assert.Equal(
            4L,
            await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1 AND target_kind = $2 AND target_id = $3 AND actor_member_id = $4", organization.Id.Value, (short)AuditTargetKind.OrganizationUnit, unit.UnitId, organization.Admin.Value).ConfigureAwait(true));
        List<string> details = await this.StringsAsync("SELECT coalesce(detail_json::text, '') FROM audit_log WHERE action >= 31 AND organization_id = $1", organization.Id.Value).ConfigureAwait(true);
        Assert.All(details, d => Assert.DoesNotContain(unitName, d, StringComparison.Ordinal));
        Assert.All(details, d => Assert.DoesNotContain("Member", d, StringComparison.Ordinal));
        Assert.Contains("{\"kind\": 1}", details);
        Assert.Contains("{\"added\": 2, \"removed\": 0, \"roomAdded\": 2, \"roomRemoved\": 0}", details);
    }

    [Fact]
    public async Task Audit_NoOpSet_WritesNothing()
    {
        Organization organization = await this.SeedOrganizationAsync("audit-noop", 2).ConfigureAwait(true);
        OrganizationUnitMutationOutcome unit = await this._units!.CreateUnitAsync(organization.Id, organization.Admin, OrganizationUnitKind.Team, "N", s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);
        long before = await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true);

        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, organization.Members, [], s_now).ConfigureAwait(true);
        _ = await this._units.ChangeUnitMembersAsync(organization.Id, organization.Admin, unit.UnitId, [.. organization.Members, .. organization.Members], [], s_now).ConfigureAwait(true);

        Assert.Equal(before, await this.AuditCountAsync(organization.Id, AuditAction.OrganizationUnitMembersChanged).ConfigureAwait(true));
    }

    private string FindMigrationPath()
    {
        System.IO.DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = System.IO.Path.Combine(dir.FullName, "server", "Nx.Infrastructure", "Migrations", "Scripts", "0007_org_unit_auto_groups.sql");
            if (System.IO.File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new System.IO.FileNotFoundException("Migration script not found.");
    }

    private async Task<Organization> SeedOrganizationAsync(string slug, int memberCount)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this._identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await this._identity.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        RoleId memberRole = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;

        MemberId admin = MemberId.NewVersion7();
        List<MemberId> members = [];
        for (int i = 0; i <= memberCount; i++)
        {
            MemberId id = i == 0 ? admin : MemberId.NewVersion7();
            if (i > 0)
            {
                members.Add(id);
            }

            await this._identity.Credentials.CreateProvisionedMemberAsync(
                organization,
                new MemberRecord
                {
                    OrganizationId = organization,
                    Id = id,
                    DisplayName = $"Member {i}",
                    EmailNormalized = $"{slug}-{i}@x.vn",
                    Role = i == 0 ? OrganizationRole.Admin : OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = "hash",
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(memberRole, null)],
                new AuditLogEntry
                {
                    OrganizationId = organization,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = admin,
                    TargetMemberId = id,
                    TargetKind = AuditTargetKind.Member,
                    TargetId = id.Value,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = s_now,
                }).ConfigureAwait(false);
        }

        return new Organization(organization, admin, members);
    }

    private Task<long> AuditCountAsync(OrganizationId organization, AuditAction action)
        => this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1 AND action = $2", organization.Value, (short)action);

    private async Task ExecAsync(string sql, params object[] args)
    {
        NpgsqlConnection conn = await this._admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach (object arg in args)
            {
                _ = cmd.Parameters.AddWithValue(arg);
            }

            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<long> ScalarAsync(string sql, params object[] args)
    {
        NpgsqlConnection conn = await this._admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach (object arg in args)
            {
                _ = cmd.Parameters.AddWithValue(arg);
            }

            return Convert.ToInt64(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private async Task<HashSet<Guid>> GuidSetAsync(string sql, params object[] args)
    {
        HashSet<Guid> set = [];
        NpgsqlConnection conn = await this._admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach (object arg in args)
            {
                _ = cmd.Parameters.AddWithValue(arg);
            }

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    _ = set.Add(reader.GetGuid(0));
                }
            }
        }

        return set;
    }

    private async Task<List<string>> StringsAsync(string sql, params object[] args)
    {
        List<string> values = [];
        NpgsqlConnection conn = await this._admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach (object arg in args)
            {
                _ = cmd.Parameters.AddWithValue(arg);
            }

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    values.Add(reader.GetString(0));
                }
            }
        }

        return values;
    }

    private sealed record Organization(OrganizationId Id, MemberId Admin, IReadOnlyList<MemberId> Members);
}
