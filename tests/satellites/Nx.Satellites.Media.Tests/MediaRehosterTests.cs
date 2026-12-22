// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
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
            .ThrowsAsync(new DatabaseException(null));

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

        Assert.Equal(5, _logger.Lines.Count);
        string all = string.Join('\n', _logger.Lines);
        Assert.DoesNotContain("SECRET-SIG", all, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-path", all, StringComparison.Ordinal);
        Assert.DoesNotContain("provider.example", all, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-name", all, StringComparison.Ordinal);
        Assert.DoesNotContain("%PDF", all, StringComparison.Ordinal);
    }

    private void Insert(params Func<CancellationToken, Task>[] calls)
    {
        int call = 0;
        _ = _media.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>())
            .Returns(info => calls[Math.Min(call++, calls.Length - 1)](info.Arg<CancellationToken>()));
    }

    private static Func<CancellationToken, Task> Fails(Exception failure) => _ => Task.FromException(failure);

    private static Func<CancellationToken, Task> Succeeds => _ => Task.CompletedTask;

    private Task<MediaRehostResult> RehostPngAsync(CancellationToken ct = default)
        => this.Rehoster(Serving(MediaBytes.Png)).RehostAsync(this.Request(), ct);

    [Theory]
    [InlineData("23514")]
    [InlineData("53100")]
    public async Task RefusedInsert_RemovesTheFile(string sqlState)
    {
        this.Insert(Fails(new DatabaseException(sqlState)));

        MediaRehostResult result = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        Assert.Empty(_blobs.Objects);
        _ = _media.ReceivedWithAnyArgs(1).InsertOmniMediaObjectAsync(default, default!, default);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("08006")]
    [InlineData("57P01")]
    [InlineData("40003")]
    [InlineData("58030")]
    [InlineData("XX000")]
    public async Task UnknownOutcome_OfACommittedInsert_KeepsTheFileAndSucceeds(string? sqlState)
    {
        this.Insert(Fails(new DatabaseException(sqlState)), Succeeds);

        MediaRehostResult result = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        _ = Assert.Single(_blobs.Objects);
    }

    [Fact]
    public async Task UnknownOutcome_OfAnInsertThatNeverArrived_IsSentAgainWithTheSameRecord()
    {
        List<StorageObjectRecord> sent = [];
        this.Insert(Fails(new TimeoutException()), Succeeds);
        _media.When(m => m.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>()))
            .Do(info => sent.Add(info.Arg<StorageObjectRecord>()));

        MediaRehostResult result = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, sent.Count);
        Assert.Same(sent[0], sent[1]);
        Assert.Equal(sent[0].ObjectKey, Assert.Single(_blobs.Objects).Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("25006")]
    public async Task UnsettledOutcome_KeepsTheFileAndLogsItsIds(string? secondState)
    {
        StorageObjectRecord? sent = null;
        this.Insert(Fails(new DatabaseException(null)), Fails(new DatabaseException(secondState)));
        _media.When(m => m.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>()))
            .Do(info => sent = info.Arg<StorageObjectRecord>());

        MediaRehostResult result = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        _ = Assert.Single(_blobs.Objects);
        Assert.Contains(_logger.Lines, l => l.Contains(sent!.Id.Value.ToString(), StringComparison.Ordinal)
            && l.Contains(_organization.Value.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedRemoval_LeavesTheResult_AndIsLogged()
    {
        this.Insert(Fails(new DatabaseException("23514")));
        _blobs.DeleteFailure = new MediaStorageException("x", new AmazonS3Exception("x") { StatusCode = HttpStatusCode.Forbidden, ErrorCode = "AccessDenied" });

        MediaRehostResult result = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        Assert.True(result.IsTransient);
        Assert.Contains(_logger.Lines, l => l.Contains("could not be removed", StringComparison.Ordinal)
            && l.Contains("AmazonS3Exception (HTTP 403, code AccessDenied)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HangingRemoval_EndsAtItsTimeLimit()
    {
        this.Insert(Fails(new DatabaseException("23514")));
        _blobs.DeleteHangs = true;

        Task<MediaRehostResult> run = this.RehostPngAsync();
        await _blobs.DeleteStarted.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(4));

        MediaRehostResult result = await run.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);
        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        Assert.Contains(_logger.Lines, l => l.Contains("could not be removed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancelledBetweenPutAndInsert_RemovesTheFile()
    {
        using CancellationTokenSource caller = new();
        _blobs.AfterPut = caller.Cancel;

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.RehostPngAsync(caller.Token)).ConfigureAwait(true);

        Assert.Equal(1, _blobs.Puts);
        Assert.Empty(_blobs.Objects);
        _ = _media.DidNotReceiveWithAnyArgs().InsertOmniMediaObjectAsync(default, default!, default);
    }

    [Fact]
    public async Task RefusedInsert_OfACancelledCall_RemovesTheFile()
    {
        using CancellationTokenSource caller = new();
        this.Insert(async _ =>
        {
            await caller.CancelAsync().ConfigureAwait(false);
            throw new DatabaseException("23514");
        });

        _ = await this.RehostPngAsync(caller.Token).ConfigureAwait(true);

        Assert.Empty(_blobs.Objects);
    }

    [Fact]
    public async Task CancelledDuringInsert_DoesNotSendAgain_KeepsTheFileAndLogsItsIds()
    {
        using CancellationTokenSource caller = new();
        StorageObjectRecord? sent = null;
        this.Insert(async _ =>
        {
            await caller.CancelAsync().ConfigureAwait(false);
            throw new OperationCanceledException();
        });
        _media.When(m => m.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>()))
            .Do(info => sent = info.Arg<StorageObjectRecord>());

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.RehostPngAsync(caller.Token)).ConfigureAwait(true);

        _ = _media.ReceivedWithAnyArgs(1).InsertOmniMediaObjectAsync(default, default!, default);
        _ = Assert.Single(_blobs.Objects);
        this.AssertIdsLogged("A media file is kept", sent!);
    }

    [Fact]
    public async Task CancelledDuringTheSecondInsert_LogsTheIds()
    {
        using CancellationTokenSource caller = new();
        StorageObjectRecord? sent = null;
        this.Insert(
            Fails(new DatabaseException(null)),
            async _ => await caller.CancelAsync().ConfigureAwait(false));
        _media.When(m => m.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>()))
            .Do(info => sent = info.Arg<StorageObjectRecord>());

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.RehostPngAsync(caller.Token)).ConfigureAwait(true);

        _ = Assert.Single(_blobs.Objects);
        this.AssertIdsLogged("A media file is kept", sent!);
    }

    [Fact]
    public async Task CancelledPut_RemovesTheFileAndLogsItsIds()
    {
        _blobs.AfterPut = () => throw new OperationCanceledException();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.RehostPngAsync()).ConfigureAwait(true);

        Assert.Empty(_blobs.Objects);
        _ = Assert.Single(_logger.Lines, l => l.Contains("had no answer", StringComparison.Ordinal)
            && l.Contains(_organization.Value.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task PutRefusedByTheBucket_SendsNoRemoval()
    {
        _blobs.Fail = true;
        _blobs.Failure = new MediaStorageException("x", new AmazonS3Exception("x") { StatusCode = HttpStatusCode.Forbidden, ErrorCode = "AccessDenied" });

        _ = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.Equal(0, _blobs.Deletes);
    }

    // The real store against a port nothing listens on: the put gets no answer and the removal fails too.
    [Fact]
    public async Task UnreachableBucket_IsATransientResult_AndTheFailedRemovalIsLoggedWithItsIds()
    {
        using S3MediaBlobStore store = S3FailureServer.Store(S3FailureServer.ClosedPort());
        MediaRehoster rehoster = new(
            new GuardedMediaDownloader(["provider.example"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, Serving(MediaBytes.Png), (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
            store,
            _media,
            TimeProvider.System,
            _logger);

        MediaRehostResult result = await rehoster.RehostAsync(this.Request(), default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        _ = _media.DidNotReceiveWithAnyArgs().InsertOmniMediaObjectAsync(default, default!, default);
        _ = Assert.Single(_logger.Lines, l => l.Contains("upload failed", StringComparison.Ordinal));
        _ = Assert.Single(_logger.Lines, l => l.Contains("could not be removed", StringComparison.Ordinal)
            && l.Contains(_organization.Value.ToString(), StringComparison.Ordinal));
    }

    private void AssertIdsLogged(string message, StorageObjectRecord record)
        => Assert.Single(_logger.Lines, l => l.Contains(message, StringComparison.Ordinal)
            && l.Contains(record.Id.Value.ToString(), StringComparison.Ordinal)
            && l.Contains(_organization.Value.ToString(), StringComparison.Ordinal));

    [Fact]
    public async Task FailedStore_LogsTypeStatusAndCode_AndNothingElse()
    {
        const string Secret = "SENTINEL-0900000000-key/name";
        _blobs.Fail = true;
        _blobs.Failure = new MediaStorageException(Secret, new AmazonS3Exception(Secret) { StatusCode = HttpStatusCode.Forbidden, ErrorCode = "InvalidAccessKeyId" });
        _ = await this.RehostPngAsync().ConfigureAwait(true);
        _blobs.Failure = new MediaStorageException(Secret, new AmazonS3Exception(Secret) { StatusCode = HttpStatusCode.BadRequest, ErrorCode = Secret });
        _ = await this.RehostPngAsync().ConfigureAwait(true);
        _blobs.Fail = false;
        this.Insert(Fails(new DatabaseException("53100", Secret)));
        _ = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.Equal(3, _logger.Lines.Count);
        Assert.Contains("AmazonS3Exception (HTTP 403, code InvalidAccessKeyId)", _logger.Lines[0], StringComparison.Ordinal);
        Assert.Contains("HTTP 400, code other", _logger.Lines[1], StringComparison.Ordinal);
        Assert.Contains("DatabaseException (SqlState 53100)", _logger.Lines[2], StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", string.Join('\n', _logger.Lines), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PutWithoutAnAnswer_RemovesWhatMayHaveBeenWritten()
    {
        _blobs.AfterPut = () => throw new MediaStorageException("x", new TimeoutException());

        MediaRehostResult result = await this.RehostPngAsync().ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Transport, result.Failure);
        Assert.Empty(_blobs.Objects);
    }

    private sealed class DatabaseException(string? sqlState, string message = "x") : DbException(message)
    {
        public override string? SqlState => sqlState;
    }
}
