// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Tests.Graph;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Security;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Outbound;

/// <summary>A throttled Page waits and sends later: the sender and the shared loop over a small stateful queue.</summary>
public sealed class MessengerThrottleTests : IDisposable
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly FakeGraphHandler _handler = new();
    private readonly HttpClient _http;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly ChaChaPageTokenProtector _protector = TestData.Protector();
    private readonly ListLogger _logger = new();
    private readonly List<Queued> _queue = [];
    private readonly MessengerOutboundDelivery _sender;

    public MessengerThrottleTests()
    {
        _http = TestData.Http(_handler);
        MessengerGraphClient graph = new(_http, "v21.0", _logger);
        _sender = new MessengerOutboundDelivery(_jobs, _accounts, graph, TestData.Options(), _time, _logger, TestData.MediaGate, _protector);
        TestData.SeedToken(_accounts, _protector, _organization, _account);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        this.ArrangeQueue();
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
        _protector.Dispose();
    }

    [Fact]
    public async Task ThrottleInTheMiddleOfABatch_StopsTheRest_ThenSendsInOrder()
    {
        Queued one = this.Write("one");
        Queued two = this.Write("two");
        Queued three = this.Write("three");
        _handler.EnqueueSuccess("m_1");
        this.Throttle("{\"1\":[{\"type\":\"messenger\",\"estimated_time_to_regain_access\":5}]}");

        await this.PassAsync().ConfigureAwait(true);

        Assert.Equal(2, _handler.Requests.Count);
        Assert.Equal((State.Sent, 1), (one.State, one.Attempts));
        Assert.Equal((State.Pending, 0), (two.State, two.Attempts));
        Assert.Equal((State.Pending, 0), (three.State, three.Attempts));
        Assert.Equal(_time.GetUtcNow().AddMinutes(5), two.DueAt);

        _time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        await this.PassAsync().ConfigureAwait(true);
        Assert.Equal(2, _handler.Requests.Count);

        _time.Advance(TimeSpan.FromSeconds(1));
        _handler.EnqueueSuccess("m_2");
        _handler.EnqueueSuccess("m_3");
        await this.PassAsync().ConfigureAwait(true);

        // Separate conversations go by due time, as the claim query orders them: the deferred one is due last.
        Assert.Equal(["two", "three", "two"], _handler.Requests.Skip(1).Select(static r => Text(r.Body)));
        Assert.Equal((State.Sent, 1), (two.State, two.Attempts));
        Assert.Equal((State.Sent, 1), (three.State, three.Attempts));
        Assert.Contains(_logger.Lines, static l => l.Contains("states 5 minutes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ManyThrottles_DoNotFailTheReply()
    {
        Queued reply = this.Write("hi");
        for (int i = 0; i < 8; i++)
        {
            this.Throttle(header: null);
            await this.PassAsync().ConfigureAwait(true);
            _time.Advance(OutboundDeliveryPolicy.MaxThrottlePause);
        }

        _handler.EnqueueSuccess();
        await this.PassAsync().ConfigureAwait(true);

        Assert.Equal((State.Sent, 1), (reply.State, reply.Attempts));
        Assert.Equal(9, _handler.Requests.Count);
    }

    [Fact]
    public async Task OneThrottle_FailsEveryWaitingReplyPastTheLimit_AndKeepsTheYoungerOne()
    {
        DateTimeOffset old = _time.GetUtcNow().AddHours(-30);
        Queued[] stale = [this.Write("one", old), this.Write("two", old), this.Write("three", old)];
        Queued young = this.Write("young");
        this.Throttle(header: null);

        await this.PassAsync().ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
        Assert.All(stale, static q => Assert.Equal((State.Failed, "rate_limited"), (q.State, q.Error)));
        Assert.Equal((State.Pending, 0), (young.State, young.Attempts));
    }

    [Fact]
    public async Task MoreOldRepliesThanOneClaim_FailInLaterPassesWithoutACall()
    {
        DateTimeOffset old = _time.GetUtcNow().AddHours(-30);
        Queued[] stale = [.. Enumerable.Range(0, OutboundDeliveryPolicy.ClaimLimit + 5).Select(i => this.Write("old " + i, old))];
        this.Throttle(header: null);

        await this.PassAsync().ConfigureAwait(true);
        Assert.Equal(5, stale.Count(static q => q.State == State.Pending));

        _time.Advance(TimeSpan.FromSeconds(30));
        await this.PassAsync().ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
        Assert.All(stale, static q => Assert.Equal(State.Failed, q.State));
    }

    [Fact]
    public async Task ReplyThatAgedPastTheLimitDuringThePause_IsNotSent()
    {
        Queued reply = this.Write("aging", _time.GetUtcNow() - OutboundDeliveryPolicy.ThrottleLimit + TimeSpan.FromMinutes(1));
        this.Throttle(header: null);
        await this.PassAsync().ConfigureAwait(true);
        Assert.Equal(State.Pending, reply.State);

        _time.Advance(TimeSpan.FromMinutes(1));
        await this.PassAsync().ConfigureAwait(true);

        _ = Assert.Single(_handler.Requests);
        Assert.Equal((State.Failed, "rate_limited"), (reply.State, reply.Error));
    }

    [Fact]
    public async Task OldReplyOfAnAccountThatWasNeverRefused_IsStillSent()
    {
        Queued reply = this.Write("old", _time.GetUtcNow().AddHours(-30));
        _handler.EnqueueSuccess();

        await this.PassAsync().ConfigureAwait(true);

        Assert.Equal(State.Sent, reply.State);
    }

    [Theory]
    [InlineData(400, 10, 2018278, 30)]
    [InlineData(400, 190, 0, 30)]
    [InlineData(500, 0, 0, 120)]
    [InlineData(400, 9999, 0, 30)]
    [InlineData(400, 0, 0, 120)]
    public async Task OnlyADefiniteAnswer_StartsTheRefusalCountAgain(int status, int code, int subcode, int nextPause)
    {
        _ = this.Write("first");
        this.Throttle(header: null);
        await this.PassAsync().ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));

        _handler.EnqueueError((HttpStatusCode)status, code, subcode);
        await this.PassAsync().ConfigureAwait(true);
        Queued later = this.Write("later");
        this.Throttle(header: null);
        await this.PassAsync().ConfigureAwait(true);

        Assert.Equal(_time.GetUtcNow().AddSeconds(nextPause), later.DueAt);
    }

    [Theory]
    [InlineData(20, "Pending")]
    [InlineData(15, "Failed")]
    [InlineData(10, "Failed")]
    public async Task ThrottledReply_FailsWhenTheWaitEndsADayAfterItWasWritten(int minutesLeft, string expected)
    {
        Queued reply = this.Write("late", _time.GetUtcNow() - OutboundDeliveryPolicy.ThrottleLimit + TimeSpan.FromMinutes(minutesLeft));
        this.Throttle("{\"1\":[{\"estimated_time_to_regain_access\":15}]}");

        await this.PassAsync().ConfigureAwait(true);

        Assert.Equal(expected, reply.State.ToString());
        Assert.Equal("rate_limited", reply.Error);
    }

    [Theory]
    [InlineData(null, 30)]
    [InlineData("", 30)]
    [InlineData("not json", 30)]
    [InlineData("[1,2]", 30)]
    [InlineData("{\"1\":5}", 30)]
    [InlineData("{\"1\":null}", 30)]
    [InlineData("{\"1\":[null]}", 30)]
    [InlineData("{\"1\":[{\"estimated_time_to_regain_access\":\"19\"}]}", 30)]
    [InlineData("{\"1\":[{\"estimated_time_to_regain_access\":-19}]}", 30)]
    [InlineData("{\"1\":[{\"estimated_time_to_regain_access\":0}]}", 30)]
    [InlineData("{\"1\":[{\"estimated_time_to_regain_access\":19}]}", 1140)]
    [InlineData("{\"1\":[{\"estimated_time_to_regain_access\":2}],\"2\":[{\"estimated_time_to_regain_access\":7}]}", 420)]
    [InlineData("{\"1\":[{\"estimated_time_to_regain_access\":1e300}]}", 3600)]
    public async Task UsageHeader_SetsThePauseOnlyWhenItIsSane(string? header, int seconds)
    {
        Queued reply = this.Write("hi");
        this.Throttle(header);

        await this.PassAsync().ConfigureAwait(true);

        Assert.Equal(_time.GetUtcNow().AddSeconds(seconds), reply.DueAt);
    }

    [Fact]
    public async Task WithoutAHeader_ThePauseGrows_AndASentReplyStartsItAgain()
    {
        Queued first = this.Write("one");
        List<double> pauses = [];
        for (int i = 0; i < 3; i++)
        {
            this.Throttle(header: null);
            await this.PassAsync().ConfigureAwait(true);
            pauses.Add((first.DueAt - _time.GetUtcNow()).TotalSeconds);
            _time.Advance(first.DueAt - _time.GetUtcNow());
        }

        _handler.EnqueueSuccess();
        await this.PassAsync().ConfigureAwait(true);
        Queued second = this.Write("two");
        this.Throttle(header: null);
        await this.PassAsync().ConfigureAwait(true);
        pauses.Add((second.DueAt - _time.GetUtcNow()).TotalSeconds);

        Assert.Equal([30, 120, 600, 30], pauses);
    }

    private static string Text(string body)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(body);
        return document.RootElement.GetProperty("message").GetProperty("text").GetString()!;
    }

    private Task PassAsync() => _sender.ProcessAccountAsync(_organization, _account, default);

    private void Throttle(string? header)
        => _handler.Enqueue((_, _) =>
        {
            HttpResponseMessage response = new(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("{\"error\":{\"code\":80006}}", Encoding.UTF8, "application/json"),
            };
            if (header is not null)
            {
                _ = response.Headers.TryAddWithoutValidation("X-Business-Use-Case-Usage", header);
            }

            return Task.FromResult(response);
        });

    private Queued Write(string body, DateTimeOffset? writtenAt = null)
    {
        OutboundJobRecord job = TestData.Job(_organization, _account) with { MessageId = Guid.CreateVersion7(writtenAt ?? _time.GetUtcNow()) };
        Queued queued = new(job) { DueAt = _time.GetUtcNow() };
        _queue.Add(queued);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(job, body));
        return queued;
    }

    // Claim, settle, defer and release as the store does them, for jobs of separate conversations.
    private void ArrangeQueue()
    {
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            List<OutboundJobRecord> claimed = [];
            foreach (Queued queued in _queue.Where(q => q.State == State.Pending && q.DueAt <= _time.GetUtcNow())
                .OrderBy(static q => q.DueAt).Take(OutboundDeliveryPolicy.ClaimLimit).ToArray())
            {
                queued.State = State.Sending;
                queued.Attempts++;
                claimed.Add(queued.Job with { Attempts = queued.Attempts });
            }

            return claimed;
        });
        _ = _jobs.MarkOutboundSendStartedAsync(_organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _jobs.CompleteOutboundJobAsync(_organization, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                this.Find(call.ArgAt<Guid>(1)).State = State.Sent;
                return Task.CompletedTask;
            });
        _ = _jobs.DeferOutboundJobAsync(_organization, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Queued queued = this.Find(call.ArgAt<Guid>(1));
                (queued.State, queued.Error, queued.DueAt) = (State.Pending, call.ArgAt<string>(2), call.ArgAt<DateTimeOffset>(3));
                queued.Attempts--;
                return Task.CompletedTask;
            });
        _ = _jobs.FailOutboundJobAsync(_organization, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Queued queued = this.Find(call.ArgAt<Guid>(1));
                (queued.State, queued.Error) = (call.ArgAt<DateTimeOffset?>(3) is null ? State.Failed : State.Pending, call.ArgAt<string>(2));
                return Task.CompletedTask;
            });
        _ = _jobs.FailOutboundJobsAsync(_organization, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                foreach (Guid id in call.ArgAt<IReadOnlyCollection<Guid>>(1))
                {
                    (this.Find(id).State, this.Find(id).Error) = (State.Failed, call.ArgAt<string>(2));
                }

                return Task.CompletedTask;
            });
        _ = _jobs.ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                foreach (Guid id in call.ArgAt<IReadOnlyCollection<Guid>>(1))
                {
                    Queued queued = this.Find(id);
                    queued.State = State.Pending;
                    queued.Attempts--;
                }

                return Task.CompletedTask;
            });
    }

    private Queued Find(Guid id) => _queue.Single(q => q.Job.Id == id);

    private enum State
    {
        Pending,
        Sending,
        Sent,
        Failed,
    }

    private sealed class Queued(OutboundJobRecord job)
    {
        public OutboundJobRecord Job { get; } = job;

        public State State { get; set; }

        public int Attempts { get; set; }

        public DateTimeOffset DueAt { get; set; }

        public string Error { get; set; } = string.Empty;
    }
}
