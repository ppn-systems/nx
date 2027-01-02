// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Polls;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Tests.Commands;

/// <summary>A vote, an end and a create an agent asked for: the call that changes something leaves at most once.</summary>
public sealed class ZaloPollActionTests
{
    private const long PollId = 5_550_001;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IChannelPollStore _polls = Substitute.For<IChannelPollStore>();
    private readonly IChannelPollActionStore _actions = Substitute.For<IChannelPollActionStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly ZaloAccountThrottle _throttle = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
    private readonly ILogger _logger = Substitute.For<ILogger>();

    private ChannelPollActionRecord? _row;

    public ZaloPollActionTests()
    {
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _actions.GetAsync(_organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => _row);
        _ = _actions.MarkStartedAsync(_organization, Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _row = _row! with { StartedAt = call.Arg<DateTimeOffset>() };
                return true;
            });
        _ = _actions.FinishAsync(_organization, Arg.Any<Guid>(), Arg.Any<ChannelPollActionStatus>(), Arg.Any<long?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _row = _row! with { Status = call.Arg<ChannelPollActionStatus>() };
                return true;
            });
    }

    [Theory]
    [InlineData(new long[] { 1 })]
    [InlineData(new long[0])]
    [InlineData(new long[] { 1, 2 })]
    public async Task AVote_IsSentOnceWithTheWish_AndIsDoneWhenTheAnswerHoldsIt(long[] wish)
    {
        this.Reads(Detail());
        _ = _api.VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<long[]>(), Arg.Any<CancellationToken>())
            .Returns(Detail(chosen: wish));

        await this.Handler().RunAsync(this.Command(ConnectorCommandKind.VoteConversationPoll, wish: wish), CancellationToken.None);

        _ = await _api.Received(1).VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Is<long[]>(o => o.SequenceEqual(wish)), Arg.Any<CancellationToken>());
        Assert.Equal(ChannelPollActionStatus.Done, _row!.Status);
    }

    [Theory]
    [InlineData("choice")]
    [InlineData("option-added")]
    [InlineData("closed")]
    public async Task AVoteOnAPollThatChangedOnThePhone_SendsNothing(string change)
    {
        ZaloPollDetail now = change switch
        {
            "choice" => Detail(chosen: [2]),
            "option-added" => Detail() with { Options = [.. Detail().Options, Option(3, "C", false)] },
            _ => Detail() with { Closed = true },
        };
        this.Reads(now);

        await this.Handler().RunAsync(this.Command(ConnectorCommandKind.VoteConversationPoll, wish: [1]), CancellationToken.None);

        _ = await _api.DidNotReceiveWithAnyArgs().VotePollAsync(default!, default, default!, default);
        Assert.Equal(ChannelPollActionStatus.Changed, _row!.Status);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("timeout")]
    [InlineData("502")]
    [InlineData("unreadable")]
    public async Task AVoteWithNoClearAnswer_IsUnknown_AndNeverSentAgain(string answer)
    {
        this.Reads(Detail());
        Task<ZaloPollDetail> call = _api.VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<long[]>(), Arg.Any<CancellationToken>());
        _ = answer switch
        {
            "empty" => call.Returns(Detail() with { Options = [] }),
            "timeout" => call.ThrowsAsync(new TimeoutException()),
            "502" => call.ThrowsAsync(new HttpRequestException("bad gateway", null, System.Net.HttpStatusCode.BadGateway)),
            _ => call.ThrowsAsync(new InvalidOperationException()),
        };
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.VoteConversationPoll, wish: [1]);

        await this.Handler().RunAsync(command, CancellationToken.None);
        _time.Advance(ZaloPollReadCommandHandler.MinCallSpacing);
        await this.Handler().RunAsync(command, CancellationToken.None);

        _ = await _api.Received(1).VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<long[]>(), Arg.Any<CancellationToken>());
        Assert.Equal(ChannelPollActionStatus.Unknown, _row!.Status);
    }

    [Fact]
    public async Task ACommandThatWasAboutToLeave_IsNotSentByALaterRun()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.VoteConversationPoll, wish: [1]);
        _row = _row! with { StartedAt = _time.GetUtcNow() };

        await this.Handler().RunAsync(command, CancellationToken.None);

        _ = await _api.DidNotReceiveWithAnyArgs().VotePollAsync(default!, default, default!, default);
        Assert.Equal(ChannelPollActionStatus.Unknown, _row!.Status);
    }

    [Fact]
    public async Task AStopDuringTheFirstRead_GivesTheCommandBack_AndALaterRunVotesOnce()
    {
        using CancellationTokenSource stop = new();
        _ = _api.GetPollDetailAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>())
            .Returns<Task<ZaloPollDetail>>(async _ =>
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw new OperationCanceledException(stop.Token);
            });
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.VoteConversationPoll, wish: [1]);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Handler().RunAsync(command, stop.Token)).ConfigureAwait(true);
        Assert.Equal(ChannelPollActionStatus.Pending, _row!.Status);
        Assert.Null(_row.StartedAt);

        this.Reads(Detail());
        _ = _api.VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<long[]>(), Arg.Any<CancellationToken>()).Returns(Detail(chosen: [1]));
        await this.Handler().RunAsync(command, CancellationToken.None);

        _ = await _api.Received(1).VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<long[]>(), Arg.Any<CancellationToken>());
        Assert.Equal(ChannelPollActionStatus.Done, _row!.Status);
    }

    [Theory]
    [InlineData(ConnectorCommandKind.VoteConversationPoll)]
    [InlineData(ConnectorCommandKind.EndConversationPoll)]
    [InlineData(ConnectorCommandKind.CreateConversationPoll)]
    public async Task AStopDuringTheAct_IsUnknown_AndNoLaterRunSendsItAgain(ConnectorCommandKind kind)
    {
        using CancellationTokenSource stop = new();
        int sent = 0;
        async Task<ZaloPollDetail> StoppedAsync()
        {
            sent++;
            await stop.CancelAsync().ConfigureAwait(false);
            throw new OperationCanceledException(stop.Token);
        }

        this.Reads(Detail());
        _ = _api.VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<long[]>(), Arg.Any<CancellationToken>()).Returns(_ => StoppedAsync());
        _ = _api.LockPollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>()).Returns(_ => StoppedAsync());
        _ = _api.CreatePollAsync(Arg.Any<ZaloSession>(), "group-1", Arg.Any<ZaloPollCreateOptions>(), Arg.Any<CancellationToken>()).Returns(_ => StoppedAsync());
        ConnectorCommandRecord command = this.Command(kind, wish: [1]);

        // Nothing is thrown, so the command is not given back to be claimed again.
        await this.Handler().RunAsync(command, stop.Token);
        Assert.Equal(ChannelPollActionStatus.Unknown, _row!.Status);
        Assert.Contains(
            _commands.ReceivedCalls().SelectMany(static c => c.GetArguments()),
            static a => a is ConnectorCommandState.Failed);

        // After a restart.
        await this.Handler().RunAsync(command, CancellationToken.None);

        Assert.Equal(1, sent);
        Assert.Equal(ChannelPollActionStatus.Unknown, _row.Status);
    }

    [Fact]
    public async Task ABlockedReply_PausesTheAccount_SoTheNextActAsksNothing()
    {
        this.Reads(Detail());
        _ = _api.VotePollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<long[]>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("too many", 429));

        await this.Handler().RunAsync(this.Command(ConnectorCommandKind.VoteConversationPoll, wish: [1]), CancellationToken.None);
        Assert.Equal(ChannelPollActionStatus.Blocked, _row!.Status);
        _api.ClearReceivedCalls();

        await this.Handler().RunAsync(this.Command(ConnectorCommandKind.VoteConversationPoll, wish: [1]), CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Equal(ChannelPollActionStatus.NotStarted, _row.Status);
    }

    [Theory]
    [InlineData(true, ChannelPollActionStatus.Done)]
    [InlineData(false, ChannelPollActionStatus.Unknown)]
    public async Task AnEnd_IsDoneOnlyWhenTheNextReadSaysClosed(bool closed, ChannelPollActionStatus expected)
    {
        _ = _api.GetPollDetailAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>())
            .Returns(Detail(), Detail() with { Closed = closed });
        ZaloPollActionCommandHandler handler = this.Handler();

        await handler.RunAsync(this.Command(ConnectorCommandKind.EndConversationPoll), CancellationToken.None);

        await _api.Received(1).LockPollAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>());
        Assert.Equal(expected, _row!.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACreate_PassesEveryOption_AndARefusalOfTheProviderIsRefused(bool refused)
    {
        Task<ZaloPollDetail> call = _api.CreatePollAsync(Arg.Any<ZaloSession>(), "group-1", Arg.Any<ZaloPollCreateOptions>(), Arg.Any<CancellationToken>());
        _ = refused ? call.ThrowsAsync(new ZaloApiException("no", 5)) : call.Returns(Detail());

        await this.Handler().RunAsync(this.Command(ConnectorCommandKind.CreateConversationPoll), CancellationToken.None);

        _ = await _api.Received(1).CreatePollAsync(
            Arg.Any<ZaloSession>(),
            "group-1",
            Arg.Is<ZaloPollCreateOptions>(o => o.Question == "Ăn gì?" && o.Options.Count == 2 && o.ExpiredTime == 0
                && o.AllowMultiChoices && !o.AllowAddNewOption && !o.HideVotePreview && o.IsAnonymous),
            Arg.Any<CancellationToken>());
        Assert.Equal(refused ? ChannelPollActionStatus.Refused : ChannelPollActionStatus.Done, _row!.Status);

        // The request with the question is overwritten by the result.
        string written = _commands.ReceivedCalls().SelectMany(static c => c.GetArguments()).OfType<string>().Single();
        Assert.DoesNotContain("Ăn gì", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoLogLine_CarriesAQuestionOptionOrChoice()
    {
        _ = _api.CreatePollAsync(Arg.Any<ZaloSession>(), "group-1", Arg.Any<ZaloPollCreateOptions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Ăn gì? Phở"));
        _ = _logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);

        await this.Handler().RunAsync(this.Command(ConnectorCommandKind.CreateConversationPoll), CancellationToken.None);

        string[] logged = [.. _logger.ReceivedCalls().SelectMany(static c => c.GetArguments()).Where(static a => a is not null).Select(static a => a!.ToString()!)];
        Assert.NotEmpty(logged);
        Assert.DoesNotContain(logged, static l => l.Contains("Phở", StringComparison.Ordinal) || l.Contains("Ăn gì", StringComparison.Ordinal));
    }

    private static ZaloPollOption Option(long id, string text, bool voted) => new(id, text, 1, voted, []);

    private static ZaloPollDetail Detail(long[]? chosen = null)
        => new(PollId, "uid-1", "Ăn gì?", false, false, false, false, false, 2, 0, 0,
            [Option(1, "Phở", chosen?.Contains(1) ?? false), Option(2, "Bún", chosen?.Contains(2) ?? false)])
        {
            CreatorId = TestData.Session(TestData.Material()).Uid,
        };

    private void Reads(ZaloPollDetail detail)
        => _ = _api.GetPollDetailAsync(Arg.Any<ZaloSession>(), PollId, Arg.Any<CancellationToken>()).Returns(detail);

    private ZaloPollActionCommandHandler Handler()
        => new(_commands, _polls, _actions, _api, _sessions, _throttle, new ZaloPollTurns(), TimeSpan.FromSeconds(30), _time, _logger);

    // The command and its pending row in the ledger.
    private ConnectorCommandRecord Command(ConnectorCommandKind kind, long[]? wish = null)
    {
        Guid id = Guid.CreateVersion7();
        Guid conversationId = Guid.CreateVersion7();
        string json = kind == ConnectorCommandKind.CreateConversationPoll
            ? JsonSerializer.Serialize(
                new PollCreateRequest { ConversationId = conversationId, ThreadId = "group-1", Question = "Ăn gì?", Options = ["Phở", "Bún"], Multiple = true, Anonymous = true },
                ConnectorCommandJsonContext.Default.PollCreateRequest)
            : JsonSerializer.Serialize(
                new PollChoiceRequest { ConversationId = conversationId, ProviderPollId = PollId, Seq = 7, OptionIds = [1, 2], Chosen = [false, false], Wish = wish ?? [] },
                ConnectorCommandJsonContext.Default.PollChoiceRequest);
        MemberId member = MemberId.NewVersion7();
        _row = new ChannelPollActionRecord
        {
            OrganizationId = _organization,
            Id = id,
            ChannelAccountId = _account,
            ConversationId = conversationId,
            ClientRequestId = Guid.CreateVersion7(),
            Kind = ChannelPollActionKind.Vote,
            RequestedByMemberId = member,
            CreatedAt = _time.GetUtcNow(),
        };
        return TestData.Command(_organization, _account, kind, json, _time.GetUtcNow().AddSeconds(120), member: member) with { Id = id };
    }
}
