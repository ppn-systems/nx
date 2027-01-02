// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Storage;
using Nx.Application.Retention;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Retention;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Forward clone and blob-sharing guard against real PostgreSQL (CI only).</summary>
[Trait("Category", "Integration")]
public sealed class AttachmentForwardStoreIntegrationTests : IAsyncLifetime
{
    private readonly FakeStoredObjectClient _inspector = new();
    private SendPathHarness _db = null!;
    private PostgresStorageObjectStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresStorageObjectStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Clone_CommittedSource_InsertsRowInDestinationRoom()
    {
        (OrganizationId organization, RoomId source, RoomId destination, MemberId member, Guid sourceId) = await this.ArrangeAsync("clone", 2).ConfigureAwait(true);
        StorageObjectId clone = StorageObjectId.NewVersion7();

        bool cloned = await _store.CloneCommittedObjectAsync(organization, new StorageObjectId(sourceId), clone, destination, member, _db.Now).ConfigureAwait(true);

        Assert.True(cloned);
        Assert.NotEqual(source, destination);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{clone.Value}' AND room_id = '{destination.Value}' AND object_key = 'k/{sourceId}' AND status = 2 AND purpose = 4 AND uploader_id = '{member.Value}';").ConfigureAwait(true));
        Assert.False(await _store.CloneCommittedObjectAsync(organization, new StorageObjectId(sourceId), clone, destination, member, _db.Now).ConfigureAwait(true));
    }

    [Fact]
    public async Task AttachmentSendFacts_ReflectTheMessagesThatCarryTheClientIdAndTheObject()
    {
        (OrganizationId organization, RoomId source, _, MemberId member, Guid sourceId) = await this.ArrangeAsync("facts", 2).ConfigureAwait(true);
        StorageObjectId objectId = new(sourceId);
        Nx.Abstractions.Persistence.Chat.Messages.ChatStoreAppendRequest request = _db.Request(source, member, "with file");
        Guid clientId = request.ClientMessageId!.Value;

        AttachmentSendFacts? before = await _store.GetAttachmentSendFactsAsync(organization, objectId, member, clientId).ConfigureAwait(true);
        Assert.NotNull(before);
        Assert.Equal(await _store.GetObjectAsync(organization, objectId).ConfigureAwait(true), before.Record);
        Assert.False(before.AlreadySent);
        Assert.False(before.ReferencedByMessage);

        Nx.Abstractions.Persistence.Chat.Messages.ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, request).ConfigureAwait(true);

        AttachmentSendFacts? stored = await _store.GetAttachmentSendFactsAsync(organization, objectId, member, clientId).ConfigureAwait(true);
        Assert.True(stored!.AlreadySent);
        Assert.False(stored.ReferencedByMessage);

        // A client id is the sender's own: another member asking with it has sent nothing.
        MemberId colleague = await _db.AddMemberAsync(organization, MemberStatus.Active).ConfigureAwait(true);
        AttachmentSendFacts? theirs = await _store.GetAttachmentSendFactsAsync(organization, objectId, colleague, clientId).ConfigureAwait(true);
        Assert.False(theirs!.AlreadySent);

        await _db.ExecAdminAsync($"UPDATE message SET attachment_object_id = '{sourceId}' WHERE organization_id = '{organization.Value}' AND id = '{sent.Message!.Id.Value}';").ConfigureAwait(true);

        AttachmentSendFacts? referenced = await _store.GetAttachmentSendFactsAsync(organization, objectId, member, Guid.CreateVersion7()).ConfigureAwait(true);
        Assert.False(referenced!.AlreadySent);
        Assert.True(referenced.ReferencedByMessage);
    }

    [Fact]
    public async Task AttachmentSendFacts_OtherOrganization_ReturnsNull()
    {
        (_, _, _, MemberId member, Guid sourceId) = await this.ArrangeAsync("facts-a", 2).ConfigureAwait(true);
        (OrganizationId other, _, _, _, _) = await this.ArrangeAsync("facts-b", 2).ConfigureAwait(true);

        Assert.Null(await _store.GetAttachmentSendFactsAsync(other, new StorageObjectId(sourceId), member, Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Clone_RecalledSource_ReturnsFalse()
    {
        (OrganizationId organization, _, RoomId destination, MemberId member, Guid sourceId) = await this.ArrangeAsync("recalled", 2).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE storage_object SET status = 4 WHERE organization_id = '{organization.Value}' AND id = '{sourceId}';").ConfigureAwait(true);

        bool cloned = await _store.CloneCommittedObjectAsync(organization, new StorageObjectId(sourceId), StorageObjectId.NewVersion7(), destination, member, _db.Now).ConfigureAwait(true);

        Assert.False(cloned);
    }

    [Fact]
    public async Task Clone_OtherOrganization_ReturnsFalse()
    {
        (_, _, RoomId destination, MemberId member, Guid sourceId) = await this.ArrangeAsync("alpha", 2).ConfigureAwait(true);
        (OrganizationId other, _, _, _, _) = await this.ArrangeAsync("beta", 2).ConfigureAwait(true);

        bool cloned = await _store.CloneCommittedObjectAsync(other, new StorageObjectId(sourceId), StorageObjectId.NewVersion7(), destination, member, _db.Now).ConfigureAwait(true);

        Assert.False(cloned);
    }

    [Fact]
    public async Task Clone_NonAttachmentSource_ReturnsFalse()
    {
        (OrganizationId organization, _, RoomId destination, MemberId member, Guid sourceId) = await this.ArrangeAsync("avatar", 2).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE storage_object SET purpose = 1 WHERE organization_id = '{organization.Value}' AND id = '{sourceId}';").ConfigureAwait(true);

        bool cloned = await _store.CloneCommittedObjectAsync(organization, new StorageObjectId(sourceId), StorageObjectId.NewVersion7(), destination, member, _db.Now).ConfigureAwait(true);

        Assert.False(cloned);
    }

    [Fact]
    public async Task ListObjectsPendingDeletion_OtherOrganization_ReturnsNothing()
    {
        (OrganizationId organization, _, _, _, Guid sourceId) = await this.ArrangeAsync("owner", 2).ConfigureAwait(true);
        (OrganizationId other, _, _, _, _) = await this.ArrangeAsync("stranger", 2).ConfigureAwait(true);
        await this.QueueAsync(organization, sourceId).ConfigureAwait(true);

        IReadOnlyList<PendingObjectDeletion> due = await new PostgresStorageObjectDeletionQueue(_db.Runtime).ListObjectsPendingDeletionAsync(other, _db.Now, 10).ConfigureAwait(true);

        Assert.Empty(due);
    }

    [Fact]
    public async Task ListObjectsPendingDeletion_SharedKey_ReportsBlobShared()
    {
        (OrganizationId organization, _, RoomId destination, MemberId member, Guid sourceId) = await this.ArrangeAsync("shared", 2).ConfigureAwait(true);
        Assert.True(await _store.CloneCommittedObjectAsync(organization, new StorageObjectId(sourceId), StorageObjectId.NewVersion7(), destination, member, _db.Now).ConfigureAwait(true));
        await this.QueueAsync(organization, sourceId).ConfigureAwait(true);

        IReadOnlyList<PendingObjectDeletion> due = await new PostgresStorageObjectDeletionQueue(_db.Runtime).ListObjectsPendingDeletionAsync(organization, _db.Now, 10).ConfigureAwait(true);

        PendingObjectDeletion item = Assert.Single(due);
        Assert.True(item.BlobShared);
    }

    [Fact]
    public async Task FullPass_PurgesSourceWhileCloneLives_DoesNotDeleteBlob()
    {
        (OrganizationId organization, _, RoomId destination, MemberId member, Guid sourceId) = await this.ArrangeAsync("pass", 2).ConfigureAwait(true);
        StorageObjectId clone = StorageObjectId.NewVersion7();
        Assert.True(await _store.CloneCommittedObjectAsync(organization, new StorageObjectId(sourceId), clone, destination, member, _db.Now).ConfigureAwait(true));
        await this.QueueAsync(organization, sourceId).ConfigureAwait(true);

        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Empty(_inspector.DeletedKeys);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{sourceId}';").ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{clone.Value}' AND status = 2;").ConfigureAwait(true));
    }

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff+00", System.Globalization.CultureInfo.InvariantCulture);

    private Task QueueAsync(OrganizationId organization, Guid objectId)
        => _db.ExecAdminAsync($"UPDATE storage_object SET status = 3, purge_attempts = 0, purge_requested_at = '{Iso(_db.Now)}', purge_next_attempt_at = '{Iso(_db.Now)}' WHERE organization_id = '{organization.Value}' AND id = '{objectId}';");

    private RetentionPurgeService Service()
        => new(
            new PostgresRetentionStore(_db.Runtime),
            new PostgresStorageObjectDeletionQueue(_db.Runtime),
            _inspector,
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _db.Time,
            RetentionFailureLogger.Instance);

    private async Task<(OrganizationId Organization, RoomId Source, RoomId Destination, MemberId Member, Guid SourceObjectId)> ArrangeAsync(string slug, int members)
    {
        (OrganizationId organization, List<MemberId> ids) = await _db.SeedOrganizationAsync(slug, members).ConfigureAwait(true);
        RoomId source = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, ids[0], ids).ConfigureAwait(true);
        RoomId destination = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, ids[0], ids).ConfigureAwait(true);
        Guid objectId = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{organization.Value}', '{objectId}', '{ids[0].Value}', '{source.Value}', 4, 'k/{objectId}', 'plan.pdf', 'application/pdf', 10, 2, now(), now());
            """).ConfigureAwait(true);
        return (organization, source, destination, ids[0], objectId);
    }
}
