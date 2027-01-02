// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Storage;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>Recalled chat attachments: Recalled (4) -> PendingDelete (3) after the grace, then deleted through the inspector (real PostgreSQL, RLS-bound runtime role).</summary>
[Trait("Category", "Integration")]
public sealed class PostgresRecalledAttachmentPurgeIntegrationTests : IAsyncLifetime
{
    private readonly FakeStoredObjectClient _inspector = new();
    private SendPathHarness _db = null!;
    private PostgresMessageMutationStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresMessageMutationStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Recall_StampsPurgeRequestedAtWithRecallTime_AndStatusIsRecalled()
    {
        (OrganizationId organization, RoomId room, MemberId sender, Guid obj) = await this.RecalledAsync("stamp").ConfigureAwait(true);

        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' AND status = 4 AND purge_requested_at = '{Iso(_db.Now)}';").ConfigureAwait(true));
        Assert.NotEqual(Guid.Empty, room.Value);
        Assert.NotEqual(Guid.Empty, sender.Value);
    }

    [Fact]
    public async Task RecalledAttachment_BeforeGrace_StaysRecalledAndInspectorNotCalled()
    {
        (OrganizationId organization, _, _, Guid obj) = await this.RecalledAsync("before").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace - TimeSpan.FromMinutes(1));

        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' AND status = 4;").ConfigureAwait(true));
        Assert.Empty(_inspector.DeletedKeys);
    }

    [Fact]
    public async Task RecalledAttachment_AfterGrace_IsPromotedToPendingDeleteWithQueueColumns()
    {
        (OrganizationId organization, _, _, Guid obj) = await this.RecalledAsync("after").ConfigureAwait(true);
        DateTimeOffset recalledAt = _db.Now;
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);
        DateTimeOffset now = _db.Now;

        int promoted = await new PostgresRetentionStore(_db.Runtime)
            .QueueRecalledAttachmentsAsync(organization, now - RetentionPurgeService.RecalledAttachmentGrace, now, 100, default).ConfigureAwait(true);

        Assert.Equal(1, promoted);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' AND status = 3 AND purge_attempts = 0 AND purge_next_attempt_at = '{Iso(now)}' AND purge_requested_at = '{Iso(recalledAt)}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RecalledAttachment_FullPass_DeletesBlobThroughInspectorThenRemovesRow()
    {
        (OrganizationId organization, _, _, Guid obj) = await this.RecalledAsync("full").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsQueued);
        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Equal([$"k/{obj}"], _inspector.DeletedKeys);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RecalledAttachment_InspectorFails_KeepsRowPendingDeleteWithBackoff()
    {
        (OrganizationId organization, _, _, Guid obj) = await this.RecalledAsync("fail").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);
        _inspector.DeleteResult = false;
        DateTimeOffset now = _db.Now;

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeferred);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' AND status = 3 AND purge_attempts = 1 AND purge_next_attempt_at = '{Iso(now + ObjectDeletionBackoff.Delay(1))}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task RecalledAttachment_SecondPass_IsNoOpWithSameRowCounts()
    {
        (OrganizationId organization, _, _, _) = await this.RecalledAsync("twice").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);
        RetentionPurgeService service = this.Service();
        _ = await service.PurgeOrganizationAsync(organization, default).ConfigureAwait(true);
        long objects = await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        int deletes = _inspector.DeletedKeys.Count;

        RetentionPassResult second = await service.PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(new RetentionPassResult(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), second);
        Assert.Equal(objects, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(deletes, _inspector.DeletedKeys.Count);
    }

    [Fact]
    public async Task RecalledAttachment_LegacyRowWithNullPurgeRequestedAt_IsDueImmediately()
    {
        (OrganizationId organization, _, _, Guid obj) = await this.RecalledAsync("legacy").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE storage_object SET purge_requested_at = NULL WHERE organization_id = '{organization.Value}' AND id = '{obj}';").ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsQueued);
        Assert.Equal(1, result.ObjectsDeleted);
    }

    [Fact]
    public async Task RecalledAttachment_LegalHoldOrganization_StaysRecalled()
    {
        (OrganizationId organization, _, _, Guid obj) = await this.RecalledAsync("holdorg").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);
        await _db.ExecAdminAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Value}';").ConfigureAwait(true);

        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' AND status = 4;").ConfigureAwait(true));
        Assert.Empty(_inspector.DeletedKeys);
    }

    [Fact]
    public async Task RecalledAttachment_LegalHoldRoom_StaysRecalled()
    {
        (OrganizationId organization, RoomId room, _, Guid obj) = await this.RecalledAsync("holdroom").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);
        await _db.ExecAdminAsync($"UPDATE room SET legal_hold = true WHERE organization_id = '{organization.Value}' AND id = '{room.Value}';").ConfigureAwait(true);

        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' AND status = 4;").ConfigureAwait(true));
        Assert.Empty(_inspector.DeletedKeys);
    }

    [Fact]
    public async Task RecalledAttachment_RowLockedByAnotherTransaction_IsSkippedThenPromotedOnceUnlocked()
    {
        (OrganizationId organization, _, _, Guid obj) = await this.RecalledAsync("lock").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);
        PostgresRetentionStore store = new(_db.Runtime);
        DateTimeOffset now = _db.Now;

        NpgsqlConnection conn = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new($"SELECT 1 FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' FOR UPDATE;", conn, tx))
                {
                    _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);
                }

                int skipped = await store.QueueRecalledAttachmentsAsync(organization, now - RetentionPurgeService.RecalledAttachmentGrace, now, 100, default).ConfigureAwait(true);
                Assert.Equal(0, skipped);
                await tx.RollbackAsync().ConfigureAwait(true);
            }
        }

        int promoted = await store.QueueRecalledAttachmentsAsync(organization, now - RetentionPurgeService.RecalledAttachmentGrace, now, 100, default).ConfigureAwait(true);
        Assert.Equal(1, promoted);
    }

    [Fact]
    public async Task RecalledAttachment_BatchLimit_PromotesAtMostLimitPerCall()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("batch", 1).ConfigureAwait(true);
        for (int i = 0; i < 3; i++)
        {
            await this.SeedRecalledObjectAsync(organization, members[0], null, _db.Now.AddHours(-3)).ConfigureAwait(true);
        }

        PostgresRetentionStore store = new(_db.Runtime);
        DateTimeOffset now = _db.Now;

        Assert.Equal(2, await store.QueueRecalledAttachmentsAsync(organization, now, now, 2, default).ConfigureAwait(true));
        Assert.Equal(1, await store.QueueRecalledAttachmentsAsync(organization, now, now, 2, default).ConfigureAwait(true));
        Assert.Equal(0, await store.QueueRecalledAttachmentsAsync(organization, now, now, 2, default).ConfigureAwait(true));
    }

    [Fact]
    public async Task RecalledAttachment_StillReferencedByAnotherMessage_IsNotPromoted()
    {
        (OrganizationId organization, RoomId room, MemberId sender, Guid obj) = await this.RecalledAsync("ref").ConfigureAwait(true);
        ChatStoreAppendResult other = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, sender, "other")).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET attachment_object_id = '{obj}' WHERE organization_id = '{organization.Value}' AND id = '{other.Message!.Id.Value}';").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, result.ObjectsQueued);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{obj}' AND status = 4;").ConfigureAwait(true));
        Assert.Empty(_inspector.DeletedKeys);
    }

    [Fact]
    public async Task RecalledAttachment_OtherOrganizationSameShape_IsUntouchedByThisOrganizationsPass()
    {
        (OrganizationId organizationA, _, _, Guid objA) = await this.RecalledAsync("organizationA").ConfigureAwait(true);
        (OrganizationId organizationB, _, _, Guid objB) = await this.RecalledAsync("organizationB").ConfigureAwait(true);
        _db.Time.Advance(RetentionPurgeService.RecalledAttachmentGrace);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organizationA, default).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organizationA.Value}' AND id = '{objA}';").ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organizationB.Value}' AND id = '{objB}' AND status = 4;").ConfigureAwait(true));
    }

    [Fact]
    public async Task RecalledAttachment_DownloadAuthorization_IsDeniedInRecalledAndInPendingDeleteState()
    {
        (OrganizationId organization, _, MemberId sender, Guid obj) = await this.RecalledAsync("dl").ConfigureAwait(true);
        StorageService storage = new(
            new PostgresStorageObjectStore(_db.Runtime),
            _db.Rooms,
            _db.RoomAccess,
            _db.Identity.Members,
            new HmacKeccakStorageTicketSigner("recalled-purge-download-secret-2026"),
            _db.Time,
            "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());

        RequestObjectDownloadTicketOutcome recalled = await storage.RequestDownloadAsync(_db.Context(organization, sender), new StorageObjectId(obj)).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, recalled.Status);

        await _db.ExecAdminAsync($"UPDATE storage_object SET status = 3 WHERE organization_id = '{organization.Value}' AND id = '{obj}';").ConfigureAwait(true);
        RequestObjectDownloadTicketOutcome pending = await storage.RequestDownloadAsync(_db.Context(organization, sender), new StorageObjectId(obj)).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, pending.Status);
    }

    [Fact]
    public async Task Migration_0012_AppliedTwice_NoError_AndIndexExists()
    {
        await SqlMigrationRunner.MigrateAsync(_db.Admin).ConfigureAwait(true);
        await SqlMigrationRunner.MigrateAsync(_db.Admin).ConfigureAwait(true);

        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_indexes WHERE indexname = 'ix_storage_object_recalled';").ConfigureAwait(true));
    }

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff+00", CultureInfo.InvariantCulture);

    private RetentionPurgeService Service()
        => new(
            new PostgresRetentionStore(_db.Runtime),
            new PostgresStorageObjectDeletionQueue(_db.Runtime),
            _inspector,
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _db.Time,
            RetentionFailureLogger.Instance);

    /// <summary>Seeds an organization, a channel and a message with a Committed attachment, then recalls it through the real store at the harness clock.</summary>
    private async Task<(OrganizationId Organization, RoomId Room, MemberId Sender, Guid ObjectId)> RecalledAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "with file")).ConfigureAwait(true);
        Guid objectId = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{organization.Value}', '{objectId}', '{members[0].Value}', '{room.Value}', 4, 'k/{objectId}', 'plan.pdf', 'application/pdf', 10, 2, now(), now());
            UPDATE message SET attachment_object_id = '{objectId}', attachment_file_name = 'plan.pdf', attachment_content_type = 'application/pdf', attachment_size_bytes = 10, attachment_count = 1
            WHERE organization_id = '{organization.Value}' AND id = '{sent.Message!.Id.Value}';
            """).ConfigureAwait(true);

        MessageMutationResult recalled = await _store
            .RecallMessageAsync(organization, room, sent.Message.Id, members[0], canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.Updated, recalled.Status);
        return (organization, room, members[0], objectId);
    }

    private Task SeedRecalledObjectAsync(OrganizationId organization, MemberId uploader, RoomId? room, DateTimeOffset recalledAt)
    {
        Guid id = Guid.CreateVersion7();
        string roomSql = room is { } r ? $"'{r.Value}'" : "NULL";
        return _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at, purge_requested_at)
            VALUES ('{organization.Value}', '{id}', '{uploader.Value}', {roomSql}, 4, 'k/{id}', 'f.bin', 'application/octet-stream', 5, 4, now(), now(), '{Iso(recalledAt)}');
            """);
    }
}
