// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Infrastructure.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests.Commands;

/// <summary>Received friend requests in the connector: what an event becomes, and the one call of an agent's answer.</summary>
public sealed class ZaloFriendInviteTests : IDisposable
{
    private const string Person = "uid-person-7781";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IChannelFriendRequestStore _friends = Substitute.For<IChannelFriendRequestStore>();
    private readonly IChannelFriendInviteStore _invites = Substitute.For<IChannelFriendInviteStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.Zero));
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly ZaloFriendCommandHandler _handler;

    public ZaloFriendInviteTests()
    {
        _handler = new ZaloFriendCommandHandler(_friends, _commands, _api, _sessions, _time, NullLogger.Instance, invites: _invites);
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _invites.MarkStartedAsync(_organization, Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(ChannelFriendAnswerStart.Marked);
    }

    public void Dispose() => _protector.Dispose();

    [Fact]
    public void Request_BecomesAPayloadWithoutAMessageId_WithACleanedAndCutGreeting()
    {
        InboundEventPayload payload = ZaloInboundMapper.ToPayload(Event(ZaloFriendEventKind.Requested, false, "  chào\u0000 bạn " + new string('x', 600)))!;

        Assert.Equal(Person, payload.ThreadId);
        Assert.Equal(string.Empty, payload.MessageId);
        Assert.Equal(ChannelFriendInvitePolicy.MaxGreetingChars, payload.Text!.Length);
        Assert.DoesNotContain('\u0000', payload.Text);
        Assert.Equal((int)ChannelFriendEventKind.Requested, payload.Friend!.Kind);
        Assert.Equal("ctl-1", payload.Friend.ControlId);
        Assert.Equal(MessagePlaceholders.FriendRequest, ZaloInboundMapper.ToPayload(Event(ZaloFriendEventKind.Requested, false, "   "))!.Placeholder);
        Assert.Null(ZaloInboundMapper.ToPayload(Event(ZaloFriendEventKind.Requested, false, "a") with { UserId = string.Empty }));
    }

    [Theory]
    [InlineData(true, ChannelFriendActor.Account)]
    [InlineData(false, ChannelFriendActor.Person)]
    [InlineData(null, ChannelFriendActor.Unknown)]
    public void Change_NamesWhichSideActed(bool? isSelf, ChannelFriendActor actor)
        => Assert.Equal((int)actor, ZaloInboundMapper.ToPayload(Event(ZaloFriendEventKind.Added, isSelf, null))!.Friend!.Actor);

    [Fact]
    public void EventKey_IsTheControlId_OrAMadeOne_NeverThePerson()
    {
        ZaloFriendEvent without = Event(ZaloFriendEventKind.Removed, false, null) with { ControlId = null };

        string first = ZaloInboundMapper.FriendEventKey(without);

        Assert.Equal("friend:ctl-1", ZaloInboundMapper.FriendEventKey(Event(ZaloFriendEventKind.Removed, false, null)));
        Assert.DoesNotContain(Person, first, StringComparison.Ordinal);
        Assert.NotEqual(first, ZaloInboundMapper.FriendEventKey(without));
    }

    [Fact]
    public async Task Runtime_TriesAFriendEventAgainUnderTheSameKey_UntilItIsStored()
    {
        IChannelAccountStore accounts = Substitute.For<IChannelAccountStore>();
        IInboundEventStore events = Substitute.For<IInboundEventStore>();
        using IZaloClient client = Substitute.For<IZaloClient>();
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(client);
        _ = accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        List<string> keys = [];
        TaskCompletionSource stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = events.TryEnqueueInboundEventAsync(_organization, _account, Arg.Do<string>(keys.Add), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => throw new TimeoutException(),
                _ =>
                {
                    stored.SetResult();
                    return Task.FromResult(true);
                });
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                client.FriendEventReceived += Raise.Event<EventHandler<ZaloFriendEvent>>(client, Event(ZaloFriendEventKind.Requested, false, "hi") with { ControlId = null });
                return ended.Task;
            });
        ZaloRuntimeServices services = new(accounts, _protector, factory, _api, new ZaloInboundMapper(events, NullLogger.Instance, TestData.Recalls()), _time, NullLogger.Instance);
        ZaloAccountRuntime runtime = new(services, _organization, _account, false);

        runtime.Start();
        for (int i = 0; i < 200 && !stored.Task.IsCompleted; i++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(true);
            _time.Advance(TimeSpan.FromSeconds(5));
        }

        await stored.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        ended.SetResult();
        await runtime.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(2, keys.Count);
        Assert.Equal(keys[0], keys[1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Answer_MakesOneCall_AndRecordsSuccess(bool accept)
    {
        ConnectorCommandRecord command = this.Command(accept);

        await this.AnswerAsync(command, accept);

        await _api.Received(accept ? 1 : 0).AcceptFriendRequestAsync(Arg.Any<ZaloSession>(), Person, Arg.Any<CancellationToken>());
        await _api.Received(accept ? 0 : 1).RejectFriendRequestAsync(Arg.Any<ZaloSession>(), Person, Arg.Any<CancellationToken>());
        await this.Recorded(command, ChannelFriendAnswerOutcome.Succeeded, null);
    }

    [Fact]
    public async Task Answer_WhenTheCallFails_RecordsNotKnown_AndNeverCallsAgain()
    {
        _ = _api.AcceptFriendRequestAsync(Arg.Any<ZaloSession>(), Person, Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("reset"));
        ConnectorCommandRecord command = this.Command(accept: true);

        await _handler.AcceptAsync(command, CancellationToken.None);

        await _api.Received(1).AcceptFriendRequestAsync(Arg.Any<ZaloSession>(), Person, Arg.Any<CancellationToken>());
        await this.Recorded(command, ChannelFriendAnswerOutcome.Unknown, "unknown");
    }

    [Theory]
    [InlineData(ChannelFriendAnswerStart.AlreadyStarted, ChannelFriendAnswerOutcome.Unknown, "unknown")]
    [InlineData(ChannelFriendAnswerStart.Superseded, ChannelFriendAnswerOutcome.NotCalled, "superseded")]
    public async Task Answer_HandedOutAgainOrNoLongerNamedByItsCard_MakesNoCall(ChannelFriendAnswerStart start, ChannelFriendAnswerOutcome outcome, string code)
    {
        _ = _invites.MarkStartedAsync(_organization, Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(start);
        ConnectorCommandRecord command = this.Command(accept: true);

        await _handler.AcceptAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        await this.Recorded(command, outcome, code);
    }

    [Fact]
    public async Task Answer_ThatCannotEndWhileItsCommandLives_MakesNoCall()
    {
        ConnectorCommandRecord command = this.Command(accept: true) with { ExpiresAt = _time.GetUtcNow() + TimeSpan.FromSeconds(1) };

        await _handler.AcceptAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        await this.Recorded(command, ChannelFriendAnswerOutcome.NotCalled, ChannelFriendRequestPolicy.ExpiredErrorCode);
    }

    [Theory]
    [InlineData(1234, null, ChannelFriendAnswerOutcome.Refused, "rejected")]
    [InlineData(227, null, ChannelFriendAnswerOutcome.Blocked, "blocked")]
    [InlineData(null, "HTTP 429 Too Many Requests", ChannelFriendAnswerOutcome.Blocked, "blocked")]
    [InlineData(null, "bad response", ChannelFriendAnswerOutcome.Unknown, "unknown")]
    public void AnswerFailure_IsRefusedOnlyWhenZaloSaidSo(int? code, string? message, ChannelFriendAnswerOutcome outcome, string expected)
        => Assert.Equal((outcome, expected), ZaloFriendErrorMap.ClassifyAnswer(new ZaloApiException(message ?? "refused", code)));

    [Theory]
    [InlineData("0", true)]
    [InlineData("peer-1", false)]
    public void Ecard_FromSenderZero_IsNoMessageOfTheShop(string sender, bool skipped)
    {
        ZaloClassifiedContent result = ZaloContentClassifier.Classify(TestData.Message(uidFrom: sender, content: JsonDocument.Parse("{\"title\":\"x\"}").RootElement.Clone()) with { MsgType = "chat.ecard" });

        Assert.Equal(skipped, result.Kind == ZaloContentKind.SkippedHistory);
    }

    private static ZaloFriendEvent Event(ZaloFriendEventKind kind, bool? isSelf, string? greeting)
        => new(kind, Person, Person, "uid-1", isSelf, greeting!, "ctl-1", 1798707600000);

    private ConnectorCommandRecord Command(bool accept)
    {
        ConnectorCommandRecord command = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = _account,
            Kind = accept ? ConnectorCommandKind.AcceptFriendRequest : ConnectorCommandKind.DeclineFriendRequest,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            PayloadJson = $"{{\"providerUserId\":\"{Person}\"}}",
            ExpiresAt = _time.GetUtcNow() + ChannelFriendRequestPolicy.CommandLifetime,
        };
        _ = _friends.GetAsync(_organization, command.Id, Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestRecord
            {
                OrganizationId = _organization,
                Id = command.Id,
                ChannelAccountId = _account,
                Kind = accept ? ChannelFriendRequestKind.Accept : ChannelFriendRequestKind.Decline,
                Status = ChannelFriendRequestStatus.Pending,
                RequestedByMemberId = command.RequestedByMemberId,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            });
        return command;
    }

    private Task AnswerAsync(ConnectorCommandRecord command, bool accept)
        => accept ? _handler.AcceptAsync(command, CancellationToken.None) : _handler.DeclineAsync(command, CancellationToken.None);

    private Task Recorded(ConnectorCommandRecord command, ChannelFriendAnswerOutcome outcome, string? code)
        => _invites.Received(1).RecordAsync(_organization, command.Id, outcome, code, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
}
