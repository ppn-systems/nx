// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Media;
using Nx.Satellites.Http;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerMediaRehosterTests
{
    private const string Url = "https://scontent.xx.fbcdn.net/v/secret-path/a.jpg?sig=SECRET-SIG";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

    private MessengerMediaRehoster Rehoster(ScriptedHandler handler, Microsoft.Extensions.Logging.ILogger? logger = null)
        => new(
            new GuardedMediaDownloader(["fbcdn.net", "fbsbx.com"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
            _blobs,
            _media,
            _time,
            logger ?? NullLogger.Instance);

    [Fact]
    public async Task Rehost_Image_WritesOrganizationScopedKey_AndCommittedOmniMediaObject()
    {
        StorageObjectRecord? stored = null;
        await _media.InsertOmniMediaObjectAsync(_organization, Arg.Do<StorageObjectRecord>(r => stored = r), Arg.Any<System.Threading.CancellationToken>()).ConfigureAwait(true);
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, "image", Url, default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.NotNull(stored);
        Assert.Equal(StorageObjectPurpose.OmniMedia, stored.Purpose);
        Assert.Equal(StorageObjectStatus.Committed, stored.Status);
        Assert.Equal(default, stored.UploaderId);
        Assert.Equal("image/jpeg", stored.ContentType);
        Assert.Equal(StorageDomainPolicy.BuildObjectKey(_organization, StorageObjectPurpose.OmniMedia, stored.Id), stored.ObjectKey);
        Assert.StartsWith($"{_organization.Value:N}/", stored.ObjectKey, StringComparison.Ordinal);
        Assert.Equal(_time.GetUtcNow(), stored.CommittedAt);
        Assert.Equal(stored.ObjectKey, Assert.Single(_blobs.Objects).Key);
        Assert.Equal(stored.Id.Value, result.Attachment!.ObjectId);
        Assert.Null(result.Attachment.SourceUrl);
        Assert.Equal("image.jpg", result.Attachment.FileName);
    }

    [Fact]
    public async Task Rehost_DeclaredImageButHtmlBytes_IsTypeMismatch_AndWritesNothing()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Html));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, "image", Url, default).ConfigureAwait(true);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaDownloadFailure.TypeMismatch, result.Failure);
        Assert.False(result.IsTransient);
        Assert.Equal(0, _blobs.Puts);
        await _media.DidNotReceiveWithAnyArgs().InsertOmniMediaObjectAsync(default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Rehost_FileType_StoresOctetStream_NotInline()
    {
        StorageObjectRecord? stored = null;
        await _media.InsertOmniMediaObjectAsync(_organization, Arg.Do<StorageObjectRecord>(r => stored = r), Arg.Any<System.Threading.CancellationToken>()).ConfigureAwait(true);
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok([1, 2, 3, 4, 5]));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, "file", Url, default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal("application/octet-stream", stored!.ContentType);
        Assert.Equal("file.bin", stored.OriginalFileName);
        Assert.False(StorageDomainPolicy.IsInlineSafeContentType(stored.ContentType));
    }

    [Fact]
    public async Task Rehost_AudioDeclared_AcceptsMp4VoiceNote()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Mp4));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, "audio", Url, default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal("video/mp4", result.Attachment!.ContentType);
    }

    [Fact]
    public async Task Rehost_AacAudio_IsStoredAsAudioAacNamedAudioAac()
    {
        byte[] aac = new byte[16];
        new byte[] { 0xFF, 0xF1, 0x50, 0x80, 0x00, 0x1F, 0xFC }.CopyTo(aac, 0);
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(aac));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, "audio", Url, default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal("audio/aac", result.Attachment!.ContentType);
        Assert.Equal("audio.aac", result.Attachment.FileName);
    }

    [Theory]
    [InlineData("location")]
    [InlineData("template")]
    [InlineData("fallback")]
    [InlineData("")]
    [InlineData("IMAGE")]
    [InlineData("files")]
    public void IsDownloadableType_UnknownType_ReturnsFalse(string type)
        => Assert.False(MessengerMediaRehoster.IsDownloadableType(type));

    [Theory]
    [InlineData("image")]
    [InlineData("video")]
    [InlineData("audio")]
    [InlineData("file")]
    public void IsDownloadableType_KnownTypes_ReturnsTrue(string type)
        => Assert.True(MessengerMediaRehoster.IsDownloadableType(type));

    [Theory]
    [InlineData("location")]
    [InlineData("template")]
    [InlineData("fallback")]
    [InlineData("")]
    [InlineData("IMAGE")]
    [InlineData("files")]
    public async Task RehostAsync_UnknownType_DoesNotDownloadAndReturnsUnsupportedType(string type)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, type, Url, default).ConfigureAwait(true);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaDownloadFailure.UnsupportedType, result.Failure);
        Assert.False(result.IsTransient);
        Assert.Empty(handler.Requested);
        Assert.Equal(0, _blobs.Puts);
    }

    [Theory]
    [InlineData("location")]
    [InlineData("template")]
    [InlineData("fallback")]
    [InlineData("")]
    public async Task Rehost_UnknownProviderType_IsNotDownloaded(string type)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, type, Url, default).ConfigureAwait(true);

        Assert.False(result.IsSuccess);
        Assert.Empty(handler.Requested);
        Assert.Equal(0, _blobs.Puts);
    }

    [Fact]
    public async Task Rehost_BlobFailure_IsTransient()
    {
        _blobs.Fail = true;
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, "image", Url, default).ConfigureAwait(true);

        Assert.False(result.IsSuccess);
        Assert.True(result.IsTransient);
    }

    [Fact]
    public async Task Rehost_InsertFailure_IsTransient()
    {
        _ = _media.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<System.Threading.CancellationToken>())
            .ThrowsAsync(new Npgsql.NpgsqlException("db down"));
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        MessengerRehostResult result = await this.Rehoster(handler).RehostAsync(_organization, "image", Url, default).ConfigureAwait(true);

        Assert.False(result.IsSuccess);
        Assert.True(result.IsTransient);
    }

    [Fact]
    public async Task Rehost_Logs_NeverContainUrlOrFileName()
    {
        ListLogger logger = new();
        ScriptedHandler ok = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));
        _ = await this.Rehoster(ok, logger).RehostAsync(_organization, "image", Url, default).ConfigureAwait(true);
        ScriptedHandler mismatch = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Html));
        _ = await this.Rehoster(mismatch, logger).RehostAsync(_organization, "image", Url, default).ConfigureAwait(true);
        _blobs.Fail = true;
        _ = await this.Rehoster(ok, logger).RehostAsync(_organization, "image", Url, default).ConfigureAwait(true);
        ScriptedHandler denied = new();
        _ = await this.Rehoster(denied, logger).RehostAsync(_organization, "image", "https://evil.example/x?sig=SECRET-SIG", default).ConfigureAwait(true);

        Assert.NotEmpty(logger.Lines);
        foreach (string line in logger.Lines)
        {
            Assert.DoesNotContain("SECRET-SIG", line, StringComparison.Ordinal);
            Assert.DoesNotContain("fbcdn", line, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-path", line, StringComparison.Ordinal);
            Assert.DoesNotContain(TestData.Psid, line, StringComparison.Ordinal);
            Assert.DoesNotContain(TestData.PageId, line, StringComparison.Ordinal);
            Assert.DoesNotContain("image.jpg", line, StringComparison.Ordinal);
        }
    }
}
