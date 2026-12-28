// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Security;
using Nx.Satellites.Media;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerOutboundAttachmentTests : IDisposable
{
    private const long MiB = 1024L * 1024;
    private const string StoredKey = "organization/chat/obj-secret-key";
    private const string StoredName = "Bảng giá thật.jpg";

    private static readonly byte[] s_png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static readonly byte[] s_pdf = "%PDF-1.7\n%%EOF"u8.ToArray();

    private readonly OrganizationId _organizationId = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IMediaBlobStore _blobs = Substitute.For<IMediaBlobStore>();
    private readonly FakeGraphHandler _handler = new();
    private readonly ListLogger _log = new();
    private readonly HttpClient _http;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly Nx.Connector.Messenger.Configuration.MessengerConnectorOptions _options = TestData.Options();
    private readonly ChaChaPageTokenProtector _protector = TestData.Protector();
    private readonly MessengerOutboundSender _sender;

    public MessengerOutboundAttachmentTests()
    {
        _http = TestData.Http(_handler);
        MessengerGraphClient graph = new(_http, "v21.0", _log);
        _sender = new MessengerOutboundSender(_jobs, _accounts, graph, _options, _time, _log, TestData.MediaGate, _protector, _media, _blobs);
        TestData.SeedToken(_accounts, _protector, _organizationId, _account);
        _ = _accounts.GetChannelAccountAsync(_organizationId, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organizationId, _account));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
        _protector.Dispose();
    }

    [Fact]
    public async Task Png_SendsMultipartWithFileTypeImageAndForcedExtension()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);
        _handler.EnqueueSuccess("m_png");

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        Assert.Equal("/v21.0/123/messages", request.RequestUri!.AbsolutePath);
        Assert.Equal(string.Empty, request.RequestUri.Query);
        Assert.Contains("{\"attachment\":{\"type\":\"image\",\"payload\":{\"is_reusable\":false}},\"metadata\":\"nx:" + job.Id.ToString("D") + "\"}", request.Body, StringComparison.Ordinal);
        Assert.Contains("name=filedata; filename=B_ng_gi__th_t.png", request.Body, StringComparison.Ordinal);
        Assert.Contains("Content-Type: image/png", request.Body, StringComparison.Ordinal);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organizationId, job.Id, "m_png", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Pdf_SendsMultipartWithFileTypeFile()
    {
        OutboundJobRecord job = this.Queue(s_pdf, "application/pdf", 1024);
        _handler.EnqueueSuccess("m_pdf");

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        Assert.Contains("\"type\":\"file\"", request.Body, StringComparison.Ordinal);
        Assert.Contains("filename=B_ng_gi__th_t.pdf", request.Body, StringComparison.Ordinal);
        Assert.Contains("Content-Type: application/pdf", request.Body, StringComparison.Ordinal);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organizationId, job.Id, "m_pdf", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PngDeclaredButPdfBytes_FailsContentMismatchAndCallsNoGraph()
    {
        OutboundJobRecord job = this.Queue(s_pdf, "image/png", 1024);

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "attachment_content_mismatch", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().MarkOutboundSendStartedAsync(default, default, default);
    }

    [Fact]
    public async Task OctetStreamBytes_FailsContentMismatch()
    {
        OutboundJobRecord job = this.Queue("<html>not an image</html>"u8.ToArray(), "image/png", 1024);

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "attachment_content_mismatch", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OverCap_FailsAttachmentTooLargeBeforeFetchingBytes()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/png", (20 * MiB) + 1);

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "attachment_too_large", null, Arg.Any<CancellationToken>());
        _ = _blobs.DidNotReceiveWithAnyArgs().GetAsync(default!, default, default);
    }

    [Fact]
    public async Task WebpDeclared_FailsKindNotSupported()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/webp", 1024);

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "attachment_kind_not_supported", null, Arg.Any<CancellationToken>());
        _ = _blobs.DidNotReceiveWithAnyArgs().GetAsync(default!, default, default);
    }

    [Fact]
    public async Task CaptionWithAttachment_FailsCaptionNotSupported()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024, body: "kèm chú thích");

        // A whole message that still holds both stays refused; the server splits such a caption before it reaches the sender.
        _ = _jobs.GetOutboundDispatchAsync(_organizationId, job.Id, Arg.Any<CancellationToken>())
            .Returns(TestData.Dispatch(job, "kèm chú thích", TestData.Psid, Guid.CreateVersion7()) with { Part = OutboundPart.Whole });

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "attachment_caption_not_supported", null, Arg.Any<CancellationToken>());
        _ = _blobs.DidNotReceiveWithAnyArgs().GetAsync(default!, default, default);
    }

    [Fact]
    public async Task NoBlobStore_FailsMediaNotConfigured()
    {
        MessengerGraphClient graph = new(_http, "v21.0", _log);
        MessengerOutboundSender sender = new(_jobs, _accounts, graph, _options, _time, _log, TestData.MediaGate, _protector, _media, null);
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);

        await sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "media_not_configured", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AttachmentRowMissing_FailsAttachmentNotFound()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);
        _ = _media.GetOutboundAttachmentAsync(_organizationId, job.Id, Arg.Any<CancellationToken>()).Returns((OutboundAttachment?)null);

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "attachment_not_found", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BlobStoreFault_RetriesAndNeverStartsSend()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);
        _ = _blobs.GetAsync(StoredKey, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns<byte[]>(_ => throw new MediaStorageException("bucket down"));

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.DidNotReceiveWithAnyArgs().MarkOutboundSendStartedAsync(default, default, default);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "media_unavailable", _time.GetUtcNow() + TimeSpan.FromSeconds(30), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GraphTimeout_IsSendOutcomeUnknownAndNotRetried()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.Enqueue(async (_, ct) =>
        {
            started.SetResult();
            await never.Task.WaitAsync(ct).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        Task run = _sender.ProcessAccountAsync(_organizationId, _account, default);
        await started.Task.ConfigureAwait(true);
        _time.Advance(_options.CallTimeout);
        Assert.False(run.IsCompleted, "An attachment upload gets twice the text deadline.");
        _time.Advance(_options.CallTimeout);
        await run.ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AuthExpired_MarksAccountNeedsRelogin()
    {
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);
        _handler.EnqueueError(HttpStatusCode.BadRequest, 190);

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "auth_expired", null, Arg.Any<CancellationToken>());
        _ = _accounts.Received(1).TryExpireChannelAccountAsync(_organizationId, _account, null, "auth_expired", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LogsContainNoTokenFileNamePsidOrBody()
    {
        _ = this.Queue(s_png, "image/png", 1024);
        _handler.EnqueueError(HttpStatusCode.BadRequest, 100);
        _ = this.Queue(s_pdf, "image/png", 1024);

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.NotEmpty(_log.Lines);
        foreach (string line in _log.Lines)
        {
            Assert.DoesNotContain(TestData.Token, line, StringComparison.Ordinal);
            Assert.DoesNotContain("Bảng", line, StringComparison.Ordinal);
            Assert.DoesNotContain("B_ng", line, StringComparison.Ordinal);
            Assert.DoesNotContain(TestData.Psid, line, StringComparison.Ordinal);
            Assert.DoesNotContain(StoredKey, line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task File_IsNotReadBeforeTheGateHasRoom_AndHoldsItUntilGraphHasIt()
    {
        using SemaphoreSlim gate = new(0, 1);
        MessengerOutboundSender sender = this.SenderWith(gate);
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);
        TaskCompletionSource uploading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.Enqueue(async (_, ct) =>
        {
            uploading.SetResult();
            await answer.Task.WaitAsync(ct).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message_id\":\"m_gate\"}") };
        });

        Task run = sender.ProcessAccountAsync(_organizationId, _account, default);

        Assert.False(run.IsCompleted);
        _ = _blobs.DidNotReceiveWithAnyArgs().GetAsync(default!, default, default);

        _ = gate.Release();
        await uploading.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.Equal(0, gate.CurrentCount);

        answer.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.Equal(1, gate.CurrentCount);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organizationId, job.Id, "m_gate", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FailedRead_LeavesTheGate()
    {
        using SemaphoreSlim gate = new(1, 1);
        _ = this.Queue(s_png, "image/png", 1024);
        _ = _blobs.GetAsync(StoredKey, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns<byte[]>(_ => throw new MediaStorageException("bucket down"));

        await this.SenderWith(gate).ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Equal(1, gate.CurrentCount);
    }

    [Fact]
    public async Task StopWhileWaitingAtTheGate_ReleasesTheJobUnsent()
    {
        using SemaphoreSlim gate = new(0, 1);
        OutboundJobRecord job = this.Queue(s_png, "image/png", 1024);
        using CancellationTokenSource stop = new();
        Task run = this.SenderWith(gate).ProcessAccountAsync(_organizationId, _account, stop.Token);
        Assert.False(run.IsCompleted);

        await stop.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30))).ConfigureAwait(true);
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(_organizationId, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(job.Id)), Arg.Any<CancellationToken>());
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Text_DoesNotWaitAtTheGate()
    {
        using SemaphoreSlim gate = new(0, 1);
        OutboundJobRecord job = TestData.Job(_organizationId, _account, 1);
        _ = _jobs.ClaimOutboundJobsAsync(_organizationId, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organizationId, job.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(job, "xin chào", TestData.Psid, null));
        _handler.EnqueueSuccess("m_text");

        await this.SenderWith(gate).ProcessAccountAsync(_organizationId, _account, default).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organizationId, job.Id, "m_text", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private MessengerOutboundSender SenderWith(SemaphoreSlim gate)
        => new(_jobs, _accounts, new MessengerGraphClient(_http, "v21.0", _log), _options, _time, _log, gate, _protector, _media, _blobs);

    private OutboundJobRecord Queue(byte[] bytes, string declaredContentType, long sizeBytes, string body = "")
    {
        OutboundJobRecord job = TestData.Job(_organizationId, _account, 1);
        Guid attachmentId = Guid.CreateVersion7();
        _ = _jobs.ClaimOutboundJobsAsync(_organizationId, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organizationId, job.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(job, body, TestData.Psid, attachmentId));
        _ = _media.GetOutboundAttachmentAsync(_organizationId, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment(StoredKey, StoredName, declaredContentType, sizeBytes));
        _ = _blobs.GetAsync(StoredKey, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(bytes);
        return job;
    }
}
