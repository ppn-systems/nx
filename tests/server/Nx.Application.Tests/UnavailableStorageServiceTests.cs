// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests;

public sealed class UnavailableStorageServiceTests
{
    private static readonly StorageObjectId s_objectId = new(Guid.Parse("01920000-0000-7000-8000-000000000001"));

    private readonly UnavailableStorageService _service = new();

    [Fact]
    public async Task RequestUpload_RepliesUnavailableWithoutObjectOrTicket()
    {
        RequestObjectUploadOutcome outcome = await _service.RequestUploadAsync(
            default,
            new RequestObjectUploadCommand
            {
                Purpose = StorageObjectPurpose.ChatAttachment,
                OriginalFileName = "file.png",
                ContentType = "image/png",
                SizeBytes = 10,
            });

        Assert.Equal(OpStatus.Unavailable, outcome.Status);
        Assert.Equal(Guid.Empty, outcome.ObjectId.Value);
        Assert.Empty(outcome.SidecarBaseUrl);
        Assert.Empty(outcome.PresignTicket);
        Assert.Equal(0L, outcome.ExpiresAtUnixMs);
    }

    [Fact]
    public async Task CompleteUpload_RepliesUnavailable()
        => Assert.Equal(OpStatus.Unavailable, await _service.CompleteUploadAsync(default, s_objectId));

    [Fact]
    public async Task RequestDownload_RepliesUnavailableWithoutObjectOrTicket()
    {
        RequestObjectDownloadOutcome outcome = await _service.RequestDownloadAsync(default, s_objectId);

        Assert.Equal(OpStatus.Unavailable, outcome.Status);
        Assert.Equal(Guid.Empty, outcome.ObjectId.Value);
        Assert.Empty(outcome.SidecarBaseUrl);
        Assert.Empty(outcome.PresignTicket);
        Assert.Empty(outcome.OriginalFileName);
        Assert.Empty(outcome.ContentType);
        Assert.Equal(0L, outcome.SizeBytes);
        Assert.Equal(0L, outcome.ExpiresAtUnixMs);
    }
}
