// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.OrgUnits;
using Nx.Application.Identity;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.OrgUnits;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>PostgreSQL-backed organization unit tests: forced RLS, exact reconcile, idempotency, audit and concurrency.</summary>
[Trait("Category", "Integration")]
public sealed class OrgUnitStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresOrgUnitStore? _units;
    private PostgresIdentityStores? _identity;
    private readonly RecordingOrgUnitRealtime _realtime = new();
    private OrgUnitService? _service;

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
        this._units = new PostgresOrgUnitStore(this._runtime);
        this._identity = new PostgresIdentityStores(this._runtime);
        this._service = new OrgUnitService(this._units, this._realtime, this._realtime, TimeProvider.System, NullLogger.Instance);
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

        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname IN ('org_unit', 'org_unit_member') AND relrowsecurity AND relforcerowsecurity").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM pg_policies WHERE policyname IN ('nx_org_unit_org_isolation', 'nx_org_unit_member_org_isolation')").ConfigureAwait(true));
    }

    [Fact]
    public async Task RlsIsolation_OrgBSessionSeesNoOrgAUnitsOrAssignments()
    {
        Org a = await this.SeedOrgAsync("rls-a", 2).ConfigureAwait(true);
        Org b = await this.SeedOrgAsync("rls-b", 1).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(a.Id, a.Admin, OrgUnitKind.Class, "A1", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(a.Id, a.Admin, unit.UnitId, a.Members, s_now).ConfigureAwait(true);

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

                using (NpgsqlCommand units = new("SELECT count(*) FROM org_unit", conn, tx))
                {
                    Assert.Equal(0L, (long)(await units.ExecuteScalarAsync().ConfigureAwait(true))!);
                }

                using (NpgsqlCommand members = new("SELECT count(*) FROM org_unit_member", conn, tx))
                {
                    Assert.Equal(0L, (long)(await members.ExecuteScalarAsync().ConfigureAwait(true))!);
                }

                using NpgsqlCommand insert = new(
                    "INSERT INTO org_unit (organization_id, id, kind, name, room_id, created_by) VALUES ($1, $2, 1, 'x', $3, $4)",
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
    public async Task CrossOrg_SetUnitMembers_WithOtherOrgUnitId_IsNotFound_NoRowsChanged()
    {
        Org a = await this.SeedOrgAsync("xo-a", 2).ConfigureAwait(true);
        Org b = await this.SeedOrgAsync("xo-b", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(a.Id, a.Admin, OrgUnitKind.Team, "T", s_now).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(b.Id, b.Admin, unit.UnitId, b.Members, s_now).ConfigureAwait(true);
        OrgUnitMutationOutcome delete = await this._units.DeleteUnitAsync(b.Id, b.Admin, unit.UnitId, s_now).ConfigureAwait(true);
        OrgUnitMutationOutcome rename = await this._units.RenameUnitAsync(b.Id, b.Admin, unit.UnitId, "stolen", s_now).ConfigureAwait(true);
        (OpStatus listStatus, _) = await this._units.ListUnitMembersAsync(b.Id, unit.UnitId).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, set.Status);
        Assert.Equal(OpStatus.NotFound, delete.Status);
        Assert.Equal(OpStatus.NotFound, rename.Status);
        Assert.Equal(OpStatus.NotFound, listStatus);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member").ConfigureAwait(true));
        Assert.Equal("T", (await this._units.ListUnitsAsync(a.Id).ConfigureAwait(true)).Single().Name);
    }

    [Fact]
    public async Task CrossOrg_MemberIdFromOtherOrg_IsInvalid_NoRowsChanged()
    {
        Org a = await this.SeedOrgAsync("xm-a", 2).ConfigureAwait(true);
        Org b = await this.SeedOrgAsync("xm-b", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(a.Id, a.Admin, OrgUnitKind.Team, "T", s_now).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(a.Id, a.Admin, unit.UnitId, [a.Members[0], b.Members[0]], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_NewUnit_AddsRoomMembersAndCount()
    {
        Org org = await this.SeedOrgAsync("set-new", 3).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "Lop 10A1", s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE room SET last_seq = 7 WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(3, set.Added);
        Assert.Equal(0, set.Removed);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room WHERE id = $1 AND kind = 3 AND managed_source = 'org_unit:class' AND name = 'Lop 10A1' AND member_count = 3 AND last_seq = 7 AND meta_ver = 1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND joined_seq = 7 AND role = 1", unit.RoomId.Value).ConfigureAwait(true));
        (OpStatus _, IReadOnlyList<MemberId> assignedIds) = await this._units.ListUnitMembersAsync(org.Id, unit.UnitId).ConfigureAwait(true);
        Assert.True(
            org.Members.Select(m => m.Value).ToHashSet().SetEquals(assignedIds.Select(m => m.Value)),
            "assignments equal the desired set");
        Assert.Equal(3L, await this.ScalarAsync("SELECT count(*) FROM room_member rm JOIN org_unit_member um ON um.member_id = rm.member_id AND um.unit_id = $1 WHERE rm.room_id = $2", unit.UnitId, unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_RemovesDroppedMembers_AndEvictsStrayManualRow()
    {
        Org org = await this.SeedOrgAsync("set-drop", 4).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "10A2", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0], org.Members[1], org.Members[2]], s_now).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level) VALUES ($1, $2, $3, 1, now(), 0, 0, 0, 0)",
            org.Id.Value,
            unit.RoomId.Value,
            org.Members[3].Value).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0], org.Members[1]], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(1, set.Removed);
        Assert.Contains(org.Members[2], set.RoomRemovedMemberIds);
        Assert.Contains(org.Members[3], set.RoomRemovedMemberIds);
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_MemberInTwoUnits_KeepsBothRooms()
    {
        Org org = await this.SeedOrgAsync("set-two", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome one = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "C", s_now).ConfigureAwait(true);
        OrgUnitMutationOutcome two = await this._units.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Campus, "Campus", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, one.UnitId, org.Members, s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, two.UnitId, [org.Members[0]], s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, one.UnitId, [org.Members[1]], s_now).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", two.RoomId.Value, org.Members[0].Value).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", one.RoomId.Value, org.Members[0].Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", one.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_UnknownMember_IsInvalid_AndRollsBackEverything()
    {
        Org org = await this.SeedOrgAsync("set-bad", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "T", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0]], s_now).ConfigureAwait(true);
        long auditBefore = await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[1], MemberId.NewVersion7()], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member WHERE unit_id = $1 AND member_id = $2", unit.UnitId, org.Members[0].Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(auditBefore, await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_AboveMax_IsInvalid()
    {
        Org org = await this.SeedOrgAsync("set-max", 1).ConfigureAwait(true);
        RequestContext ctx = OrgUnitHarness.ContextFor(org.Id, org.Admin, OrganizationRole.Admin);
        (_, Guid unitId, _) = await this._service!.UpsertUnitAsync(ctx, Guid.Empty, OrgUnitKind.Team, "T").ConfigureAwait(true);

        (OpStatus status, _, _) = await this._service.SetUnitMembersAsync(ctx, unitId, [.. Enumerable.Range(0, OrgUnitRules.MaxAssignedMembers + 1).Select(_ => MemberId.NewVersion7())]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member").ConfigureAwait(true));
    }

    [Fact]
    public async Task RenameUnit_UpdatesRoomNameAndBumpsMetaVer_NotMembers()
    {
        Org org = await this.SeedOrgAsync("rename", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "Old", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);

        OrgUnitMutationOutcome renamed = await this._units.RenameUnitAsync(org.Id, org.Admin, unit.UnitId, "New", s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, renamed.Status);
        Assert.Equal(2, renamed.MetadataVersion);
        Assert.Equal(2, renamed.AffectedMemberIds.Count);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room WHERE id = $1 AND name = 'New' AND meta_ver = 2 AND member_count = 2", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal("New", (await this._units.ListUnitsAsync(org.Id).ConfigureAwait(true)).Single().Name);
    }

    [Fact]
    public async Task DuplicateName_SameKind_IsConflict_DifferentKind_Allowed()
    {
        Org org = await this.SeedOrgAsync("dup", 1).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "Sales", s_now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await this._units.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "SALES", s_now).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this._units.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Campus, "Sales", s_now).ConfigureAwait(true)).Status);
        Assert.Equal(await this.ScalarAsync("SELECT count(*) FROM org_unit").ConfigureAwait(true), await this.ScalarAsync("SELECT count(*) FROM room WHERE managed_source LIKE 'org_unit:%'").ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteUnit_ArchivesRoom_KeepsMembersMessagesAndManagedSource_DropsAssignments()
    {
        Org org = await this.SeedOrgAsync("del", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "Gone", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body) VALUES ($1, $2, $3, 1, 1, $4, 0, 'hello')",
            org.Id.Value,
            Guid.CreateVersion7(),
            unit.RoomId.Value,
            org.Members[0].Value).ConfigureAwait(true);

        OrgUnitMutationOutcome deleted = await this._units.DeleteUnitAsync(org.Id, org.Admin, unit.UnitId, s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, deleted.Status);
        Assert.Equal(2, deleted.AffectedMemberIds.Count);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room WHERE id = $1 AND archived_at IS NOT NULL AND managed_source = 'org_unit:class' AND meta_ver = 2", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM message WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));

        long audits = await this.AuditCountAsync(org.Id, AuditAction.OrgUnitDeleted).ConfigureAwait(true);
        Assert.Equal(1L, audits);
        Assert.Equal(OpStatus.NotFound, (await this._units.DeleteUnitAsync(org.Id, org.Admin, unit.UnitId, s_now).ConfigureAwait(true)).Status);
        Assert.Equal(audits, await this.AuditCountAsync(org.Id, AuditAction.OrgUnitDeleted).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteUnit_PushesRoomDeletedToEveryFormerMember_AfterCommit()
    {
        Org org = await this.SeedOrgAsync("del-push", 3).ConfigureAwait(true);
        RequestContext ctx = OrgUnitHarness.ContextFor(org.Id, org.Admin, OrganizationRole.Admin);
        (_, Guid unitId, RoomId roomId) = await this._service!.UpsertUnitAsync(ctx, Guid.Empty, OrgUnitKind.Class, "P").ConfigureAwait(true);
        _ = await this._service.SetUnitMembersAsync(ctx, unitId, org.Members).ConfigureAwait(true);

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
        Org org = await this.SeedOrgAsync("idem", 3).ConfigureAwait(true);
        RequestContext ctx = OrgUnitHarness.ContextFor(org.Id, org.Admin, OrganizationRole.Admin);
        (_, Guid unitId, _) = await this._service!.UpsertUnitAsync(ctx, Guid.Empty, OrgUnitKind.Team, "I").ConfigureAwait(true);
        (_, int firstAdded, _) = await this._service.SetUnitMembersAsync(ctx, unitId, org.Members).ConfigureAwait(true);
        int events = this._realtime.Events.Count;

        (OpStatus status, int added, int removed) = await this._service.SetUnitMembersAsync(ctx, unitId, org.Members).ConfigureAwait(true);

        Assert.Equal(3, firstAdded);
        Assert.Equal((OpStatus.Ok, 0, 0), (status, added, removed));
        Assert.Equal(1L, await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true));
        Assert.Equal(events, this._realtime.Events.Count);
    }

    [Fact]
    public async Task SetUnitMembers_InputWithDuplicateIds_IsDeduplicated()
    {
        Org org = await this.SeedOrgAsync("dedup", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "D", s_now).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0], org.Members[0], org.Members[1], org.Members[0]], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(2, set.Added);
        Assert.Equal(2L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_AfterManualDrift_RepeatCallHealsMemberCount()
    {
        Org org = await this.SeedOrgAsync("drift", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "Dr", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE room SET member_count = 99 WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true);

        OrgUnitMutationOutcome again = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);

        Assert.Equal(0, again.Added);
        Assert.Equal(2L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_TwoConcurrentCallsSameUnit_EndStateEqualsExactlyOneInput()
    {
        Org org = await this.SeedOrgAsync("conc-same", 10).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "Race", s_now).ConfigureAwait(true);
        MemberId[] inputOne = [.. org.Members.Take(5)];
        MemberId[] inputTwo = [.. org.Members.Skip(3)];

        for (int round = 0; round < 20; round++)
        {
            MemberId[] first = round % 2 == 0 ? inputOne : inputTwo;
            MemberId[] second = round % 2 == 0 ? inputTwo : inputOne;
            OrgUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, first, s_now)),
                Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, second, s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.Equal(OpStatus.Ok, r.Status));
            HashSet<Guid> assigned = await this.GuidSetAsync("SELECT member_id FROM org_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true);
            HashSet<Guid> inRoom = await this.GuidSetAsync("SELECT member_id FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true);
            Assert.True(assigned.SetEquals(inRoom), $"round {round}: room and assignments diverged");
            Assert.True(assigned.SetEquals(inputOne.Select(m => m.Value)) || assigned.SetEquals(inputTwo.Select(m => m.Value)), $"round {round}: end state is neither input");
            Assert.Equal(assigned.Count, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task SetUnitMembers_ConcurrentWithDeleteUnit_NeverLeavesActiveRoomWithoutUnit()
    {
        Org org = await this.SeedOrgAsync("conc-del", 4).ConfigureAwait(true);

        for (int round = 0; round < 20; round++)
        {
            OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, $"Del{round}", s_now).ConfigureAwait(true);
            OrgUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now)),
                Task.Run(() => this._units.DeleteUnitAsync(org.Id, org.Admin, unit.UnitId, s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.True(r.Status is OpStatus.Ok or OpStatus.NotFound));
            Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room r WHERE r.managed_source LIKE 'org_unit:%' AND r.archived_at IS NULL AND NOT EXISTS (SELECT 1 FROM org_unit u WHERE u.room_id = r.id)").ConfigureAwait(true));
            Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task SetUnitMembers_DifferentUnitsOverlappingMembers_BothSucceedWithoutDeadlock()
    {
        Org org = await this.SeedOrgAsync("conc-over", 8).ConfigureAwait(true);
        OrgUnitMutationOutcome one = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "One", s_now).ConfigureAwait(true);
        OrgUnitMutationOutcome two = await this._units.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "Two", s_now).ConfigureAwait(true);

        for (int round = 0; round < 20; round++)
        {
            MemberId[] setOne = [.. org.Members.Take(6)];
            MemberId[] setTwo = [.. org.Members.Skip(2)];
            OrgUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, one.UnitId, round % 2 == 0 ? setOne : setTwo, s_now)),
                Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, two.UnitId, round % 2 == 0 ? setTwo : setOne, s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.Equal(OpStatus.Ok, r.Status));
        }

        Assert.Equal(await this.ScalarAsync("SELECT count(*) FROM org_unit_member WHERE unit_id = $1", one.UnitId).ConfigureAwait(true), await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", one.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(await this.ScalarAsync("SELECT count(*) FROM org_unit_member WHERE unit_id = $1", two.UnitId).ConfigureAwait(true), await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", two.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task CreateUnit_TwoConcurrentSameName_ExactlyOneCreated_OtherConflict_NoOrphanRoom()
    {
        Org org = await this.SeedOrgAsync("conc-create", 1).ConfigureAwait(true);

        for (int round = 0; round < 10; round++)
        {
            string name = $"Same{round}";
            OrgUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, name, s_now)),
                Task.Run(() => this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, name, s_now))).ConfigureAwait(true);

            Assert.Equal(1, results.Count(r => r.Status == OpStatus.Ok));
            Assert.Equal(1, results.Count(r => r.Status == OpStatus.Conflict));
        }

        Assert.Equal(10L, await this.ScalarAsync("SELECT count(*) FROM org_unit").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room r WHERE r.managed_source LIKE 'org_unit:%' AND NOT EXISTS (SELECT 1 FROM org_unit u WHERE u.room_id = r.id)").ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_DisabledMember_IsInvalid_AndRollsBackEverything()
    {
        Org org = await this.SeedOrgAsync("dis-new", 3).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "D", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0]], s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3 WHERE id = $1", org.Members[1].Value).ConfigureAwait(true);
        long auditBefore = await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", org.Id.Value).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0], org.Members[1], org.Members[2]], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(auditBefore, await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1", org.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_InvitedMember_IsAssignable()
    {
        Org org = await this.SeedOrgAsync("invited", 1).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 1 WHERE id = $1", org.Members[0].Value).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "I", s_now).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0]], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, set.Status);
        Assert.Equal(1, set.Added);
    }

    [Fact]
    public async Task SetUnitMembers_ErasedStyleScrubbedMember_IsInvalid()
    {
        Org org = await this.SeedOrgAsync("scrub", 1).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3, display_name = '', email_normalized = NULL WHERE id = $1", org.Members[0].Value).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "S", s_now).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [org.Members[0]], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_AlreadyAssignedMemberDisabledLater_ResendingFullList_Succeeds_AndOmittingItRemovesIt()
    {
        Org org = await this.SeedOrgAsync("tolerate", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "T", s_now).ConfigureAwait(true);
        MemberId a = org.Members[0];
        MemberId b = org.Members[1];
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a, b], s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3 WHERE id = $1", b.Value).ConfigureAwait(true);

        OrgUnitMutationOutcome resend = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a, b], s_now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, resend.Status);
        Assert.Equal(0, resend.Added);
        Assert.Equal(0, resend.Removed);

        OrgUnitMutationOutcome omit = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a], s_now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, omit.Status);
        Assert.Equal(1, omit.Removed);
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", unit.RoomId.Value, b.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_DisabledMemberNotYetAssigned_InSecondUnit_IsInvalid()
    {
        Org org = await this.SeedOrgAsync("tolerate-2", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome one = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "One", s_now).ConfigureAwait(true);
        OrgUnitMutationOutcome two = await this._units.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "Two", s_now).ConfigureAwait(true);
        MemberId b = org.Members[1];
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, one.UnitId, [b], s_now).ConfigureAwait(true);
        await this.ExecAsync("UPDATE member SET status = 3 WHERE id = $1", b.Value).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, two.UnitId, [b], s_now).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, set.Status);
    }

    [Fact]
    public async Task SetUnitMembers_ConcurrentDisableCommittedFirst_ReturnsInvalid_NoAssignment()
    {
        Org org = await this.SeedOrgAsync("conc-dis", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "C", s_now).ConfigureAwait(true);
        MemberId a = org.Members[0];
        MemberId b = org.Members[1];
        long auditBefore = await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true);

        OrganizationDbSession disable = await OrganizationDbSession.OpenAsync(this._runtime!, org.Id).ConfigureAwait(true);
        await using (disable.ConfigureAwait(true))
        {
            using (NpgsqlCommand update = new("UPDATE member SET status = 3 WHERE organization_id = $1 AND id = $2", disable.Connection, disable.Transaction))
            {
                _ = update.Parameters.AddWithValue(org.Id.Value);
                _ = update.Parameters.AddWithValue(b.Value);
                _ = await update.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Task<OrgUnitMutationOutcome> set = Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a, b], s_now));
            Task finished = await Task.WhenAny(set, Task.Delay(500)).ConfigureAwait(true);
            Assert.NotSame(set, finished);

            await disable.CommitAsync().ConfigureAwait(true);

            OrgUnitMutationOutcome outcome = await set.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, outcome.Status);
        }

        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM org_unit_member WHERE unit_id = $1", unit.UnitId).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM room_member WHERE room_id = $1", unit.RoomId.Value).ConfigureAwait(true));
        Assert.Equal(auditBefore, await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetUnitMembers_TwoConcurrentOverlappingSets_BothSucceed_NoMemberRowDeadlock()
    {
        Org org = await this.SeedOrgAsync("conc-share", 4).ConfigureAwait(true);
        OrgUnitMutationOutcome one = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "One", s_now).ConfigureAwait(true);
        OrgUnitMutationOutcome two = await this._units.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, "Two", s_now).ConfigureAwait(true);

        for (int round = 0; round < 20; round++)
        {
            MemberId[] abc = [.. org.Members.Take(3)];
            MemberId[] bcd = [.. org.Members.Skip(1)];
            OrgUnitMutationOutcome[] results = await Task.WhenAll(
                Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, one.UnitId, round % 2 == 0 ? abc : bcd, s_now)),
                Task.Run(() => this._units.SetUnitMembersAsync(org.Id, org.Admin, two.UnitId, round % 2 == 0 ? bcd : abc, s_now))).ConfigureAwait(true);

            Assert.All(results, r => Assert.Equal(OpStatus.Ok, r.Status));
        }
    }

    [Fact]
    public async Task Audit_StrayRoomMemberEviction_WritesOneRow_WithRoomRemovedCount()
    {
        Org org = await this.SeedOrgAsync("audit-stray", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "S", s_now).ConfigureAwait(true);
        MemberId a = org.Members[0];
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a], s_now).ConfigureAwait(true);
        await this.ExecAsync(
            "INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level) VALUES ($1, $2, $3, 1, now(), 0, 0, 0, 0)",
            org.Id.Value,
            unit.RoomId.Value,
            org.Members[1].Value).ConfigureAwait(true);
        long before = await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a], s_now).ConfigureAwait(true);

        Assert.Equal((0, 0), (set.Added, set.Removed));
        Assert.Equal(before + 1, await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true));
        List<string> details = await this.StringsAsync("SELECT detail_json::text FROM audit_log WHERE organization_id = $1 AND action = $2 ORDER BY created_at DESC, id DESC LIMIT 1", org.Id.Value, (short)AuditAction.OrgUnitMembersChanged).ConfigureAwait(true);
        Assert.Equal("{\"added\": 0, \"removed\": 0, \"roomAdded\": 0, \"roomRemoved\": 1}", Assert.Single(details));
        Assert.Equal(1L, await this.ScalarAsync("SELECT member_count FROM room WHERE id = $1", unit.RoomId.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task Audit_RoomRowMissingForAssignee_ReAdd_WritesOneRow_WithRoomAddedCount()
    {
        Org org = await this.SeedOrgAsync("audit-readd", 1).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "R", s_now).ConfigureAwait(true);
        MemberId a = org.Members[0];
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a], s_now).ConfigureAwait(true);
        await this.ExecAsync("DELETE FROM room_member WHERE room_id = $1 AND member_id = $2", unit.RoomId.Value, a.Value).ConfigureAwait(true);
        long before = await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true);

        OrgUnitMutationOutcome set = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [a], s_now).ConfigureAwait(true);

        Assert.Equal((0, 0), (set.Added, set.Removed));
        Assert.Equal(before + 1, await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true));
        List<string> details = await this.StringsAsync("SELECT detail_json::text FROM audit_log WHERE organization_id = $1 AND action = $2 ORDER BY created_at DESC, id DESC LIMIT 1", org.Id.Value, (short)AuditAction.OrgUnitMembersChanged).ConfigureAwait(true);
        Assert.Equal("{\"added\": 0, \"removed\": 0, \"roomAdded\": 1, \"roomRemoved\": 0}", Assert.Single(details));
    }

    [Fact]
    public async Task Audit_CreateRenameSetDelete_WritesOneRowEach_WithIdsOnlyDetail()
    {
        Org org = await this.SeedOrgAsync("audit", 2).ConfigureAwait(true);
        const string unitName = "SecretClassName";
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Class, unitName, s_now).ConfigureAwait(true);
        _ = await this._units.RenameUnitAsync(org.Id, org.Admin, unit.UnitId, unitName + "2", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);
        _ = await this._units.DeleteUnitAsync(org.Id, org.Admin, unit.UnitId, s_now).ConfigureAwait(true);

        foreach (AuditAction action in new[] { AuditAction.OrgUnitCreated, AuditAction.OrgUnitUpdated, AuditAction.OrgUnitMembersChanged, AuditAction.OrgUnitDeleted })
        {
            Assert.Equal(1L, await this.AuditCountAsync(org.Id, action).ConfigureAwait(true));
        }

        Assert.Equal(
            4L,
            await this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1 AND target_kind = $2 AND target_id = $3 AND actor_member_id = $4", org.Id.Value, (short)AuditTargetKind.OrgUnit, unit.UnitId, org.Admin.Value).ConfigureAwait(true));
        List<string> details = await this.StringsAsync("SELECT coalesce(detail_json::text, '') FROM audit_log WHERE action >= 31 AND organization_id = $1", org.Id.Value).ConfigureAwait(true);
        Assert.All(details, d => Assert.DoesNotContain(unitName, d, StringComparison.Ordinal));
        Assert.All(details, d => Assert.DoesNotContain("Member", d, StringComparison.Ordinal));
        Assert.Contains("{\"kind\": 1}", details);
        Assert.Contains("{\"added\": 2, \"removed\": 0, \"roomAdded\": 2, \"roomRemoved\": 0}", details);
    }

    [Fact]
    public async Task Audit_NoOpSet_WritesNothing()
    {
        Org org = await this.SeedOrgAsync("audit-noop", 2).ConfigureAwait(true);
        OrgUnitMutationOutcome unit = await this._units!.CreateUnitAsync(org.Id, org.Admin, OrgUnitKind.Team, "N", s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);
        long before = await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true);

        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, org.Members, s_now).ConfigureAwait(true);
        _ = await this._units.SetUnitMembersAsync(org.Id, org.Admin, unit.UnitId, [.. org.Members, .. org.Members], s_now).ConfigureAwait(true);

        Assert.Equal(before, await this.AuditCountAsync(org.Id, AuditAction.OrgUnitMembersChanged).ConfigureAwait(true));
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

    private async Task<Org> SeedOrgAsync(string slug, int memberCount)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this._identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = org,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(org, s_now);
        await this._identity.Roles.EnsureSystemRolesSeededAsync(org, roles).ConfigureAwait(false);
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
                org,
                new MemberRecord
                {
                    OrganizationId = org,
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
                    OrganizationId = org,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = admin,
                    TargetMemberId = id,
                    TargetKind = AuditTargetKind.Member,
                    TargetId = id.Value,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = s_now,
                }).ConfigureAwait(false);
        }

        return new Org(org, admin, members);
    }

    private Task<long> AuditCountAsync(OrganizationId org, AuditAction action)
        => this.ScalarAsync("SELECT count(*) FROM audit_log WHERE organization_id = $1 AND action = $2", org.Value, (short)action);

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

    private sealed record Org(OrganizationId Id, MemberId Admin, IReadOnlyList<MemberId> Members);
}
