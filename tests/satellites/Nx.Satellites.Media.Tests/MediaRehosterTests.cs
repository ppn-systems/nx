// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Data.Common;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Satellites.Http;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Satellites.Media.Tests;

public sealed class MediaRehosterTests
{
    private const string Url = "https://cdn.provider.example/secret-path/a.jpg?sig=SECRET-SIG";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();

    private MediaRehoster Rehoster(ScriptedHandler handler)
        => new(
            new GuardedMediaDownloader(["provider.example"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
            _blobs,
            _media,
            _time,
            _logger);

    private static ScriptedHandler Serving(byte[] body) => new ScriptedHandler().Route(Url, () => MediaBytes.Ok(body));

    private MediaRehostRequest Request(MediaFamily family = MediaFamily.Image, string fileName = "", long maxBytes = long.MaxValue)
        => new(_organization, Url, "photo", family, fileName, maxBytes);

    private void AssertNothingStored(MediaRehostResult result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(Guid.Empty, result.ObjectId);
        Assert.Equal(0, _blobs.Puts);
        _ = _media.DidNotReceiveWithAnyArgs().InsertOmniMediaObjectAsync(default, default!, default);
    }

    [Fact]
    public async Task GoodFile_IsPutUnderAnOrganizationKey_AndRecordedCommitted()
    {
        StorageObjectRecord? stored = null;
        await _media.InsertOmniMediaObjectAsync(_organization, Arg.Do<StorageObjectRecord>(r => stored = r), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        MediaRehostResult result = await this.Rehoster(Serving(MediaBytes.Png)).RehostAsync(this.Request(), default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.NotNull(stored);
        Assert.Equal(StorageObjectPurpose.OmniMedia, stored.Purpose);
        Assert.Equal(StorageObjectStatus.Committed, stored.Status);
        Assert.Equal(default, stored.UploaderId);
        Assert.Equal(_time.GetUtcNow(), stored.CommittedAt);
        Assert.Equal((3, 2), (stored.ImageWidth, stored.ImageHeight));
        Assert.Equal(StorageDomainPolicy.BuildObjectKey(_organization, StorageObjectPurpose.OmniMedia, stored.Id), stored.ObjectKey);
        Assert.Equal(stored.ObjectKey, Assert.Single(_blobs.Objects).Key);
        Assert.Equal(stored.Id.Value, result.ObjectId);
        Assert.Equal(("image/png", "image.png"), (result.ContentType, result.FileName));
        Assert.Equal(MediaBytes.Png.Length, result.SizeBytes);
        Assert.Equal("image.png", stored.OriginalFileName);
    }

    [Fact]
    public async Task SuppliedFileName_IsStored()
    {
        MediaRehostResult result = await this.Rehoster(Serving(MediaBytes.Pdf)).RehostAsync(this.Request(MediaFamily.Any, "bao-gia.pdf"), default).ConfigureAwait(true);

        Assert.Equal("bao-gia.pdf", result.FileName);
        await _media.Received(1).InsertOmniMediaObjectAsync(_organization, Arg.Is<StorageObjectRecord>(r => r.OriginalFileName == "bao-gia.pdf"), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task WrongFamily_IsAPermanentTypeMismatch()
    {
        MediaRehostResult result = await this.Rehoster(Serving(MediaBytes.Html)).RehostAsync(this.Request(), default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TypeMismatch, result.Failure);
        Assert.False(result.IsTransient);
        this.AssertNothingStored(result);
    }

    [Fact]
    public async Task OverTheRequestCap_IsPermanentlyTooLarge_AndAtTheCapIsStored()
    {
        MediaRehostResult over = await this.Rehoster(Serving(MediaBytes.Png)).RehostAsync(this.Request(maxBytes: MediaBytes.Png.Length - 1), default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooLarge, over.Failure);
        Assert.False(over.IsTransient);
        this.AssertNothingStored(over);

        MediaRehostResult at = await this.Rehoster(Serving(MediaBytes.Png)).RehostAsync(this.Request(maxBytes: MediaBytes.Png.Length), default).ConfigureAwait(true);

        Assert.True(at.IsSuccess);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task FailedDownload_KeepsItsRetryClass(HttpStatusCode status, bool transient)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Status(status));

        MediaRehostResult result = await this.Rehoster(handler).RehostAsync(this.Request(), default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HttpStatus, result.Failure);
        Assert.Equal(transient, result.IsTransient);
        this.AssertNothingStored(result);
    }

    [Fact]
    public async Task FailedPut_IsTransient_AndRecordsNothing()
    {
        _blobs.Fail = true;

        MediaRehostResult result = await this.Rehoster(Serving(MediaBytes.Png)).RehostAsync(this.Request(), default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        Assert.True(result.IsTransient);
        this.AssertNothingStored(result);
    }

    [Fact]
    public async Task FailedInsert_IsATransientResult_NotAnException()
    {
        _ = _media.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DatabaseDownException());

        MediaRehostResult result = await this.Rehoster(Serving(MediaBytes.Png)).RehostAsync(this.Request(), default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        Assert.True(result.IsTransient);
        Assert.Equal(Guid.Empty, result.ObjectId);
    }

    [Fact]
    public async Task Logs_NeverContainTheUrlFileNameOrBytes()
    {
        _ = await this.Rehoster(Serving(MediaBytes.Pdf)).RehostAsync(this.Request(MediaFamily.Any, "secret-name.pdf"), default).ConfigureAwait(true);
        _ = await this.Rehoster(Serving(MediaBytes.Html)).RehostAsync(this.Request(), default).ConfigureAwait(true);
        _ = await this.Rehoster(new ScriptedHandler()).RehostAsync(this.Request(), default).ConfigureAwait(true);
        _blobs.Fail = true;
        _ = await this.Rehoster(Serving(MediaBytes.Png)).RehostAsync(this.Request(), default).ConfigureAwait(true);

        Assert.Equal(4, _logger.Lines.Count);
        string all = string.Join('\n', _logger.Lines);
        Assert.DoesNotContain("SECRET-SIG", all, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-path", all, StringComparison.Ordinal);
        Assert.DoesNotContain("provider.example", all, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-name", all, StringComparison.Ordinal);
        Assert.DoesNotContain("%PDF", all, StringComparison.Ordinal);
    }

    private sealed class DatabaseDownException : DbException
    {
    }
}
