// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

/// <summary>On-demand "load older" of a Zalo group: kill switch, capability, per-account rules, one provider call, newest-first ingestion.</summary>
public sealed class ZaloHistoryCommandHandlerTests
{
    private const string Thread = "group-77";
    private const string Pivot = "msg-100";
    private const long PivotMs = 1_800_000_000_000;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly ZaloMarkerAccountThrottle _throttle = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();
    private readonly List<string> _enqueuedKeys = [];

    public ZaloHistoryCommandHandlerTests()
    {
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _events.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _enqueuedKeys.Add((string)call.Args()[2]);
                return Task.FromResult(true);
            });
    }

    private static ZaloHistoryMessage Entry(string id, long timestampMs, string thread = Thread, bool group = true)
        => new(id, "cli-" + id, thread, group, "sender-1", "Sender Name", "secret message text", "webchat", timestampMs, false);

    [Fact]
    public async Task Disabled_FinishesDisabled_WithZeroProviderCalls()
    {
        ZaloHistoryCommandHandler handler = this.Handler(enabled: false);

        await handler.RunAsync(this.Command(), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Failed, state);
        Assert.Contains("\"disabled\"", json, StringComparison.Ordinal);
        _ = await _api.DidNotReceiveWithAnyArgs().GetOlderGroupMessagesAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task DirectKind_IsRefused_WithZeroProviderCalls()
    {
        await this.Handler().RunAsync(this.Command(kind: ChannelConversationKind.Direct), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Failed, state);
        Assert.Contains("not_supported", json, StringComparison.Ordinal);
        _ = await _api.DidNotReceiveWithAnyArgs().GetOlderGroupMessagesAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task GroupBatch_IsIngestedNewestFirst_AndOnlyStrictlyOlderEntriesOfTheSameThread()
    {
        this.Provider(
            Entry("m-1", PivotMs - 5_000),
            Entry("m-3", PivotMs - 1_000),
            Entry("other-thread", PivotMs - 500, thread: "group-other"),
            Entry("at-pivot", PivotMs),
            Entry("newer", PivotMs + 1_000),
            Entry("direct", PivotMs - 700, group: false),
            Entry("m-2", PivotMs - 3_000));

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        Assert.Equal(["msg:m-3", "msg:m-2", "msg:m-1"], _enqueuedKeys);
        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Succeeded, state);
        Assert.Contains("\"loaded\"", json, StringComparison.Ordinal);
        _ = await _api.Received(1).GetOlderGroupMessagesAsync(Arg.Any<ZaloSession>(), Thread, Pivot, 50, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoEligibleEntry_FinishesExhausted()
    {
        this.Provider(Entry("newer", PivotMs + 1), Entry("other", PivotMs - 1, thread: "group-other"));

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Succeeded, state);
        Assert.Contains("\"exhausted\"", json, StringComparison.Ordinal);
        Assert.Empty(_enqueuedKeys);
    }

    [Fact]
    public async Task AllDuplicates_FinishesExhausted()
    {
        this.Provider(Entry("m-1", PivotMs - 1_000), Entry("m-2", PivotMs - 2_000));
        _ = _events.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        (_, string json) = this.Written();
        Assert.Contains("\"exhausted\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Http429_RegistersBlock_FinishesThrottled_AndNextCallIsRefusedWithoutProviderCall()
    {
        _ = _api.GetOlderGroupMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("busy", null, System.Net.HttpStatusCode.TooManyRequests));
        ZaloHistoryCommandHandler handler = this.Handler();

        await handler.RunAsync(this.Command(), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Succeeded, state);
        Assert.Contains("\"throttled\"", json, StringComparison.Ordinal);
        Assert.True(_throttle.IsBlocked(_account, _time.GetUtcNow(), out _));

        _time.Advance(ZaloHistoryCommandHandler.MinCallSpacing + TimeSpan.FromSeconds(1));
        _api.ClearReceivedCalls();
        await handler.RunAsync(this.Command(), CancellationToken.None);

        (_, string second) = this.Written();
        Assert.Contains("\"throttled\"", second, StringComparison.Ordinal);
        _ = await _api.DidNotReceiveWithAnyArgs().GetOlderGroupMessagesAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task SecondCallInsideTenSeconds_IsThrottled()
    {
        this.Provider(Entry("m-1", PivotMs - 1_000));
        ZaloHistoryCommandHandler handler = this.Handler();

        await handler.RunAsync(this.Command(), CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(5));
        _api.ClearReceivedCalls();
        await handler.RunAsync(this.Command(), CancellationToken.None);

        (_, string json) = this.Written();
        Assert.Contains("\"throttled\"", json, StringComparison.Ordinal);
        _ = await _api.DidNotReceiveWithAnyArgs().GetOlderGroupMessagesAsync(default!, default!, default!, default, default);

        _time.Advance(TimeSpan.FromSeconds(6));
        await handler.RunAsync(this.Command(), CancellationToken.None);
        _ = await _api.Received(1).GetOlderGroupMessagesAsync(Arg.Any<ZaloSession>(), Thread, Pivot, 50, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OtherProviderFailure_FinishesFailed_NotRetried()
    {
        _ = _api.GetOlderGroupMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("boom"));

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Failed, state);
        Assert.Contains("provider_error", json, StringComparison.Ordinal);
        string line = Assert.Single(_logger.Messages, m => m.Contains("failed at the provider (HttpRequestException)", StringComparison.Ordinal));
        Assert.DoesNotContain("boom", line, StringComparison.Ordinal);
        _ = await _api.Received(1).GetOlderGroupMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Assert.False(_throttle.IsBlocked(_account, _time.GetUtcNow(), out _));
    }

    [Fact]
    public async Task NoSession_FinishesFailedAccountNotActive()
    {
        _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Failed, state);
        Assert.Contains("account_not_active", json, StringComparison.Ordinal);
        _ = await _api.DidNotReceiveWithAnyArgs().GetOlderGroupMessagesAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task ExpiredCommand_NeverCallsTheProvider()
    {
        await this.Handler().RunAsync(this.Command(expiresAt: _time.GetUtcNow().AddSeconds(-1)), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Expired, state);
        Assert.Contains("\"expired\"", json, StringComparison.Ordinal);
        _ = await _api.DidNotReceiveWithAnyArgs().GetOlderGroupMessagesAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task InvalidRequest_FinishesFailed_WithZeroProviderCalls()
    {
        await this.Handler().RunAsync(this.CommandWithJson("{\"threadId\":\"\",\"kind\":1,\"beforeMsgId\":\"x\",\"beforeTsMs\":5}"), CancellationToken.None);

        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Failed, state);
        Assert.Contains("invalid_request", json, StringComparison.Ordinal);
        _ = await _api.DidNotReceiveWithAnyArgs().GetOlderGroupMessagesAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task Request_NeverLogsOrStoresMessageText()
    {
        this.Provider(Entry("m-1", PivotMs - 1_000), Entry("m-2", PivotMs - 2_000));

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        (_, string json) = this.Written();
        Assert.DoesNotContain("secret message text", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Sender Name", json, StringComparison.Ordinal);
        Assert.DoesNotContain(Thread, json, StringComparison.Ordinal);
        string logged = string.Join('\n', _logger.Messages);
        Assert.Contains("loaded", logged, StringComparison.Ordinal);
        Assert.DoesNotContain("secret message text", logged, StringComparison.Ordinal);
        Assert.DoesNotContain("Sender Name", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(Thread, logged, StringComparison.Ordinal);
        Assert.DoesNotContain("sender-1", logged, StringComparison.Ordinal);
    }

    private ZaloHistoryCommandHandler Handler(bool enabled = true)
        => new(_commands, _api, _sessions, new ZaloInboundMapper(_events, NullLogger.Instance, TestData.Recalls()), _throttle, enabled, TimeSpan.FromSeconds(30), _time, _logger);

    private void Provider(params ZaloHistoryMessage[] entries)
        => _ = _api.GetOlderGroupMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(entries));

    private (ConnectorCommandState State, string Json) Written()
    {
        NSubstitute.Core.ICall[] calls = [.. _commands.ReceivedCalls().Where(static c => c.GetMethodInfo().Name == nameof(IConnectorCommandStore.UpdateConnectorCommandAsync))];
        object?[] args = calls[^1].GetArguments();
        return ((ConnectorCommandState)args[2]!, (string)args[3]!);
    }

    private ConnectorCommandRecord Command(ChannelConversationKind kind = ChannelConversationKind.Group, DateTimeOffset? expiresAt = null)
        => this.CommandWithJson(
            JsonSerializer.Serialize(new { threadId = Thread, kind = (byte)kind, beforeMsgId = Pivot, beforeTsMs = PivotMs }),
            expiresAt);

    private ConnectorCommandRecord CommandWithJson(string json, DateTimeOffset? expiresAt = null)
        => new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = _account,
            Kind = ConnectorCommandKind.LoadOlderHistory,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            ResultJson = json,
            ExpiresAt = expiresAt ?? _time.GetUtcNow().AddSeconds(45),
        };

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages => _messages;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            _messages.Add(formatter(state, exception));
        }
    }
}
