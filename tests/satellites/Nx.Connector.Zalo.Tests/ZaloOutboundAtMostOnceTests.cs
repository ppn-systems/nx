// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

/// <summary>After the send fence a job reaches Zalo at most once, unless Zalo itself refused it.</summary>
public sealed class ZaloOutboundAtMostOnceTests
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
    private readonly IMediaBlobStore _blobs = Substitute.For<IMediaBlobStore>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly ZaloOutboundSender _sender;

    // The queue of one job: it is claimable again only while its last outcome scheduled a retry.
    private OutboundJobRecord? _queued;
    private int _providerCalls;
    private bool _recordingFails;

    public ZaloOutboundAtMostOnceTests()
    {
        _sender = new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, _blobs);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => _queued is null ? [] : new[] { _queued });
        _ = _jobs.FailOutboundJobAsync(default, default, default!, default, default)
            .ReturnsForAnyArgs(call =>
            {
                _queued = call.ArgAt<DateTimeOffset?>(3) is null ? null : _queued! with { Attempts = _queued.Attempts + 1 };
                return Task.CompletedTask;
            });
        _ = _jobs.CompleteOutboundJobAsync(default, default, default!, default!, default)
            .ReturnsForAnyArgs(_ =>
            {
                if (_recordingFails)
                {
                    return Task.FromException(new IOException("database down"));
                }

                _queued = null;
                return Task.CompletedTask;
            });
    }

    [Theory]
    [InlineData("message", "http")]
    [InlineData("message", "timeout")]
    [InlineData("message", "io")]
    [InlineData("message", "zalo-no-code")]
    [InlineData("message", "zalo-unreadable")]
    [InlineData("reaction", "http")]
    [InlineData("reaction", "timeout")]
    [InlineData("reaction", "io")]
    [InlineData("reaction", "zalo-no-code")]
    [InlineData("reaction", "zalo-unreadable")]
    public async Task UnprovenFailure_CallsZaloOnce_AlsoAfterASecondPass(string path, string fault)
    {
        OutboundJobRecord job = this.QueueJob(path);
        this.ProviderThrows(Fault(fault));

        await this.DeliverTwiceAsync().ConfigureAwait(true);

        Assert.Equal(1, _providerCalls);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("message")]
    [InlineData("reaction")]
    public async Task ErrorCodeFromZalo_IsARefusal_AndIsRetried(string path)
    {
        OutboundJobRecord job = this.QueueJob(path);
        this.ProviderThrows(new ZaloApiException("refused", 112));

        await this.DeliverTwiceAsync().ConfigureAwait(true);

        Assert.Equal(2, _providerCalls);
        _ = _jobs.Received(2).FailOutboundJobAsync(_organization, job.Id, "zalo_api_error", Arg.Is<DateTimeOffset?>(at => at != null), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("http")]
    [InlineData("timeout")]
    [InlineData("io")]
    public async Task FailedAttachmentRead_IsRetried_AndSentOnce(string fault)
    {
        OutboundJobRecord job = this.QueueJob("message");
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "xin chào", Guid.CreateVersion7()));
        _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment("k", "a.png", "image/png", MediaBytes.Png.Length));
        int reads = 0;
        _ = _blobs.GetAsync("k", Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++reads == 1 ? Task.FromException<byte[]>(Fault(fault)) : Task.FromResult(MediaBytes.Png));
        _ = _api.SendImageAsync(default!, default!, default, default!, default!, default, default)
            .ReturnsForAnyArgs(_ =>
            {
                _providerCalls++;
                return Task.FromResult(new ZaloSendResult("zalo-img-1", "cli-img-1"));
            });

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        // Nothing reached Zalo, so the send fence was never taken and a crash here could not be mistaken for a send.
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "transport_error", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().MarkOutboundSendStartedAsync(default, default, default);

        _time.Advance(TimeSpan.FromSeconds(30));
        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal(1, _providerCalls);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-img-1", "cli-img-1", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("message")]
    [InlineData("reaction")]
    public async Task FailureWhileRecordingASentJob_IsNotRetried(string path)
    {
        OutboundJobRecord job = this.QueueJob(path);
        _ = _api.SendTextAsync(default!, default!, default, default!, default)
            .ReturnsForAnyArgs(_ =>
            {
                _providerCalls++;
                return Task.FromResult(new ZaloSendResult("m", "c"));
            });
        _ = _api.AddReactionAsync(default!, default!, default, default!, default!, default, default)
            .ReturnsForAnyArgs(_ =>
            {
                _providerCalls++;
                return Task.CompletedTask;
            });
        _recordingFails = true;
        _ = _actions.CompleteActionJobAsync(default, default, default).ReturnsForAnyArgs(_ => Task.FromException(new IOException("database down")));

        await this.DeliverTwiceAsync().ConfigureAwait(true);

        Assert.Equal(1, _providerCalls);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    private static Exception Fault(string kind) => kind switch
    {
        "http" => new HttpRequestException("down"),
        "timeout" => new TimeoutException("slow"),
        "io" => new IOException("reset"),
        "zalo-no-code" => new ZaloApiException("HTTP 502 Bad Gateway"),
        "zalo-unreadable" => new ZaloApiException("upload file failed", -1),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private async Task DeliverTwiceAsync()
    {
        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(1));
        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
    }

    private void ProviderThrows(Exception fault)
    {
        _ = _api.SendTextAsync(default!, default!, default, default!, default)
            .ReturnsForAnyArgs(_ =>
            {
                _providerCalls++;
                return Task.FromException<ZaloSendResult>(fault);
            });
        _ = _api.AddReactionAsync(default!, default!, default, default!, default!, default, default)
            .ReturnsForAnyArgs(_ =>
            {
                _providerCalls++;
                return Task.FromException(fault);
            });
    }

    private OutboundJobRecord QueueJob(string path)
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
            Kind = path == "reaction" ? OutboundJobKind.React : OutboundJobKind.Send,
        };
        _queued = job;
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "xin chào", null));
        _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new ActionDispatch(job.Id, job.MessageId, "thread-9", "m-1", "cli-1", Reaction.Like));
        return job;
    }
}
