// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

/// <summary>A caption Zalo cannot carry with a PDF is two jobs; an image caption stays one native call.</summary>
public sealed class ZaloOutboundPartsTests
{
    private const string Caption = "bảng giá tháng 12";
    private const string StoredKey = "organization/omni-media/part";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMessageActionStore _actions = Substitute.For<IMessageActionStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));

    public ZaloOutboundPartsTests()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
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

    [Fact]
    public async Task ImageWithCaptionWhole_StillUsesOneSendImageCall()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Whole, "image/png", "gia.png");

        await this.Sender(MediaBytes.Png, "image/png").ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendImageAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), "gia.png", Caption, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-file-1", "cli-file-1", Arg.Any<CancellationToken>());
    }

    private ZaloOutboundSender Sender(byte[] bytes, string declaredType)
    {
        FakeBlobStore blobs = new();
        blobs.Objects[StoredKey] = (bytes, declaredType);
        return new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, blobs);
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
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", Caption, Guid.CreateVersion7(), null, part));
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment(StoredKey, storedName, declaredType, 1024));
        return job;
    }
}
