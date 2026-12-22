// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Retention;
using Nx.Application.Retention;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>The retention purge keeps a blob while a forwarded clone still references the same object key.</summary>
public sealed class AttachmentForwardRetentionTests
{
    private const string Key = "organization/attachments/shared";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly InMemoryStorageObjectStore _objects = new();
    private readonly FakeStoredObjectInspector _inspector = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task PurgeSourceRow_WhileCloneCommitted_DoesNotDeleteBlobButRemovesRow()
    {
        StorageObjectId source = await this.AddAsync(StorageObjectStatus.Committed).ConfigureAwait(true);
        StorageObjectId clone = await this.AddAsync(StorageObjectStatus.Committed).ConfigureAwait(true);
        _objects.QueueForDeletion(_organization, source, _time.GetUtcNow());

        await this.PurgeAsync().ConfigureAwait(true);

        Assert.Empty(_inspector.DeletedKeys);
        Assert.Null(await _objects.GetObjectAsync(_organization, source).ConfigureAwait(true));
        Assert.NotNull(await _objects.GetObjectAsync(_organization, clone).ConfigureAwait(true));
    }

    [Fact]
    public async Task PurgeLastRemainingRow_DeletesBlob()
    {
        StorageObjectId only = await this.AddAsync(StorageObjectStatus.Committed).ConfigureAwait(true);
        _objects.QueueForDeletion(_organization, only, _time.GetUtcNow());

        await this.PurgeAsync().ConfigureAwait(true);

        Assert.Equal([Key], _inspector.DeletedKeys);
        Assert.Null(await _objects.GetObjectAsync(_organization, only).ConfigureAwait(true));
    }

    [Fact]
    public async Task PurgeBothRowsPendingDelete_BlobDeletedExactlyOnceOrMoreAndNoLeak()
    {
        StorageObjectId a = await this.AddAsync(StorageObjectStatus.Committed).ConfigureAwait(true);
        StorageObjectId b = await this.AddAsync(StorageObjectStatus.Committed).ConfigureAwait(true);
        _objects.QueueForDeletion(_organization, a, _time.GetUtcNow());
        _objects.QueueForDeletion(_organization, b, _time.GetUtcNow());

        await this.PurgeAsync().ConfigureAwait(true);

        Assert.NotEmpty(_inspector.DeletedKeys);
        Assert.All(_inspector.DeletedKeys, k => Assert.Equal(Key, k));
        Assert.Equal(0, _objects.CountObjects(_organization));
    }

    private async Task<StorageObjectId> AddAsync(StorageObjectStatus status)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _objects.CreatePendingObjectAsync(_organization, new StorageObjectRecord
        {
            OrganizationId = _organization,
            Id = id,
            UploaderId = MemberId.NewVersion7(),
            RoomId = RoomId.NewVersion7(),
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = Key,
            OriginalFileName = "f.pdf",
            ContentType = "application/pdf",
            SizeBytes = 1,
            Status = status,
            CreatedAt = _time.GetUtcNow(),
        }).ConfigureAwait(true);
        return id;
    }

    private async Task PurgeAsync()
    {
        IRetentionStore retention = Substitute.For<IRetentionStore>();
        RetentionPurgeService service = new(
            retention,
            _objects,
            _inspector,
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _time,
            NullLogger.Instance);
        _ = await service.PurgeOrganizationAsync(_organization, default).ConfigureAwait(true);
    }
}
