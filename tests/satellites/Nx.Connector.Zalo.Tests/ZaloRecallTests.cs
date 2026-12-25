// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

#pragma warning disable CA1001 // Test doubles whose semaphores end with the test.

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloRecallTests : IAsyncLifetime
{
    private const string Body = "{\"globalMsgId\":6021123456789,\"cliMsgId\":1700000000001,\"deleteMsg\":0,\"srcId\":1,\"destId\":2}";

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly ScriptedStateStore _states = new();
    private readonly TimerCountingTime _time = new();
    private readonly CapturingLogger _logger = new();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly ZaloRecallMarker _marker;
    private readonly ZaloInboundMapper _mapper;

    public ZaloRecallTests()
    {
        _marker = new ZaloRecallMarker(_states, _time, _logger);
        _mapper = new ZaloInboundMapper(_events, _logger, _marker);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _marker.DisposeAsync().ConfigureAwait(false);

    [Theory]
    [InlineData("{\"globalMsgId\":6021123456789,\"deleteMsg\":0}", "6021123456789")]
    [InlineData("{\"globalMsgId\":\"6021123456789\",\"deleteMsg\":\"1\"}", "6021123456789")]
    [InlineData("{\"globalMsgId\":18446744073709551615}", "18446744073709551615")]
    [InlineData("{\"deleteMsg\":0}", null)]
    [InlineData("{\"globalMsgId\":0}", null)]
    [InlineData("{\"globalMsgId\":\"000\"}", null)]
    [InlineData("{\"globalMsgId\":\"\"}", null)]
    [InlineData("{\"globalMsgId\":-5}", null)]
    [InlineData("{\"globalMsgId\":1.5}", null)]
    [InlineData("{\"globalMsgId\":\"12a\"}", null)]
    [InlineData("{\"globalMsgId\":\"123456789012345678901\"}", null)]
    [InlineData("{\"globalMsgId\":{\"v\":1}}", null)]
    [InlineData("[1]", null)]
    [InlineData("not json", null)]
    public void UndoType_IsARecall_WithTheUsableIdOnly(string json, string? expected)
    {
        object[] contents = json == "not json"
            ? [json]
            : [Element(json), JsonNode.Parse(json)!, json];

        foreach (object content in contents)
        {
            ZaloClassifiedContent result = ZaloContentClassifier.Classify(Undo(content));

            Assert.Equal(ZaloContentKind.Recall, result.Kind);
            Assert.Equal(expected, result.RecalledMsgId);
            Assert.Null(result.Text);
            Assert.Empty(result.Attachments);
        }
    }

    [Fact]
    public void UndoType_WithoutContent_IsARecallWithoutId()
    {
        ZaloClassifiedContent result = ZaloContentClassifier.Classify(Undo(null));

        Assert.Equal(ZaloContentKind.Recall, result.Kind);
        Assert.Null(result.RecalledMsgId);
    }

    [Theory]
    [InlineData("webchat")]
    [InlineData("chat.other")]
    public void RecallContent_OfAnotherType_IsARecallToo(string msgType)
    {
        foreach (object content in new object[] { Element(Body), JsonNode.Parse(Body)! })
        {
            ZaloClassifiedContent result = ZaloContentClassifier.Classify(Event(msgType, content));

            Assert.Equal(ZaloContentKind.Recall, result.Kind);
            Assert.Equal("6021123456789", result.RecalledMsgId);
        }
    }

    [Theory]
    [InlineData("{\"deleteMsg\":0}")]
    [InlineData("{\"globalMsgId\":5}")]
    public void OneNameAlone_OfAnotherType_StaysUnsupported(string json)
        => Assert.Equal(ZaloContentKind.Unsupported, ZaloContentClassifier.Classify(Event("chat.other", Element(json))).Kind);

    [Fact]
    public void TypedText_ThatLooksLikeARecall_StaysText()
    {
        ZaloClassifiedContent live = ZaloContentClassifier.Classify(Event("webchat", Body));
        ZaloClassifiedContent history = ZaloContentClassifier.Classify(Event("webchat", new ZaloHistoryContent(Body)));

        Assert.Equal((ZaloContentKind.Text, Body), (live.Kind, live.Text));
        Assert.Equal((ZaloContentKind.Text, Body), (history.Kind, history.Text));
    }

    [Theory]
    [InlineData("chat.undo", Body, "6021123456789")]
    [InlineData("chat.other", Body, "6021123456789")]
    public void HistoryEntry_WithTheId_IsARecall(string msgType, string raw, string expected)
    {
        ZaloClassifiedContent result = ZaloContentClassifier.Classify(Event(msgType, new ZaloHistoryContent(raw)));

        Assert.Equal(ZaloContentKind.Recall, result.Kind);
        Assert.Equal(expected, result.RecalledMsgId);
    }

    [Theory]
    [InlineData("chat.undo", "")]
    [InlineData("chat.undo", "{\"deleteMsg\":0}")]
    [InlineData("chat.delete", Body)]
    public void HistoryEntry_WithoutTheId_OrARemoval_StaysSkipped(string msgType, string raw)
        => Assert.Equal(ZaloContentKind.SkippedHistory, ZaloContentClassifier.Classify(Event(msgType, new ZaloHistoryContent(raw))).Kind);

    [Theory]
    [InlineData(false, ZaloThreadType.User)]
    [InlineData(true, ZaloThreadType.User)]
    [InlineData(false, ZaloThreadType.Group)]
    [InlineData(true, ZaloThreadType.Group)]
    public async Task Recall_OfTheCustomerOrTheAccount_MarksTheNamedMessage_AndStoresNothing(bool isSelf, ZaloThreadType type)
    {
        _states.Script(RecallByProviderIdResult.Marked);

        InboundOutcome outcome = await this.HandleAsync(Undo(Element(Body), type) with { IsSelf = isSelf }).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.SkippedHistory, outcome);
        Assert.Equal((_organization, _account, "thread-1", "6021123456789"), Assert.Single(_states.Calls));
        Assert.Empty(_events.ReceivedCalls());
        Assert.Equal(0, _time.Timers);
    }

    [Fact]
    public async Task RecallAlreadyRecorded_IsNotTriedAgain()
    {
        // The echo of an agent's recall from Nx, and a replay after a reconnect.
        _states.Script(RecallByProviderIdResult.AlreadyRecalled);

        _ = await this.HandleAsync(Undo(Element(Body)) with { IsSelf = true }).ConfigureAwait(true);

        _ = Assert.Single(_states.Calls);
        Assert.Equal(0, _time.Timers);
        Assert.Empty(_logger.Lines);
    }

    [Fact]
    public async Task RecallFromHistory_MarksTheMessage()
    {
        _states.Script(RecallByProviderIdResult.Marked);
        ZaloHistoryMessage entry = new("m-9", "c-9", "thread-1", false, "peer-1", "Peer", Body, "chat.undo", 1700000000000, false);

        InboundOutcome outcome = await this.HandleAsync(ZaloInboundMapper.FromHistory(entry)).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.SkippedHistory, outcome);
        Assert.Equal("6021123456789", Assert.Single(_states.Calls).MessageId);
        Assert.Empty(_events.ReceivedCalls());
    }

    [Fact]
    public async Task Removal_StoresAndMarksNothing()
    {
        InboundOutcome outcome = await this.HandleAsync(Event("chat.delete", Element(Body))).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.SkippedHistory, outcome);
        Assert.Empty(_states.Calls);
        Assert.Empty(_events.ReceivedCalls());
        Assert.Null(ZaloInboundMapper.ToPayload(Event("chat.delete", Element(Body))));
        Assert.Null(ZaloInboundMapper.ToPayload(Undo(Element(Body))));
    }

    [Theory]
    [InlineData("{}", "thread-1")]
    [InlineData(Body, "")]
    public async Task RecallWithoutUsableId_IsDropped_WithOneLine(string json, string threadId)
    {
        _ = await this.HandleAsync(Undo(Element(json)) with { ThreadId = threadId }).ConfigureAwait(true);

        Assert.Empty(_states.Calls);
        Assert.Empty(_events.ReceivedCalls());
        this.AssertDropped("no_id");
    }

    [Fact]
    public async Task OriginalNotThereYet_IsMarkedAtTheSecondTry()
    {
        _states.Script(RecallByProviderIdResult.NotFound, RecallByProviderIdResult.Marked);
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);
        await _states.WaitForCallAsync().ConfigureAwait(true);
        await _time.WaitForTimerAsync().ConfigureAwait(true);

        _time.Advance(TimeSpan.FromSeconds(4.9));
        _ = Assert.Single(_states.Calls);
        _time.Advance(TimeSpan.FromSeconds(0.1));
        await _states.WaitForCallAsync().ConfigureAwait(true);
        await _marker.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(2, _states.Calls.Count);
        Assert.Equal(1, _time.Timers);
        Assert.Empty(_logger.Lines);
    }

    [Fact]
    public async Task NeverFound_IsTriedAfter5s30sAnd2Minutes_ThenDroppedWithOneLine()
    {
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);
        await _states.WaitForCallAsync().ConfigureAwait(true);
        foreach (TimeSpan delay in new[] { TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2) })
        {
            await _time.WaitForTimerAsync().ConfigureAwait(true);
            int before = _states.Calls.Count;
            _time.Advance(delay - TimeSpan.FromSeconds(0.1));
            Assert.Equal(before, _states.Calls.Count);
            _time.Advance(TimeSpan.FromSeconds(0.1));
            await _states.WaitForCallAsync().ConfigureAwait(true);
        }

        using CancellationTokenSource timeout = new(s_wait);
        while (_logger.Lines.Count == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token).ConfigureAwait(true);
        }

        Assert.Equal(4, _states.Calls.Count);
        Assert.Equal(3, _time.Timers);
        this.AssertDropped("not_found");
    }

    [Fact]
    public async Task FailedWrite_IsTriedAgain()
    {
        _states.FailNext();
        _states.Script(RecallByProviderIdResult.Marked);
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);
        await _states.WaitForCallAsync().ConfigureAwait(true);

        _time.Advance(TimeSpan.FromSeconds(5));
        await _states.WaitForCallAsync().ConfigureAwait(true);

        Assert.Equal(2, _states.Calls.Count);
    }

    [Fact]
    public async Task Shutdown_EndsTheWait()
    {
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);

        await _marker.DisposeAsync().AsTask().WaitAsync(s_wait).ConfigureAwait(true);
        Assert.Equal(1, _time.EndedTimers);
        _time.Advance(TimeSpan.FromHours(1));
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);

        Assert.Equal(2, _states.Calls.Count);
        Assert.Equal(1, _time.Timers);
        Assert.Empty(_logger.Lines);
    }

    [Fact]
    public async Task MessageBehindAWaitingRecall_IsHandledAtOnce()
    {
        _ = _events.TryEnqueueInboundEventAsync(_organization, _account, "msg:m-2", Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);

        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);
        InboundOutcome outcome = await this.HandleAsync(TestData.Message("m-2")).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
    }

    [Fact]
    public async Task ReplayOfAWaitingRecall_AddsNoSecondWait()
    {
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);

        Assert.Equal(1, _time.Timers);
    }

    [Fact]
    public async Task WaitingRecalls_AreBounded()
    {
        for (int i = 1; i <= ZaloRecallMarker.MaxWaiting; i++)
        {
            _ = await this.HandleAsync(Undo(Element("{\"globalMsgId\":" + i + "}"))).ConfigureAwait(true);
        }

        Assert.Empty(_logger.Lines);
        _ = await this.HandleAsync(Undo(Element(Body))).ConfigureAwait(true);

        Assert.Equal(ZaloRecallMarker.MaxWaiting, _time.Timers);
        this.AssertDropped("too_many_waiting");
    }

    private void AssertDropped(string outcome)
    {
        string line = Assert.Single(_logger.Lines);
        Assert.Contains(_account.ToString(), line, StringComparison.Ordinal);
        Assert.Contains(outcome, line, StringComparison.Ordinal);
        Assert.DoesNotContain("thread-1", line, StringComparison.Ordinal);
        Assert.DoesNotContain("6021123456789", line, StringComparison.Ordinal);
    }

    private Task<InboundOutcome> HandleAsync(ZaloMessageEvent message)
        => _mapper.HandleAsync(_organization, _account, message, CancellationToken.None);

    private static ZaloMessageEvent Undo(object? content, ZaloThreadType type = ZaloThreadType.User)
        => Event("chat.undo", content, type);

    private static ZaloMessageEvent Event(string msgType, object? content, ZaloThreadType type = ZaloThreadType.User)
        => TestData.Message(type: type) with { MsgType = msgType, Content = content };

    private static JsonElement Element(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed class TimerCountingTime : FakeTimeProvider
    {
        private readonly SemaphoreSlim _created = new(0);
        private int _timers;
        private int _ended;

        public int Timers => Volatile.Read(ref _timers);

        public int EndedTimers => Volatile.Read(ref _ended);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _ = Interlocked.Increment(ref _timers);
            _ = _created.Release();
            return new WatchedTimer(timer, () => Interlocked.Increment(ref _ended));
        }

        public async Task WaitForTimerAsync() => Assert.True(await _created.WaitAsync(s_wait).ConfigureAwait(false));
    }

    private sealed class WatchedTimer(ITimer timer, Action ended) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

        public void Dispose()
        {
            ended();
            timer.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            ended();
            return timer.DisposeAsync();
        }
    }

    // Answers as scripted, and "not found" after that.
    private sealed class ScriptedStateStore : IMessageStateStore
    {
        private readonly Lock _gate = new();
        private readonly List<(OrganizationId Organization, Guid Account, string Thread, string MessageId)> _calls = [];
        private readonly Queue<RecallByProviderIdResult> _script = new();
        private readonly SemaphoreSlim _called = new(0);
        private bool _failNext;

        public IReadOnlyList<(OrganizationId Organization, Guid Account, string Thread, string MessageId)> Calls
        {
            get
            {
                lock (_gate)
                {
                    return [.. _calls];
                }
            }
        }

        public void Script(params RecallByProviderIdResult[] results)
        {
            foreach (RecallByProviderIdResult result in results)
            {
                _script.Enqueue(result);
            }
        }

        public void FailNext() => _failNext = true;

        public async Task WaitForCallAsync() => Assert.True(await _called.WaitAsync(s_wait).ConfigureAwait(false));

        public Task<RecallByProviderIdResult> RecallByProviderIdAsync(OrganizationId organizationId, Guid channelAccountId, string providerThreadId, string providerMessageId, DateTimeOffset at, CancellationToken ct = default)
        {
            lock (_gate)
            {
                _calls.Add((organizationId, channelAccountId, providerThreadId, providerMessageId));
                bool fail = _failNext;
                _failNext = false;
                RecallByProviderIdResult result = !fail && _script.TryDequeue(out RecallByProviderIdResult next) ? next : RecallByProviderIdResult.NotFound;
                _ = _called.Release();
                return fail ? Task.FromException<RecallByProviderIdResult>(new TimeoutException()) : Task.FromResult(result);
            }
        }

        public Task<bool> MarkRecalledByProviderIdAsync(OrganizationId organizationId, Guid channelAccountId, string providerThreadId, string providerMessageId, DateTimeOffset at, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> SetReactionAsync(OrganizationId organizationId, Guid messageId, Reaction reaction, bool byCustomer, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
