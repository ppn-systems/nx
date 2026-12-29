// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Security;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerOutboundSenderTests : IDisposable
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly FakeGraphHandler _handler = new();
    private readonly HttpClient _http;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly Nx.Connector.Messenger.Configuration.MessengerConnectorOptions _options = TestData.Options();
    private readonly ChaChaPageTokenProtector _protector = TestData.Protector();
    private readonly MessengerOutboundSender _sender;

    public MessengerOutboundSenderTests()
    {
        _http = TestData.Http(_handler);
        MessengerGraphClient graph = new(_http, "v21.0", NullLogger.Instance);
        _sender = new MessengerOutboundSender(_jobs, _accounts, graph, _options, _time, NullLogger.Instance, TestData.MediaGate, _protector);
        TestData.SeedToken(_accounts, _protector, _organization, _account);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _accounts.TryExpireChannelAccountAsync(_organization, _account, Arg.Any<DateTimeOffset?>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
        _protector.Dispose();
    }

    [Fact]
    public async Task Success_CompletesJobWithGraphMessageId()
    {
        OutboundJobRecord job = this.Queue(1);
        _handler.EnqueueSuccess("m_1");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        Assert.Equal("/v21.0/123/messages", request.RequestUri!.AbsolutePath);
        using JsonDocument doc = JsonDocument.Parse(request.Body);
        Assert.Equal("RESPONSE", doc.RootElement.GetProperty("messaging_type").GetString());
        Assert.Equal(TestData.Psid, doc.RootElement.GetProperty("recipient").GetProperty("id").GetString());
        Assert.Equal("xin chào", doc.RootElement.GetProperty("message").GetProperty("text").GetString());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "m_1", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoStoredToken_FailsPageTokenMissing_AndDoesNotCallGraph()
    {
        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns((byte[]?)null);
        OutboundJobRecord job = this.Queue(1);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "page_token_missing", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoProtector_FailsPageTokenUnreadable_AndNeverReadsTheStore()
    {
        MessengerGraphClient graph = new(_http, "v21.0", NullLogger.Instance);
        MessengerOutboundSender sender = new(_jobs, _accounts, graph, _options, _time, NullLogger.Instance, TestData.MediaGate);
        _accounts.ClearReceivedCalls();
        OutboundJobRecord job = this.Queue(1);

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _accounts.DidNotReceiveWithAnyArgs().GetSessionMaterialAsync(default, default, default);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "page_token_unreadable", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FenceLost_DoesNotCallGraph()
    {
        OutboundJobRecord job = this.Queue(1);
        _ = _jobs.MarkOutboundSendStartedAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(false);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(2, 17)]
    [InlineData(3, 32)]
    [InlineData(4, 613)]
    [InlineData(4, 80001)]
    [InlineData(4, 80006)]
    public async Task RateLimited_IsDeferredWhateverTheAttempts(int attempts, int code)
    {
        OutboundJobRecord job = this.Queue(attempts);
        _handler.EnqueueError(HttpStatusCode.BadRequest, code);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).DeferOutboundJobAsync(_organization, job.Id, "rate_limited", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task WindowClosed_FailsWithoutRetry()
    {
        OutboundJobRecord job = this.Queue(1);
        _handler.EnqueueError(HttpStatusCode.BadRequest, 10, 2018278);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "window_closed", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AuthExpired_FailsAndSetsNeedsRelogin()
    {
        OutboundJobRecord job = this.Queue(1);
        _handler.EnqueueError(HttpStatusCode.BadRequest, 190);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "auth_expired", null, Arg.Any<CancellationToken>());
        _ = _accounts.Received(1).TryExpireChannelAccountAsync(_organization, _account, null, "auth_expired", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AuthExpired_RestOfBatchIsFailedWithoutGraphCall()
    {
        OutboundJobRecord first = TestData.Job(_organization, _account);
        OutboundJobRecord second = TestData.Job(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, second]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, first.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(first));
        _handler.EnqueueError(HttpStatusCode.BadRequest, 190);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, second.Id, "account_not_active", null, Arg.Any<CancellationToken>());
        _ = _accounts.Received(1).TryExpireChannelAccountAsync(_organization, _account, null, "auth_expired", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TokenReplacedTwiceInOneBatch_ReadsOnce_AndLeavesTheRestForALaterPass()
    {
        OutboundJobRecord[] jobs = [TestData.Job(_organization, _account), TestData.Job(_organization, _account), TestData.Job(_organization, _account)];
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(jobs);
        foreach (OutboundJobRecord job in jobs)
        {
            _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(job));
        }

        _ = _accounts.TryExpireChannelAccountAsync(_organization, _account, Arg.Any<DateTimeOffset?>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        _handler.EnqueueError(HttpStatusCode.BadRequest, 190);
        _handler.EnqueueError(HttpStatusCode.BadRequest, 190);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal(2, _handler.Requests.Count);
        // One read for the batch and one after the first rejected token.
        _ = _accounts.Received(2).GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, jobs[2].Id, "account_not_active", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("{\"error\":{\"message\":\"x\",\"code\":100}}", "zalo_api_error")]
    [InlineData("<html>Bad Request</html>", "graph_error_unknown")]
    public async Task ClientError_IsARefusalOnlyWhenTheErrorCanBeRead(string body, string reason)
    {
        OutboundJobRecord job = this.Queue(1);
        _handler.Enqueue(HttpStatusCode.BadRequest, body);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, reason, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ServerError_IsUnknownOutcomeAndNeverRetried()
    {
        OutboundJobRecord job = this.Queue(1);
        _handler.Enqueue(HttpStatusCode.InternalServerError, "{}");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "graph_error_unknown", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TransportException_AfterFence_IsSendOutcomeUnknown()
    {
        OutboundJobRecord job = this.Queue(1);
        _handler.EnqueueThrow(new HttpRequestException("down"));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeadlineElapsed_IsSendOutcomeUnknown()
    {
        OutboundJobRecord job = this.Queue(1);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.Enqueue(async (_, ct) =>
        {
            started.SetResult();
            await never.Task.WaitAsync(ct).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        Task run = _sender.ProcessAccountAsync(_organization, _account, default);
        await started.Task.ConfigureAwait(true);
        _time.Advance(_options.CallTimeout);
        await run.ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingPageToken_FailsWithoutGraphCall()
    {
        OutboundJobRecord job = this.Queue(1);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, uid: "999"));
        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns((byte[]?)null);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "page_token_missing", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().MarkOutboundSendStartedAsync(default, default, default);
    }

    [Fact]
    public async Task NonFacebookAccount_FailsAccountNotActive()
    {
        OutboundJobRecord job = this.Queue(1);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, kind: ChannelKind.ZaloPersonal));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "account_not_active", null, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    [InlineData(ChannelAccountState.Disabled)]
    [InlineData(ChannelAccountState.Degraded)]
    public async Task InactiveAccount_FailsAccountNotActive(ChannelAccountState state)
    {
        OutboundJobRecord job = this.Queue(1);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, state));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "account_not_active", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingAccount_FailsAccountNotActive()
    {
        OutboundJobRecord job = this.Queue(1);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns((ChannelAccountRecord?)null);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "account_not_active", null, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(OutboundJobKind.React)]
    public async Task NonSendKind_FailsKindNotSupported(OutboundJobKind kind)
    {
        OutboundJobRecord job = this.Queue(1, kind: kind);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "kind_not_supported", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DispatchMissing_FailsDispatchNotFound()
    {
        OutboundJobRecord job = this.Queue(1);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns((OutboundDispatch?)null);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "dispatch_not_found", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AttachmentWithoutBlobStore_FailsMediaNotConfigured()
    {
        OutboundJobRecord job = this.Queue(1, body: string.Empty, attachment: Guid.CreateVersion7());

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "media_not_configured", null, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyBody_FailsEmptyBody(string body)
    {
        OutboundJobRecord job = this.Queue(1, body: body);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "empty_body", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BodyOver2000Chars_FailsTextTooLong()
    {
        OutboundJobRecord job = this.Queue(1, body: new string('a', 2001));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "text_too_long", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BodyOf2000Chars_IsSent()
    {
        _ = this.Queue(1, body: new string('a', 2000));
        _handler.EnqueueSuccess();

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
    }

    [Theory]
    [InlineData("12a")]
    [InlineData("")]
    [InlineData("1/../2")]
    public async Task NonDigitPsid_FailsInvalidRecipient(string psid)
    {
        OutboundJobRecord job = this.Queue(1, psid: psid);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "invalid_recipient", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnfinishedJobs_AreReleasedWhenCancelled()
    {
        OutboundJobRecord first = TestData.Job(_organization, _account);
        OutboundJobRecord second = TestData.Job(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, second]);
        using CancellationTokenSource cts = new();
        _ = _jobs.GetOutboundDispatchAsync(_organization, first.Id, Arg.Any<CancellationToken>()).Returns<OutboundDispatch?>(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _sender.ProcessAccountAsync(_organization, _account, cts.Token)).ConfigureAwait(true);

        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2),
            Arg.Is<CancellationToken>(token => !token.IsCancellationRequested));
    }

    [Fact]
    public async Task FailPending_FailsEveryClaimedJobAndNeverCallsGraph()
    {
        OutboundJobRecord first = TestData.Job(_organization, _account);
        OutboundJobRecord second = TestData.Job(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, second]);

        await _sender.FailPendingAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(first.Id) && ids.Contains(second.Id)),
            "account_not_active",
            Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task FailPending_WithNoClaimedJobs_MakesNoFailCall()
    {
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _sender.FailPendingAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobsAsync(default, default!, default!, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task TwoJobsOfOneAccount_AreSentInClaimOrder()
    {
        OutboundJobRecord first = TestData.Job(_organization, _account);
        OutboundJobRecord second = TestData.Job(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, second]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, first.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(first, "one"));
        _ = _jobs.GetOutboundDispatchAsync(_organization, second.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(second, "two"));
        _handler.EnqueueSuccess("m_1");
        _handler.EnqueueSuccess("m_2");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        IReadOnlyList<RecordedRequest> requests = _handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Contains("\"one\"", requests[0].Body, StringComparison.Ordinal);
        Assert.Contains("\"two\"", requests[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneFaultingJob_DoesNotStrandTheBatch()
    {
        OutboundJobRecord first = TestData.Job(_organization, _account);
        OutboundJobRecord second = TestData.Job(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, second]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, first.Id, Arg.Any<CancellationToken>()).Returns<OutboundDispatch?>(_ => throw new InvalidOperationException("boom"));
        _ = _jobs.GetOutboundDispatchAsync(_organization, second.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(second));
        _handler.EnqueueSuccess("m_2");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, first.Id, "internal_error", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, second.Id, "m_2", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AQuotedReply_NamesTheQuotedMessage()
    {
        OutboundJobRecord job = this.QueueQuoting("m_quoted");
        _handler.EnqueueSuccess("m_1");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal("m_quoted", QuotedIn(Assert.Single(_handler.Requests)));
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "m_1", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AQuoteThatIsGone_SendsNothing()
    {
        OutboundJobRecord job = this.QueueQuoting(null);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, OutboundFailureCodes.QuoteTargetNotFound, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARefusedQuote_SendsTheTextOnceMoreWithoutIt()
    {
        OutboundJobRecord job = this.QueueQuoting("m_old");
        _handler.EnqueueError(HttpStatusCode.BadRequest, 100);
        _handler.EnqueueSuccess("m_2");

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal(["m_old", null], _handler.Requests.Select(QuotedIn));
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "m_2", Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task ARefusalOfTheTextToo_FailsTheJobAfterTwoCalls()
    {
        OutboundJobRecord job = this.QueueQuoting("m_old");
        _handler.EnqueueError(HttpStatusCode.BadRequest, 100);
        _handler.EnqueueError(HttpStatusCode.BadRequest, 100);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal(2, _handler.Requests.Count);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, OutboundFailureCodes.ProviderApiError, null, Arg.Any<CancellationToken>());
    }

    // Meta may have delivered it, or refused it for something the quote has no part in: one call, whatever comes of it.
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, 100, 0)]
    [InlineData(HttpStatusCode.BadRequest, 1, 0)]
    [InlineData(HttpStatusCode.BadRequest, 10, 2018278)]
    [InlineData(HttpStatusCode.BadRequest, 100, 2018001)]
    [InlineData(HttpStatusCode.BadRequest, 4, 0)]
    [InlineData(HttpStatusCode.BadRequest, 3, 0)]
    public async Task AnyOtherFailureOfAQuotedReply_IsNotSentAgain(HttpStatusCode status, int code, int subcode)
    {
        _ = this.QueueQuoting("m_quoted");
        _handler.EnqueueError(status, code, subcode);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
    }

    private OutboundJobRecord QueueQuoting(string? mid)
    {
        OutboundJobRecord job = this.Queue(1, quoted: Guid.CreateVersion7());
        _ = _jobs.GetQuoteDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(mid is null ? null : new QuoteDispatch(TestData.Psid, mid, string.Empty, TestData.Psid, "câu hỏi", 0));
        return job;
    }

    private static string? QuotedIn(RecordedRequest request)
    {
        using JsonDocument doc = JsonDocument.Parse(request.Body);
        return doc.RootElement.TryGetProperty("reply_to", out JsonElement reply) ? reply.GetProperty("mid").GetString() : null;
    }

    private OutboundJobRecord Queue(
        int attempts,
        OutboundJobKind kind = OutboundJobKind.Send,
        string body = "xin chào",
        string psid = TestData.Psid,
        Guid? attachment = null,
        Guid? quoted = null)
    {
        OutboundJobRecord job = TestData.Job(_organization, _account, attempts, kind);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(job, body, psid, attachment, quoted));
        return job;
    }
}
