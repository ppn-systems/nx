// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Polls of a group: how a message is classified, what leaves the connector, and the read an agent asks for.</summary>
public sealed class ZaloPollTests
{
    private const long PollId = 5_550_001;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IOmniPollStore _polls = Substitute.For<IOmniPollStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly ZaloMarkerAccountThrottle _throttle = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();

    public ZaloPollTests()
        => _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));

    [Theory]
    [InlineData("""{"action":"create","params":{"pollId":5550001,"question":"Ăn gì?"}}""")]
    [InlineData("""{"action":"create","params":"{\"poll_id\":\"5550001\",\"question\":\"Ăn gì?\"}"}""")]
    [InlineData("""{"action":"create","pollId":"5550001","params":{"question":"Ăn gì?"}}""")]
    public void Classify_EveryShapeOfAPoll(string json)
    {
        foreach (object content in new object[] { json, JsonNode.Parse(json)!, new ZaloHistoryContent(json) })
        {
            ZaloClassifiedContent result = Classify(content);

            Assert.Equal(ZaloContentKind.Poll, result.Kind);
            Assert.Equal("Ăn gì?", result.Text);
            Assert.Equal(new InboundEventPoll(PollId, true), result.Poll);
        }
    }

    [Theory]
    [InlineData("""{"action":"create","params":{"pollId":99999999999999999999,"question":"Ăn gì?"}}""")]
    [InlineData("""{"action":"create","params":{"pollId":0,"question":"Ăn gì?"}}""")]
    [InlineData("""{"action":"create","params":{"question":"Ăn gì?"}}""")]
    [InlineData("""{"action":"create","params":{"pollId":1,"question":"  "}}""")]
    [InlineData("not json")]
    public void Classify_WithoutAUsableIdOrQuestion_IsNoPoll(string json)
        => Assert.NotEqual(ZaloContentKind.Poll, Classify(json).Kind);

    [Fact]
    public void Classify_InADirectThread_IsNoPoll()
    {
        ZaloClassifiedContent result = ZaloContentClassifier.Classify(TestData.Message(content: Poll("create")) with { MsgType = "group.poll" });

        Assert.Equal(ZaloContentKind.Unsupported, result.Kind);
    }

    [Fact]
    public void Classify_FromHistory_OnlyTheCreateIsAPoll()
    {
        Assert.Equal(ZaloContentKind.Poll, Classify(new ZaloHistoryContent(Poll("create"))).Kind);
        Assert.Equal(ZaloContentKind.SkippedHistory, Classify(new ZaloHistoryContent(Poll("vote"))).Kind);
    }

    [Fact]
    public void Question_LosesControlCharacters_AndIsCutWithoutSplittingAPair()
    {
        string question = "a\u0000b" + new string('x', ChannelPollSnapshot.MaxQuestionLength - 4) + "😀 tail";
        string json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["action"] = "create",
            ["params"] = new Dictionary<string, object> { ["pollId"] = PollId, ["question"] = question },
        });

        string cut = Classify(json).Text!;

        Assert.StartsWith("a b", cut, StringComparison.Ordinal);
        Assert.Equal(ChannelPollSnapshot.MaxQuestionLength - 1, cut.Length);
        Assert.False(char.IsSurrogate(cut[^1]));
    }

    [Theory]
    [InlineData("vote", false)]
    [InlineData("vote", true)]
    public void Payload_OfAVote_HoldsNeitherTheVotersIdNorName(string action, bool anonymous)
    {
        string json = """{"action":"ACTION","params":{"pollId":5550001,"question":"Ăn gì?","isAnonymous":ANON,"dName":"VOTER-NAME-IN-PARAMS"}}"""
            .Replace("ACTION", action, StringComparison.Ordinal)
            .Replace("ANON", anonymous ? "true" : "false", StringComparison.Ordinal);

        InboundEventPayload payload = ZaloInboundMapper.ToPayload(
            TestData.Message(type: ZaloThreadType.Group, content: json, uidFrom: "VOTER-ID", displayName: "VOTER-NAME") with { MsgType = "group.poll" })!;
        string serialized = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);

        Assert.DoesNotContain("VOTER", serialized, StringComparison.Ordinal);
        Assert.False(payload.IsSelf);
        Assert.Equal(new InboundEventPoll(PollId, false), payload.Poll);
    }

    [Fact]
    public async Task Read_StoresTheAnswer_AndNoLogLineCarriesItsWords()
    {
        this.Answers(Detail());

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        Assert.Equal((ConnectorCommandState.Succeeded, "ok"), this.Written());
        _ = await _polls.Received(1).ApplySnapshotAsync(
            _organization,
            Arg.Any<Guid>(),
            7,
            Arg.Is<ChannelPollSnapshot>(s => s.ProviderPollId == PollId && s.OptionTexts.Count == 2 && s.OptionChosen[1]),
            Arg.Any<CancellationToken>());
        Assert.DoesNotContain(_logger.Messages, static m => m.Contains("OPTION", StringComparison.Ordinal) || m.Contains("5550001", StringComparison.Ordinal));
    }

    public static TheoryData<string> UnusableAnswers => new("empty", "other-poll", "zero-id", "same-id-twice", "throws");

    [Theory]
    [MemberData(nameof(UnusableAnswers))]
    public async Task Read_WithoutAUsableAnswer_Fails_AndStoresNothing(string answer)
    {
        switch (answer)
        {
            case "empty":
                this.Answers(Detail() with { Options = [] });
                break;
            case "other-poll":
                this.Answers(Detail() with { PollId = PollId + 1 });
                break;
            case "zero-id":
                this.Answers(Detail() with { Options = [Option(0, "OPTION-A")] });
                break;
            case "same-id-twice":
                this.Answers(Detail() with { Options = [Option(1, "OPTION-A"), Option(1, "OPTION-B")] });
                break;
            default:
                _ = _api.GetPollDetailAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>())
                    .ThrowsAsync(new InvalidOperationException("OPTION-IN-ERROR"));
                break;
        }

        await this.Handler().RunAsync(this.Command(), CancellationToken.None);

        Assert.Equal((ConnectorCommandState.Failed, "failed"), this.Written());
        _ = await _polls.DidNotReceiveWithAnyArgs().ApplySnapshotAsync(default, default, default, default!, default);
        Assert.DoesNotContain(_logger.Messages, static m => m.Contains("OPTION", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TwoReadsOfOneAccount_BothAnswer_ASpacingApart()
    {
        this.Answers(Detail());
        ZaloPollCommandHandler handler = this.Handler();
        await handler.RunAsync(this.Command(), CancellationToken.None);

        Task second = handler.RunAsync(this.Command(), CancellationToken.None);
        Assert.False(second.IsCompleted);
        _time.Advance(ZaloPollCommandHandler.MinCallSpacing);
        await second.ConfigureAwait(true);

        _ = await _api.Received(2).GetPollDetailAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>());
        Assert.Equal((ConnectorCommandState.Succeeded, "ok"), this.Written());
    }

    [Fact]
    public async Task Http429_StopsTheAccountsOtherReads()
    {
        _ = _api.GetPollDetailAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("busy", null, System.Net.HttpStatusCode.TooManyRequests));
        ZaloPollCommandHandler handler = this.Handler();
        await handler.RunAsync(this.Command(), CancellationToken.None);
        _time.Advance(ZaloPollCommandHandler.MinCallSpacing);
        _api.ClearReceivedCalls();

        await handler.RunAsync(this.Command(), CancellationToken.None);

        Assert.Equal((ConnectorCommandState.Succeeded, "throttled"), this.Written());
        _ = await _api.DidNotReceiveWithAnyArgs().GetPollDetailAsync(default!, default, default);
    }

    [Theory]
    [InlineData(0L, null)]
    [InlineData(-1L, null)]
    [InlineData(1_800_000_000L, 1_800_000_000_000L)]
    [InlineData(1_800_000_000_000L, 1_800_000_000_000L)]
    [InlineData(long.MaxValue, null)]
    public void ExpiredTime_IsSecondsOrMilliseconds(long value, long? milliseconds)
    {
        ChannelPollSnapshot snapshot = ZaloPollCommandHandler.ToSnapshot(Detail() with { ExpiredTime = value }, PollId, "uid-1", _time.GetUtcNow())!;

        Assert.Equal(milliseconds, snapshot.ClosesAt?.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void Snapshot_KeepsFiftyOptions_AndNoNegativeCount()
    {
        ZaloPollOption[] options = [.. Enumerable.Range(1, 60).Select(static i => new ZaloPollOption(i, "o" + i, -1, false, []))];

        ChannelPollSnapshot snapshot = ZaloPollCommandHandler.ToSnapshot(Detail() with { Options = options }, PollId, "uid-1", _time.GetUtcNow())!;

        Assert.Equal(ChannelPollSnapshot.MaxOptions, snapshot.OptionIds.Count);
        Assert.True(snapshot.OptionsCut);
        Assert.All(snapshot.OptionCounts, static c => Assert.Equal(0, c));
    }

    private static string Poll(string action)
        => """{"action":"ACTION","params":{"pollId":5550001,"question":"Ăn gì?"}}""".Replace("ACTION", action, StringComparison.Ordinal);

    private static ZaloClassifiedContent Classify(object content)
        => ZaloContentClassifier.Classify(TestData.Message(type: ZaloThreadType.Group, content: content) with { MsgType = "group.poll" });

    private static ZaloPollOption Option(long id, string text, bool voted = false) => new(id, text, 1, voted, []);

    private static ZaloPollDetail Detail()
        => new(PollId, "uid-1", "OPTION-QUESTION", false, false, false, false, false, 2, 0, 0, [Option(1, "OPTION-A"), Option(2, "OPTION-B", voted: true)]);

    private void Answers(ZaloPollDetail detail)
        => _ = _api.GetPollDetailAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>()).Returns(detail);

    private ZaloPollCommandHandler Handler()
        => new(_commands, _polls, _api, _sessions, _throttle, TimeSpan.FromSeconds(30), _time, _logger);

    private ConnectorCommandRecord Command()
        => new()
        {
            OrganizationId = _organization,
            ChannelKind = Nx.Contracts.Omnichannel.ChannelKind.ZaloPersonal,
            RequestedByMemberId = MemberId.NewVersion7(),
            State = ConnectorCommandState.Running,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            Kind = ConnectorCommandKind.ReadConversationPoll,
            ResultJson = JsonSerializer.Serialize(new PollReadRequest(PollId, Guid.CreateVersion7(), 7), OmnichannelPayloadJsonContext.Default.PollReadRequest),
            ExpiresAt = _time.GetUtcNow().AddSeconds(60),
        };

    private (ConnectorCommandState State, string Status) Written()
    {
        object?[] args = _commands.ReceivedCalls()
            .Last(static c => c.GetArguments().OfType<ConnectorCommandState>().Any())
            .GetArguments();
        using JsonDocument result = JsonDocument.Parse(args.OfType<string>().Single());
        return (args.OfType<ConnectorCommandState>().Single(), result.RootElement.GetProperty("status").GetString()!);
    }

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
            _messages.Add(formatter(state, exception) + exception);
        }
    }
}
