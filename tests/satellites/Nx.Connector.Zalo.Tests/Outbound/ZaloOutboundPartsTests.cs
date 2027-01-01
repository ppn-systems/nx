// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Outbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Outbound;

/// <summary>A caption Zalo cannot carry with a PDF is two jobs; an image caption stays one native call.</summary>
public sealed class ZaloOutboundPartsTests : ZaloOutboundFixture
{
    private const string Caption = "bảng giá tháng 12";
    private const string StoredKey = "organization/omni-media/part";

    public ZaloOutboundPartsTests()
    {
        _ = _api.SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-file-1", "cli-file-1"));
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-text-1", "cli-text-1"));
    }

    [Fact]
    public async Task PdfAttachmentPart_SendsFileWithoutCaption()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Attachment, "application/pdf", "gia.pdf");

        await this.Sender(MediaBytes.Pdf, "application/pdf").ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendImageAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), "gia.pdf", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-file-1", "cli-file-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TextPart_UsesSendTextAndSkipsTheAttachment()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Text, "application/pdf", "gia.pdf");

        await this.Sender(MediaBytes.Pdf, "application/pdf").ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Caption, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
        _ = _media.DidNotReceiveWithAnyArgs().GetOutboundAttachmentAsync(default, default, default);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-text-1", "cli-text-1", Arg.Any<CancellationToken>());
    }

    private ZaloOutboundDelivery Sender(byte[] bytes, string declaredType)
    {
        FakeBlobStore blobs = new();
        blobs.Objects[StoredKey] = (bytes, declaredType);
        return this.CreateSender(blobs: blobs);
    }

    private OutboundJobRecord Queue(OutboundPart part, string declaredType, string storedName)
    {
        OutboundJobRecord job = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
        };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(_account, job.MessageId, "thread-9", Caption, Guid.CreateVersion7(), null, part));
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment(StoredKey, storedName, declaredType, 1024));
        return job;
    }
}
