// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Application.Retention;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>The sweep of unused profile pictures and the writers that race it, under the RLS-bound runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresUnusedPictureIntegrationTests : IAsyncLifetime
{
    private const short Avatar = 1;
    private const short Cover = 2;
    private const short RoomPicture = 3;
    private const short ChatFile = 4;
    private const short CustomerMedia = 5;
    private const short DataExport = 6;
    private const short Logo = 7;

    private static readonly DateTimeOffset s_uploaded = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(s_uploaded.AddHours(25));
    private readonly FakeStoredObjectClient _inspector = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    /// <summary>The runtime role under the application name that <see cref="PauseWritersBeforeUpdateAsync"/> stops.</summary>
    private NpgsqlDataSource? _paused;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);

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
        _runtime = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        runtimeBuilder.ApplicationName = "paused-writer";
        _paused = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_paused is not null)
        {
            await _paused.DisposeAsync().ConfigureAwait(false);
        }

        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ReplacedPicturesAndAnUnsetLogo_AreQueuedAfter24Hours_AndNotBefore()
    {
        Seeded s = await this.SeedAsync("replaced").ConfigureAwait(true);
        Guid oldAvatar = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);
        Guid oldCover = await this.SeedObjectAsync(s, Cover).ConfigureAwait(true);
        Guid oldRoom = await this.SeedObjectAsync(s, RoomPicture).ConfigureAwait(true);
        Guid newAvatar = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);
        Guid newCover = await this.SeedObjectAsync(s, Cover).ConfigureAwait(true);
        Guid newRoom = await this.SeedObjectAsync(s, RoomPicture).ConfigureAwait(true);
        Guid unsetLogo = await this.SeedObjectAsync(s, Logo).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SetProfileAsync(s, oldAvatar, oldCover).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.SetRoomAsync(s, oldRoom).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.SetProfileAsync(s, newAvatar, newCover).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.SetRoomAsync(s, newRoom).ConfigureAwait(true));

        RetentionPassResult early = await this.Service(new FakeTimeProvider(s_uploaded.AddHours(24).AddSeconds(-1))).PurgeOrganizationAsync(s.Organization, default).ConfigureAwait(true);
        RetentionPassResult due = await this.Service(new FakeTimeProvider(s_uploaded.AddHours(24).AddSeconds(1))).PurgeOrganizationAsync(s.Organization, default).ConfigureAwait(true);

        Assert.Equal(0, early.ObjectsQueued);
        Assert.Equal(4, due.ObjectsQueued);
        Assert.Equal(4, due.ObjectsDeleted);
        await this.AssertObjectsAsync(s, [newAvatar, newCover, newRoom]).ConfigureAwait(true);
        Guid[] removed = [oldAvatar, oldCover, oldRoom, unsetLogo];
        Assert.Equal(
            removed.Select(id => Key(s.Organization, id)).Order(StringComparer.Ordinal),
            _inspector.DeletedKeys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task PicturesInUseUnderAnyPurpose_AndOtherKindsOfFile_AreNeverQueued()
    {
        Seeded s = await this.SeedAsync("inuse").ConfigureAwait(true);
        Guid coverAsAvatar = await this.SeedObjectAsync(s, Cover).ConfigureAwait(true);
        Guid avatarAsCover = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);
        Guid logoAsRoom = await this.SeedObjectAsync(s, Logo).ConfigureAwait(true);
        Guid roomAsLogo = await this.SeedObjectAsync(s, RoomPicture).ConfigureAwait(true);
        List<Guid> kept = [coverAsAvatar, avatarAsCover, logoAsRoom, roomAsLogo];
        await this.ExecAsync($"UPDATE member SET avatar_object_id = '{coverAsAvatar}', cover_object_id = '{avatarAsCover}' WHERE organization_id = '{s.Organization.Value}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE room SET avatar_object_id = '{logoAsRoom}' WHERE organization_id = '{s.Organization.Value}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET logo_object_id = '{roomAsLogo}' WHERE id = '{s.Organization.Value}';").ConfigureAwait(true);
        foreach (short purpose in new[] { ChatFile, CustomerMedia, DataExport })
        {
            kept.Add(await this.SeedObjectAsync(s, purpose).ConfigureAwait(true));
        }

        // The picture sweep alone: the chat file here is one that no message holds, which its own sweep takes.
        int queued = await this.SweepAsync(s).ConfigureAwait(true);

        Assert.Equal(0, queued);
        await this.AssertObjectsAsync(s, kept).ConfigureAwait(true);
    }

    [Fact]
    public async Task LegalHoldOfTheOrganizationOrTheRoom_KeepsUnusedPictures()
    {
        Seeded held = await this.SeedAsync("held").ConfigureAwait(true);
        Seeded roomHeld = await this.SeedAsync("roomheld").ConfigureAwait(true);
        Guid heldAvatar = await this.SeedObjectAsync(held, Avatar).ConfigureAwait(true);
        Guid heldRoomPicture = await this.SeedObjectAsync(roomHeld, RoomPicture, roomHeld.Room).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{held.Organization.Value}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE room SET legal_hold = true WHERE organization_id = '{roomHeld.Organization.Value}';").ConfigureAwait(true);

        RetentionPassResult organizationPass = await this.Service(_time).PurgeOrganizationAsync(held.Organization, default).ConfigureAwait(true);
        RetentionPassResult roomPass = await this.Service(_time).PurgeOrganizationAsync(roomHeld.Organization, default).ConfigureAwait(true);

        Assert.Equal(0, organizationPass.ObjectsQueued);
        Assert.Equal(0, roomPass.ObjectsQueued);
        await this.AssertObjectsAsync(held, [heldAvatar]).ConfigureAwait(true);
        await this.AssertObjectsAsync(roomHeld, [heldRoomPicture]).ConfigureAwait(true);
    }

    [Fact]
    public async Task SweepOfOneOrganization_LeavesAnotherUntouched()
    {
        Seeded a = await this.SeedAsync("sweep-a").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("sweep-b").ConfigureAwait(true);
        _ = await this.SeedObjectAsync(a, Avatar).ConfigureAwait(true);
        Guid other = await this.SeedObjectAsync(b, Avatar).ConfigureAwait(true);

        RetentionPassResult result = await this.Service(_time).PurgeOrganizationAsync(a.Organization, default).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsQueued);
        await this.AssertObjectsAsync(a, []).ConfigureAwait(true);
        await this.AssertObjectsAsync(b, [other]).ConfigureAwait(true);
    }

    [Fact]
    public async Task MorePicturesInUseThanOneBatch_DoNotHideAnUnusedOne()
    {
        Seeded s = await this.SeedAsync("batch").ConfigureAwait(true);
        for (int i = 0; i < 5; i++)
        {
            Guid used = await this.SeedObjectAsync(s, Avatar, committedAt: s_uploaded.AddMinutes(-10 + i)).ConfigureAwait(true);
            _ = await this.SeedMemberAsync(s.Organization, used).ConfigureAwait(true);
        }

        Guid unused = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);

        int queued = await new PostgresRetentionStore(_runtime!)
            .QueueUnusedProfilePicturesAsync(s.Organization, s_uploaded.AddHours(1), _time.GetUtcNow(), 2, default).ConfigureAwait(true);

        Assert.Equal(1, queued);
        Assert.Equal((short)3, await this.ScalarAsync<short>($"SELECT status FROM storage_object WHERE id = '{unused}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task SweepFirst_AssignmentOfAQueuedPictureWaits_ThenIsRefusedAndChangesNothing()
    {
        Seeded s = await this.SeedAsync("sweepfirst").ConfigureAwait(true);
        Guid avatar = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);
        Guid roomPicture = await this.SeedObjectAsync(s, RoomPicture).ConfigureAwait(true);
        Guid cover = await this.SeedObjectAsync(s, Cover).ConfigureAwait(true);
        Guid logo = await this.SeedObjectAsync(s, Logo).ConfigureAwait(true);

        foreach ((Guid picture, Func<Task<OpStatus>> assign) in new (Guid, Func<Task<OpStatus>>)[]
        {
            (avatar, () => this.SetProfileAsync(s, avatar, null)),
            (roomPicture, () => this.SetRoomAsync(s, roomPicture)),
            (cover, () => this.SetProfileAsync(s, null, cover)),
            (logo, () => SetLogoAsync(s, logo, _runtime!)),
        })
        {
            NpgsqlConnection sweep = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
            await using (sweep.ConfigureAwait(true))
            {
                NpgsqlTransaction transaction = await sweep.BeginTransactionAsync().ConfigureAwait(true);
                using NpgsqlCommand queue = sweep.CreateCommand();
                queue.CommandText = $"UPDATE storage_object SET status = 3 WHERE id = '{picture}';";
                _ = await queue.ExecuteNonQueryAsync().ConfigureAwait(true);

                Task<OpStatus> assignment = assign();
                await this.WaitForLockWaiterAsync(assignment).ConfigureAwait(true);
                await transaction.CommitAsync().ConfigureAwait(true);

                Assert.Equal(OpStatus.Invalid, await assignment.ConfigureAwait(true));
            }
        }

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM member WHERE organization_id = '{s.Organization.Value}' AND avatar_object_id IS NULL AND cover_object_id IS NULL;").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM organization WHERE id = '{s.Organization.Value}' AND logo_object_id IS NULL;").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM room WHERE organization_id = '{s.Organization.Value}' AND avatar_object_id IS NULL AND meta_ver = (SELECT min(meta_ver) FROM room WHERE organization_id = '{s.Organization.Value}');").ConfigureAwait(true));
    }

    [Fact]
    public async Task AssignmentNotYetCommitted_IsSkippedByTheSweepWithoutWaiting()
    {
        Seeded s = await this.SeedAsync("inflight").ConfigureAwait(true);
        Guid avatar = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);

        NpgsqlConnection assignment = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (assignment.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await assignment.BeginTransactionAsync().ConfigureAwait(true);
            using NpgsqlCommand hold = new($"SELECT 1 FROM storage_object WHERE id = '{avatar}' FOR SHARE;", assignment, transaction);
            _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);

            RetentionPassResult result = await this.Service(_time).PurgeOrganizationAsync(s.Organization, default)
                .WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(true);

            Assert.Equal(0, result.ObjectsQueued);
            await transaction.RollbackAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AssignmentCommittedWhileTheSweepWasReading_KeepsThePicture()
    {
        Seeded s = await this.SeedAsync("assignfirst").ConfigureAwait(true);
        Guid avatar = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);

        // Stops the sweep's picking statement after it took its snapshot and before it locked a row.
        await this.ExecAsync(
            """
            CREATE FUNCTION test_pause_sweep() RETURNS boolean LANGUAGE plpgsql VOLATILE AS $f$
            BEGIN
                IF current_query() LIKE '%SKIP LOCKED%' THEN
                    PERFORM pg_advisory_xact_lock_shared(529);
                END IF;
                RETURN true;
            END
            $f$;
            CREATE POLICY test_pause_sweep ON storage_object AS RESTRICTIVE FOR SELECT TO nx_app USING (test_pause_sweep());
            """).ConfigureAwait(true);

        NpgsqlConnection gate = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            using NpgsqlCommand close = new("SELECT pg_advisory_lock(529);", gate);
            _ = await close.ExecuteNonQueryAsync().ConfigureAwait(true);

            Task<int> sweep = new PostgresRetentionStore(_runtime!)
                .QueueUnusedProfilePicturesAsync(s.Organization, s_uploaded.AddHours(1), _time.GetUtcNow(), 10, default);
            await this.WaitForLockWaiterAsync(sweep).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await this.SetProfileAsync(s, avatar, null).ConfigureAwait(true));

            using NpgsqlCommand open = new("SELECT pg_advisory_unlock(529);", gate);
            _ = await open.ExecuteNonQueryAsync().ConfigureAwait(true);

            Assert.Equal(0, await sweep.ConfigureAwait(true));
        }

        await this.AssertObjectsAsync(s, [avatar]).ConfigureAwait(true);
    }

    [Fact]
    public async Task UnchangedAvatarWrittenBack_HoldsTheMemberRow_SoAReplaceAndASweepCannotComeBetween()
    {
        Seeded s = await this.SeedAsync("memberrow").ConfigureAwait(true);
        Guid kept = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);
        Guid next = await this.SeedObjectAsync(s, Avatar, committedAt: s_uploaded.AddHours(2)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SetProfileAsync(s, kept, null).ConfigureAwait(true));

        await this.AssertNoWriterComesBetweenAsync(
            s,
            "member",
            () => this.SetProfileAsync(s, kept, null, _paused!),
            () => this.SetProfileAsync(s, next, null)).ConfigureAwait(true);

        await this.AssertStoredPictureIsCommittedAsync($"SELECT avatar_object_id FROM member WHERE organization_id = '{s.Organization.Value}' AND id = '{s.Member}'").ConfigureAwait(true);
    }

    [Fact]
    public async Task UnchangedRoomPictureWrittenBack_HoldsTheRoomRow_SoAReplaceAndASweepCannotComeBetween()
    {
        Seeded s = await this.SeedAsync("roomrow").ConfigureAwait(true);
        Guid kept = await this.SeedObjectAsync(s, RoomPicture).ConfigureAwait(true);
        Guid next = await this.SeedObjectAsync(s, RoomPicture, committedAt: s_uploaded.AddHours(2)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SetRoomAsync(s, kept).ConfigureAwait(true));

        await this.AssertNoWriterComesBetweenAsync(
            s,
            "room",
            () => this.SetRoomAsync(s, kept, _paused!),
            () => this.SetRoomAsync(s, next)).ConfigureAwait(true);

        await this.AssertStoredPictureIsCommittedAsync($"SELECT avatar_object_id FROM room WHERE organization_id = '{s.Organization.Value}'").ConfigureAwait(true);
    }

    [Fact]
    public async Task LogoAssignmentNotYetCommitted_HoldsTheObject_SoTheSweepSkipsIt()
    {
        Seeded s = await this.SeedAsync("logofirst").ConfigureAwait(true);
        Guid logo = await this.SeedObjectAsync(s, Logo).ConfigureAwait(true);
        await this.PauseWritersBeforeUpdateAsync("organization").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<OpStatus> assignment = SetLogoAsync(s, logo, _paused!);
            await this.WaitForLockWaiterAsync(assignment).ConfigureAwait(true);

            int queued = await this.SweepAsync(s).ConfigureAwait(true);
            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await assignment.ConfigureAwait(true));
            Assert.Equal(0, queued);
        }

        await this.AssertStoredPictureIsCommittedAsync($"SELECT logo_object_id FROM organization WHERE id = '{s.Organization.Value}'").ConfigureAwait(true);
    }

    [Fact]
    public async Task ProfileSavedWithAReplacedPictureId_IsRefusedOnceThePictureIsQueued()
    {
        Seeded s = await this.SeedAsync("seconddevice").ConfigureAwait(true);
        Guid first = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);
        Guid second = await this.SeedObjectAsync(s, Avatar).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SetProfileAsync(s, first, null).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.SetProfileAsync(s, second, null).ConfigureAwait(true));
        _ = await new PostgresRetentionStore(_runtime!)
            .QueueUnusedProfilePicturesAsync(s.Organization, s_uploaded.AddHours(1), _time.GetUtcNow(), 10, default).ConfigureAwait(true);

        OpStatus stale = await this.SetProfileAsync(s, first, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, stale);
        Assert.Equal(second, await this.ScalarAsync<Guid>($"SELECT avatar_object_id FROM member WHERE organization_id = '{s.Organization.Value}' AND id = '{s.Member}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task SweepPick_ReadsThePicturesInUseOnce_EvenWhenTheyDoNotFitInHashMemory()
    {
        Seeded s = await this.SeedAsync("plan").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status, avatar_object_id)
            SELECT '{s.Organization.Value}', gen_random_uuid(), 'Member ' || i, 1, 2, gen_random_uuid()
            FROM generate_series(1, 5000) AS i;
            ANALYZE member;
            """).ConfigureAwait(true);

        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand memory = new("SET work_mem = '64kB';", conn);
            _ = await memory.ExecuteNonQueryAsync().ConfigureAwait(true);
            using NpgsqlCommand explain = new("EXPLAIN (FORMAT JSON) " + RetentionSql.LockUnusedProfilePictures.TrimEnd().TrimEnd(';'), conn);
            _ = explain.Parameters.AddWithValue(s.Organization.Value);
            _ = explain.Parameters.AddWithValue(s_uploaded);
            _ = explain.Parameters.AddWithValue(10);
            using JsonDocument plan = JsonDocument.Parse((string)(await explain.ExecuteScalarAsync().ConfigureAwait(true))!);

            // A subplan runs again for every candidate picture once its result is too large to hash.
            Assert.False(ReadInSubPlan(plan.RootElement[0].GetProperty("Plan"), "member", false), plan.RootElement.GetRawText());
        }
    }

    [Fact]
    public async Task SweepPick_ReadsThePicturesInUseOnce_WhenTheStatisticsExpectNone()
    {
        Seeded s = await this.SeedAsync("stale").ConfigureAwait(true);
        string organization = $"'{s.Organization.Value}'";
        await this.ExecAsync(
            $"""
            ALTER TABLE member SET (autovacuum_enabled = off);
            ANALYZE member;
            INSERT INTO member (organization_id, id, display_name, organization_role, status, avatar_object_id)
            SELECT {organization}, gen_random_uuid(), 'Member ' || i, 1, 2, gen_random_uuid() FROM generate_series(1, 2000) AS i;
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            SELECT {organization}, avatar_object_id, id, 1, 'k/' || id, 'f.png', 'image/png', 5, 2, '2026-12-19T09:00:00Z', '2026-12-19T09:00:00Z'
            FROM member WHERE avatar_object_id IS NOT NULL LIMIT 500;
            ANALYZE storage_object;
            """).ConfigureAwait(true);

        await PostgresPlan.AssertReadOnceAsync(
            _admin!,
            RetentionSql.LockUnusedProfilePictures,
            "member",
            s.Organization.Value,
            s_uploaded.AddDays(1),
            500).ConfigureAwait(true);
    }

    private static bool ReadInSubPlan(JsonElement node, string relation, bool inSubPlan)
    {
        inSubPlan |= node.TryGetProperty("Parent Relationship", out JsonElement parent) && parent.GetString() == "SubPlan";
        if (inSubPlan && node.TryGetProperty("Relation Name", out JsonElement name) && name.GetString() == relation)
        {
            return true;
        }

        return node.TryGetProperty("Plans", out JsonElement plans)
            && plans.EnumerateArray().Any(child => ReadInSubPlan(child, relation, inSubPlan));
    }

    [Fact]
    public async Task RoomProfileSavedWithoutAPicture_KeepsTheStoredOne()
    {
        Seeded s = await this.SeedAsync("keeproom").ConfigureAwait(true);
        Guid picture = await this.SeedObjectAsync(s, RoomPicture).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SetRoomAsync(s, picture).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await this.SetRoomAsync(s, null).ConfigureAwait(true));

        Assert.Equal(picture, await this.ScalarAsync<Guid>($"SELECT avatar_object_id FROM room WHERE organization_id = '{s.Organization.Value}';").ConfigureAwait(true));
    }

    private static string Key(OrganizationId organization, Guid id) => $"{organization.Value:N}/pictures/{id:N}";

    private RetentionPurgeService Service(TimeProvider time)
        => new(
            new PostgresRetentionStore(_runtime!),
            new PostgresStorageObjectDeletionQueue(_runtime!),
            _inspector,
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            time,
            RetentionFailureLogger.Instance);

    private async Task<OpStatus> SetProfileAsync(Seeded s, Guid? avatar, Guid? cover, NpgsqlDataSource? source = null)
    {
        MemberRecord member = new()
        {
            OrganizationId = s.Organization,
            Id = new MemberId(s.Member),
            DisplayName = "Member",
            Role = OrganizationRole.Member,
            Status = MemberStatus.Active,
            AvatarObjectId = avatar is { } a ? new StorageObjectId(a) : null,
            CoverObjectId = cover is { } c ? new StorageObjectId(c) : null,
        };
        (OpStatus status, _) = await new PostgresMemberCredentialStore(source ?? _runtime!).UpdateMemberProfileAsync(s.Organization, member).ConfigureAwait(false);
        return status;
    }

    private async Task<OpStatus> SetRoomAsync(Seeded s, Guid? picture, NpgsqlDataSource? source = null)
    {
        (OpStatus status, RoomRecord? _) = await new PostgresRoomModerationStore(source ?? _runtime!)
            .UpdateRoomProfileAsync(s.Organization, new RoomId(s.Room), "room", null, picture is { } p ? new StorageObjectId(p) : null)
            .ConfigureAwait(false);
        return status;
    }

    private static async Task<OpStatus> SetLogoAsync(Seeded s, Guid logo, NpgsqlDataSource source)
    {
        (OpStatus status, _) = await new PostgresOrganizationStore(source)
            .SetOrganizationLogoAsync(s.Organization, new MemberId(s.Member), new StorageObjectId(logo), s_uploaded.AddHours(1))
            .ConfigureAwait(false);
        return status;
    }

    private static async Task OpenGateAsync(NpgsqlConnection gate)
    {
        using NpgsqlCommand open = new("SELECT pg_advisory_unlock(530);", gate);
        _ = await open.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<NpgsqlConnection> CloseGateAsync()
    {
        NpgsqlConnection gate = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        using NpgsqlCommand close = new("SELECT pg_advisory_lock(530);", gate);
        _ = await close.ExecuteNonQueryAsync().ConfigureAwait(false);
        return gate;
    }

    /// <summary>
    /// Stops a writer of <see cref="_paused"/> at the closed gate as its update of <paramref name="table"/> starts: after
    /// everything it read and locked before, and before the update locks a row itself.
    /// </summary>
    private Task PauseWritersBeforeUpdateAsync(string table)
        => this.ExecAsync(
            $"""
            CREATE FUNCTION test_pause_writer() RETURNS trigger LANGUAGE plpgsql AS $f$
            BEGIN
                IF current_setting('application_name') = 'paused-writer' THEN
                    PERFORM pg_advisory_xact_lock_shared(530);
                END IF;
                RETURN NULL;
            END
            $f$;
            CREATE TRIGGER test_pause_writer BEFORE UPDATE ON {table} FOR EACH STATEMENT EXECUTE FUNCTION test_pause_writer();
            """);

    /// <summary>
    /// Pauses <paramref name="writeBack"/> between its read and its update, then runs <paramref name="replace"/> and a sweep.
    /// The replacement either waits for the row or, without the row lock, commits before the sweep.
    /// </summary>
    private async Task AssertNoWriterComesBetweenAsync(Seeded s, string table, Func<Task<OpStatus>> writeBack, Func<Task<OpStatus>> replace)
    {
        await this.PauseWritersBeforeUpdateAsync(table).ConfigureAwait(false);
        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(false);
        await using (gate.ConfigureAwait(false))
        {
            Task<OpStatus> first = writeBack();
            await this.WaitForLockWaiterAsync(first).ConfigureAwait(false);
            Task<OpStatus> second = replace();
            await this.WaitForLockWaitersAsync(2, second).ConfigureAwait(false);

            _ = await this.SweepAsync(s).ConfigureAwait(false);
            await OpenGateAsync(gate).ConfigureAwait(false);

            Assert.Equal(OpStatus.Ok, await first.ConfigureAwait(false));
            Assert.Equal(OpStatus.Ok, await second.ConfigureAwait(false));
        }
    }

    private Task<int> SweepAsync(Seeded s)
        => new PostgresRetentionStore(_runtime!)
            .QueueUnusedProfilePicturesAsync(s.Organization, s_uploaded.AddHours(1), _time.GetUtcNow(), 10, default)
            .WaitAsync(TimeSpan.FromSeconds(20));

    private async Task AssertStoredPictureIsCommittedAsync(string pictureId)
        => Assert.Equal((short)2, await this.ScalarAsync<short>($"SELECT status FROM storage_object WHERE id = ({pictureId});").ConfigureAwait(false));

    /// <summary>Waits until <paramref name="count"/> backends wait for a lock, or <paramref name="operation"/> ends.</summary>
    private async Task WaitForLockWaitersAsync(long count, Task operation)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!operation.IsCompleted && await this.LockWaitersAsync().ConfigureAwait(false) < count)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "The lock waiters did not appear.");
            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        }
    }

    private Task<long> LockWaitersAsync()
        => this.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock';");

    /// <summary>Waits until a backend of this database waits for a lock; fails when <paramref name="operation"/> ends first.</summary>
    private async Task WaitForLockWaiterAsync(Task operation)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (await this.LockWaitersAsync().ConfigureAwait(false) == 0)
        {
            Assert.False(operation.IsCompleted, "The operation finished without waiting for the lock.");
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "No lock waiter appeared.");
            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        }
    }

    /// <summary>Asserts that the committed storage objects of the organization are exactly <paramref name="expected"/>.</summary>
    private async Task AssertObjectsAsync(Seeded s, IReadOnlyList<Guid> expected)
    {
        Guid[] committed = await this.ScalarAsync<Guid[]>($"SELECT COALESCE(array_agg(id), '{{}}') FROM storage_object WHERE organization_id = '{s.Organization.Value}' AND status = 2;").ConfigureAwait(false);
        Assert.Equal(expected.Order(), committed.Order());
    }

    private async Task<Seeded> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}', 'Organization {slug}', 1);").ConfigureAwait(false);
        Guid member = await this.SeedMemberAsync(organization, null).ConfigureAwait(false);
        Guid room = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{organization.Value}', '{room}', 2, 'room', '{member}');").ConfigureAwait(false);
        return new Seeded(organization, member, room);
    }

    private async Task<Guid> SeedMemberAsync(OrganizationId organization, Guid? avatar)
    {
        Guid id = Guid.CreateVersion7();
        string picture = avatar is { } a ? $"'{a}'" : "NULL";
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status, avatar_object_id) VALUES ('{organization.Value}', '{id}', 'Member', 1, 2, {picture});").ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> SeedObjectAsync(Seeded s, short purpose, Guid? room = null, DateTimeOffset? committedAt = null)
    {
        Guid id = Guid.CreateVersion7();
        string committed = (committedAt ?? s_uploaded).ToString("O", CultureInfo.InvariantCulture);
        string roomId = room is { } r ? $"'{r}'" : "NULL";
        await this.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{s.Organization.Value}', '{id}', '{s.Member}', {roomId}, {purpose}, '{Key(s.Organization, id)}', 'f.png', 'image/png', 5, 2, '{committed}', '{committed}');
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed record Seeded(OrganizationId Organization, Guid Member, Guid Room);
}
