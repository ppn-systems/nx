// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Xunit;

namespace Nx.Satellites.TestDoubles;

/// <summary>Which files every outbound adapter refuses and which it sends, driven through the real <see cref="OutboundDeliveryLoop"/>.</summary>
public abstract class OutboundAttachmentContractTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private IOutboundAdapterHarness? _harness;
    private FakeBlobStore? _blobs;

    /// <summary>Declared type, stored bytes (<see langword="null"/>: the read fails), recorded size, code, whether it is tried again.</summary>
    public static TheoryData<string, byte[]?, long, string, bool> RefusedFiles => new()
    {
        { "image/bmp", MediaBytes.Png, 64, "attachment_kind_not_supported", false },
        { "image/png", MediaBytes.Png, (25L * 1024 * 1024) + 1, "attachment_too_large", false },
        { "image/png", null, 64, "media_unavailable", true },
        { "image/png", MediaBytes.Pdf, 64, "attachment_content_mismatch", false },
        { "application/pdf", MediaBytes.Png, 64, "attachment_content_mismatch", false },
        { "image/png", MediaBytes.Mp4, 64, "attachment_content_mismatch", false },
        { "image/png", MediaBytes.Html, 64, "attachment_content_mismatch", false },
        { "image/jpg", MediaBytes.Jpeg, 64, "attachment_kind_not_supported", false },
    };

    [Theory]
    [MemberData(nameof(RefusedFiles))]
    public async Task RefusedFile_IsRecordedOnce_AndNeverReachesTheProvider(string declaredType, byte[]? bytes, long sizeBytes, string code, bool retried)
    {
        RecordingOutboundJobStore store = await this.DeliverAsync(declaredType, bytes, sizeBytes).ConfigureAwait(true);

        FailedJob failed = Assert.Single(store.Failed);
        Assert.Equal(code, failed.Reason);
        Assert.Equal(retried, failed.RetryAt is not null);
        Assert.Empty(store.Completed);
        Assert.Equal(0, _harness!.ProviderCallCount);
    }

    [Fact]
    public async Task PngSavedAsJpg_IsSentAsThePngItIs()
    {
        RecordingOutboundJobStore store = await this.DeliverAsync("image/jpeg", MediaBytes.Png, 64).ConfigureAwait(true);

        _ = Assert.Single(store.Completed);
        Assert.Empty(store.Failed);
        Assert.Contains("a.png", this.SentFile(_harness!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WebPSavedAsJpg_IsSentOnlyWhereThePlatformTakesWebP()
    {
        RecordingOutboundJobStore store = await this.DeliverAsync("image/jpeg", MediaBytes.WebP, 64).ConfigureAwait(true);

        if (this.TakesWebP)
        {
            _ = Assert.Single(store.Completed);
            Assert.Contains("a.webp", this.SentFile(_harness!), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("attachment_content_mismatch", Assert.Single(store.Failed).Reason);
            Assert.Equal(0, _harness!.ProviderCallCount);
        }
    }

    [Fact]
    public async Task TheRead_IsBoundedByThePlatformsRow_NotByASettingOfTheConnector()
    {
        _ = await this.DeliverAsync("image/png", MediaBytes.Png, 64).ConfigureAwait(true);

        ChannelAttachmentRule rule = ChannelCapabilitiesTable.For(_harness!.Sender.Kind).FindAttachment("image/png")!;
        Assert.Equal(rule.MaxBytes, _blobs!.ReadLimit);
    }

    /// <summary>Whether the platform sends WebP images.</summary>
    protected abstract bool TakesWebP { get; }

    /// <summary>What the provider was handed for the one file it got: it holds the file name.</summary>
    protected abstract string SentFile(IOutboundAdapterHarness harness);

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private async Task<RecordingOutboundJobStore> DeliverAsync(string declaredType, byte[]? bytes, long sizeBytes)
    {
        RecordingOutboundJobStore store = new();
        FakeTimeProvider time = new(s_now);
        FakeBlobStore blobs = new();
        _blobs = blobs;
        if (bytes is not null)
        {
            blobs.Objects["organization/omni-media/obj"] = (bytes, declaredType);
        }

        _harness = this.CreateHarness(store, time, new OutboundAttachment("organization/omni-media/obj", "a.jpg", declaredType, sizeBytes), blobs);
        await _harness.SeedActiveAccountAndJobAsync().ConfigureAwait(false);
        _harness.ProviderSucceeds("provider-msg-1");
        OutboundDeliveryLoop loop = new(store, _harness.Sender, new OutboundJobLedger(store, time, NullLogger.Instance), NullLogger.Instance);

        await loop.ProcessAccountAsync(store.Organization, store.AccountId, default).ConfigureAwait(false);
        return store;
    }

    /// <summary>
    /// Creates a harness whose seeded job sends <paramref name="attachment"/> alone, read from <paramref name="blobs"/>.
    /// </summary>
    protected abstract IOutboundAdapterHarness CreateHarness(IOutboundJobStore jobs, TimeProvider time, OutboundAttachment attachment, IMediaBlobStore blobs);

    /// <summary>Disposes the harness of the test.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _harness?.Dispose();
        }
    }
}
