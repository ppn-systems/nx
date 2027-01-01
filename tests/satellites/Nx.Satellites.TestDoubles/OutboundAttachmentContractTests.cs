// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Xunit;

namespace Nx.Satellites.TestDoubles;

/// <summary>The files every outbound adapter refuses alike, driven through the real <see cref="OutboundDeliveryLoop"/>.</summary>
public abstract class OutboundAttachmentContractTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private IOutboundAdapterHarness? _harness;

    /// <summary>Declared type, stored bytes (<see langword="null"/>: the read fails), recorded size, code, whether it is tried again.</summary>
    public static TheoryData<string, byte[]?, long, string, bool> RefusedFiles => new()
    {
        { "image/bmp", MediaBytes.Png, 64, "attachment_kind_not_supported", false },
        { "image/png", MediaBytes.Png, (25L * 1024 * 1024) + 1, "attachment_too_large", false },
        { "image/png", null, 64, "media_unavailable", true },
        { "image/png", MediaBytes.Jpeg, 64, "attachment_content_mismatch", false },
    };

    [Theory]
    [MemberData(nameof(RefusedFiles))]
    public async Task RefusedFile_IsRecordedOnce_AndNeverReachesTheProvider(string declaredType, byte[]? bytes, long sizeBytes, string code, bool retried)
    {
        RecordingOutboundJobStore store = new();
        FakeTimeProvider time = new(s_now);
        FakeBlobStore blobs = new();
        if (bytes is not null)
        {
            blobs.Objects["organization/omni-media/obj"] = (bytes, declaredType);
        }

        _harness = this.CreateHarness(store, time, new OutboundAttachment("organization/omni-media/obj", "a.png", declaredType, sizeBytes), blobs);
        await _harness.SeedActiveAccountAndJobAsync().ConfigureAwait(true);
        OutboundDeliveryLoop loop = new(store, _harness.Sender, new OutboundJobLedger(store, time, NullLogger.Instance), NullLogger.Instance);

        await loop.ProcessAccountAsync(store.Organization, store.AccountId, default).ConfigureAwait(true);

        FailedJob failed = Assert.Single(store.Failed);
        Assert.Equal(code, failed.Reason);
        Assert.Equal(retried, failed.RetryAt is not null);
        Assert.Empty(store.Completed);
        Assert.Equal(0, _harness.ProviderCallCount);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(disposing: true);
        GC.SuppressFinalize(this);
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
