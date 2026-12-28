// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloOutboundSenderTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMessageActionStore _actions = Substitute.For<IMessageActionStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly ZaloOutboundSender _sender;

    public ZaloOutboundSenderTests()
    {
        _sender = new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    [Fact]
    public async Task Success_CompletesJobWithProviderId()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: null);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), "xin chào", Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-msg-1", "cli-1", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 120)]
    [InlineData(3, 600)]
    public async Task ZaloFailure_SchedulesRetry(int attempts, int seconds)
    {
        OutboundJobRecord job = this.QueueJob(attempts, attachment: null);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("boom", 5));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        DateTimeOffset expected = _time.GetUtcNow().AddSeconds(seconds);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "zalo_api_error", expected, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TransportFailure_FailsAsOutcomeUnknown_AndDoesNotStrandTheBatch()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: null);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new System.Net.Http.HttpRequestException("down"));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ZaloFailure_AfterFourAttempts_FailsPermanently()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 4, attachment: null);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("boom", 5));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "zalo_api_error", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImageJob_SendsTheBytesFromTheBucket_WithBodyAsCaption()
    {
        FakeBlobStore blobs = new();
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, blobs);
        byte[] bytes = MediaBytes.Png;
        blobs.Objects["organization/omni-media/obj"] = (bytes, "image/png");
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: Guid.CreateVersion7());
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment("organization/omni-media/obj", "a.png", "image/png", bytes.Length));
        _ = _api.SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-img-1", "cli-img-1"));

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendImageAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Arg.Is<byte[]>(b => System.Linq.Enumerable.SequenceEqual(b, bytes)), "a.png", "xin chào", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-img-1", "cli-img-1", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("video/mp4")]
    [InlineData("audio/ogg")]
    [InlineData("application/zip")]
    public async Task VideoAndAudioJobs_FailAttachmentKindNotSupported(string contentType)
    {
        FakeBlobStore blobs = new();
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, blobs);
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: Guid.CreateVersion7());
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment("organization/omni-media/obj", "a.bin", contentType, 10));

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "attachment_kind_not_supported", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
    }

    private (ZaloOutboundSender Sender, OutboundJobRecord Job) QueueAttachmentJob(byte[] bytes, string storedName, string declaredType, string body = "", long? sizeBytes = null)
    {
        FakeBlobStore blobs = new();
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, blobs);
        blobs.Objects["organization/omni-media/obj"] = (bytes, declaredType);
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: Guid.CreateVersion7(), body);
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment("organization/omni-media/obj", storedName, declaredType, sizeBytes ?? bytes.Length));
        _ = _api.SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-file-1", "cli-file-1"));
        return (sender, job);
    }

    [Fact]
    public async Task PdfJob_IsSentThroughSendImageWithPdfExtension()
    {
        (ZaloOutboundSender sender, OutboundJobRecord job) = this.QueueAttachmentJob(MediaBytes.Pdf, "Báo giá.PNG", "application/pdf");

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendImageAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), "Báo giá.pdf", null, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-file-1", "cli-file-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImageJob_WithNonImageStoredName_IsSentWithImageExtension()
    {
        (ZaloOutboundSender sender, _) = this.QueueAttachmentJob(MediaBytes.Png, "a.dat", "image/png");

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendImageAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), "a.png", Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PdfJob_WithCaption_FailsAttachmentCaptionNotSupportedAndNeverCallsProvider()
    {
        (ZaloOutboundSender sender, OutboundJobRecord job) = this.QueueAttachmentJob(MediaBytes.Pdf, "a.pdf", "application/pdf", body: "xin chào");

        // A whole message that still holds a PDF and a caption stays refused; the server splits such a caption before it reaches the sender.
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "xin chào", Guid.CreateVersion7(), null, OutboundPart.Whole));

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "attachment_caption_not_supported", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task PdfJob_BytesAreHtml_FailsAttachmentContentMismatchAndNeverCallsProvider()
    {
        (ZaloOutboundSender sender, OutboundJobRecord job) = this.QueueAttachmentJob(MediaBytes.Html, "a.pdf", "application/pdf");

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "attachment_content_mismatch", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
    }

    [Fact]
    public async Task ImageJob_BytesArePdf_FailsAttachmentContentMismatch()
    {
        (ZaloOutboundSender sender, OutboundJobRecord job) = this.QueueAttachmentJob(MediaBytes.Pdf, "a.png", "image/png");

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "attachment_content_mismatch", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
    }

    [Fact]
    public async Task PdfJob_Over25MiB_FailsAttachmentTooLarge()
    {
        (ZaloOutboundSender sender, OutboundJobRecord job) = this.QueueAttachmentJob(MediaBytes.Pdf, "a.pdf", "application/pdf", sizeBytes: 26214401);

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "attachment_too_large", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
    }

    [Theory]
    [InlineData("", "application/pdf", "file.pdf")]
    [InlineData(".png", "application/pdf", "file.pdf")]
    [InlineData("a.png", "application/pdf", "a.pdf")]
    [InlineData("a.dat", "image/png", "a.png")]
    [InlineData("a", "image/jpeg", "a.jpg")]
    [InlineData("x.tar.gz", "image/webp", "x.tar.webp")]
    [InlineData("../../etc/passwd", "image/gif", "passwd.gif")]
    [InlineData("C:\\dir\\sub\\photo.JPG", "image/jpeg", "photo.jpg")]
    public void ProviderFileName_ForcesTheExtensionFromTheSniffedType(string stored, string sniffed, string expected)
        => Assert.Equal(expected, ZaloOutboundSender.ProviderFileName(stored, sniffed));

    [Fact]
    public void ProviderFileName_CapsAThreeHundredCharStemAtOneHundred()
        => Assert.Equal(new string('a', 100) + ".pdf", ZaloOutboundSender.ProviderFileName(new string('a', 300) + ".png", "application/pdf"));

    [Fact]
    public async Task ImageJob_WithoutConfiguredBucket_FailsWithoutCallingZalo()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: Guid.CreateVersion7());
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment("k", "a.png", "image/png", 10));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "media_not_configured", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
    }

    [Fact]
    public async Task ImageJob_BucketReadFailure_IsRetried()
    {
        FakeBlobStore blobs = new();
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, blobs);
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: Guid.CreateVersion7());
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment("missing-key", "a.png", "image/png", 10));

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "transport_error", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AccountNotActive_FailsWithoutCallingZalo()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: null);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account, ChannelAccountState.NeedsRelogin));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "account_not_active", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task JobOfAccountA_WhenANeedsRelogin_IsNeverSentWithAccountBsSession()
    {
        Guid accountB = this.AddAccountB(ChannelAccountState.Active, withSession: true);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account, ChannelAccountState.NeedsRelogin));
        OutboundJobRecord jobA = this.QueueJob(attempts: 1, attachment: null);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, accountB, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        await _sender.ProcessAccountAsync(_organization, accountB, default).ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, jobA.Id, "account_not_active", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JobOfAccountA_WhenAHasNoSessionHere_IsNotSentWithAccountBsSession()
    {
        Guid accountB = this.AddAccountB(ChannelAccountState.Active, withSession: true);
        _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);
        OutboundJobRecord jobA = this.QueueJob(attempts: 1, attachment: null);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, accountB, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, jobA.Id, "account_not_active", null, Arg.Any<CancellationToken>());
        _ = _sessions.DidNotReceive().GetSession(accountB);
    }

    [Fact]
    public async Task JobOfAccountA_IsSentWithAccountAsSession()
    {
        Guid accountB = this.AddAccountB(ChannelAccountState.Active, withSession: true);
        ZaloSession sessionA = TestData.Session(TestData.Material("uid-1"));
        _ = _sessions.GetSession(_account).Returns(sessionA);
        _ = this.QueueJob(attempts: 1, attachment: null);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, accountB, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendTextAsync(Arg.Is<ZaloSession>(session => ReferenceEquals(session, sessionA)), "thread-9", Arg.Any<ZaloThreadType>(), "xin chào", Arg.Any<CancellationToken>());
        _ = _sessions.DidNotReceive().GetSession(accountB);
    }

    [Fact]
    public async Task FailPending_FailsEveryClaimedJob_WithoutTouchingZalo()
    {
        OutboundJobRecord first = this.QueueJob(attempts: 1, attachment: null);
        OutboundJobRecord second = first with { Id = Guid.CreateVersion7() };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, second]);
        _sessions.ClearReceivedCalls();

        await _sender.FailPendingAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(first.Id) && ids.Contains(second.Id)),
            "account_not_active",
            Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
        _ = _sessions.DidNotReceiveWithAnyArgs().GetSession(default);
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default, default!, default!, default, default);
    }

    [Fact]
    public async Task FailPending_WithNoClaimedJobs_MakesNoFailCall()
    {
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _sender.FailPendingAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobsAsync(default, default!, default!, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
    }

    private Guid AddAccountB(ChannelAccountState state, bool withSession)
    {
        Guid accountB = Guid.CreateVersion7();
        _ = _accounts.GetChannelAccountAsync(_organization, accountB, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, accountB, state, "uid-2"));
        if (withSession)
        {
            _ = _sessions.GetSession(accountB).Returns(TestData.Session(TestData.Material("uid-2")));
        }

        return accountB;
    }

    [Fact]
    public async Task RetryableFailure_ReleasesTheLaterJobsOfThatConversationOnly()
    {
        OutboundJobRecord first = this.QueueJob(attempts: 1, attachment: null, body: "một");
        OutboundJobRecord later = this.QueueJob(attempts: 1, attachment: null, body: "hai") with { ConversationId = first.ConversationId };
        OutboundJobRecord other = this.QueueJob(attempts: 1, attachment: null, body: "ba");
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, later, other]);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), "một", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("boom", 5));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.DidNotReceive().SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), "hai", Arg.Any<CancellationToken>());
        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), "ba", Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(
            _organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(later.Id)), Arg.Any<CancellationToken>());
    }

    private OutboundJobRecord QueueJob(int attempts, Guid? attachment, string body = "xin chào")
    {
        OutboundJobRecord job = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = attempts,
        };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>())
            .Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", body, attachment));
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-msg-1", "cli-1"));
        return job;
    }
}
