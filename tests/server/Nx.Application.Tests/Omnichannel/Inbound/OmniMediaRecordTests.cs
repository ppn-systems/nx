// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbound;

/// <summary>The committed omnichannel media record built by <see cref="StorageDomainPolicy"/>.</summary>
public sealed class OmniMediaRecordTests
{
    [Fact]
    public void NewCommittedOmniMedia_BuildsTheCommittedOrganizationScopedRecord()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectId id = StorageObjectId.NewVersion7();
        DateTimeOffset now = new(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);

        StorageObjectRecord record = StorageDomainPolicy.NewCommittedOmniMedia(organization, id, "a.png", "image/png", 1234, 640, 480, now);

        Assert.Equal(organization, record.OrganizationId);
        Assert.Equal(id, record.Id);
        Assert.Equal(default, record.UploaderId);
        Assert.Equal(StorageObjectPurpose.OmniMedia, record.Purpose);
        Assert.Equal(StorageDomainPolicy.BuildObjectKey(organization, StorageObjectPurpose.OmniMedia, id), record.ObjectKey);
        Assert.Equal("a.png", record.OriginalFileName);
        Assert.Equal("image/png", record.ContentType);
        Assert.Equal(1234, record.SizeBytes);
        Assert.Equal(640, record.ImageWidth);
        Assert.Equal(480, record.ImageHeight);
        Assert.Equal(StorageObjectStatus.Committed, record.Status);
        Assert.Equal(now, record.CreatedAt);
        Assert.Equal(now, record.CommittedAt);
    }
}
