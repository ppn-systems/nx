// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Tests.Graph;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Media;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Outbound;

/// <summary>A caption Messenger cannot carry with a file is two jobs: each part is its own provider call under its own job id.</summary>
public sealed class MessengerOutboundPartsTests : MessengerOutboundFixture
{
    private const string StoredKey = "organization/chat/obj-part-key";
    private const string Caption = "bảng giá tháng 12";

    private static readonly byte[] s_png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IMediaBlobStore _blobs = Substitute.For<IMediaBlobStore>();
    private readonly ListLogger _log = new();
    private readonly MessengerOutboundDelivery _sender;

    public MessengerOutboundPartsTests()
    {
        MessengerGraphClient graph = new(_http, "v21.0", _log);
        _sender = new MessengerOutboundDelivery(_jobs, _accounts, graph, TestData.Options(), _time, _log, TestData.MediaGate, _protector, _media, _blobs);
    }

    [Fact]
    public async Task AttachmentPart_SendsOnlyTheFile_IgnoresBody()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Attachment, s_png, "image/png");
        _handler.EnqueueSuccess("m_file");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        Assert.Contains("\"type\":\"image\"", request.Body, StringComparison.Ordinal);
        Assert.Contains("\"metadata\":\"nx:" + job.Id.ToString("D") + "\"", request.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"text\"", request.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(Caption, request.Body, StringComparison.Ordinal);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "m_file", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TextPart_SendsOnlyText_NeverReadsTheBlob()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Text, s_png, "image/png");
        _handler.EnqueueSuccess("m_text");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        using JsonDocument doc = JsonDocument.Parse(request.Body);
        Assert.Equal(Caption, doc.RootElement.GetProperty("message").GetProperty("text").GetString());
        Assert.False(doc.RootElement.GetProperty("message").TryGetProperty("attachment", out _));
        Assert.Contains("\"metadata\":\"nx:" + job.Id.ToString("D") + "\"", request.Body, StringComparison.Ordinal);
        _ = _media.DidNotReceiveWithAnyArgs().GetOutboundAttachmentAsync(default, default, default);
        _ = _blobs.DidNotReceiveWithAnyArgs().GetAsync(default!, default, default);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "m_text", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TextPartTooLong_FailsTextTooLong()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Text, s_png, "image/png", new string('a', ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).MaxTextChars!.Value + 1));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "text_too_long", null, Arg.Any<CancellationToken>());
    }

    private OutboundJobRecord Queue(OutboundPart part, byte[] bytes, string declaredContentType, string body = Caption)
    {
        OutboundJobRecord job = TestData.Job(_organization, _account, 1);
        Guid attachmentId = Guid.CreateVersion7();
        OutboundDispatch dispatch = new(job.ChannelAccountId, job.MessageId, TestData.Psid, body, attachmentId, null, part);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(dispatch);
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment(StoredKey, "gia.png", declaredContentType, 1024));
        _ = _blobs.GetAsync(StoredKey, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(bytes);
        return job;
    }
}
