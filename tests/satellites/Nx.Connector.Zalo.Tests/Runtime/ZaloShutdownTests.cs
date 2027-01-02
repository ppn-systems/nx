// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Markers;
using Nx.Satellites.Runtime.Commands;

namespace Nx.Connector.Zalo.Tests.Runtime;

/// <summary>
/// The stop signal and what the connector asks of Zalo besides sends: a started call may finish and is recorded, nothing
/// new starts, what did nothing goes back, and a call with an unknown outcome is never made again.
/// </summary>
public sealed class ZaloShutdownTests : IDisposable
{
    private const string Recall = """{"threadId":"t-1","msgId":"m-1","cliMsgId":"c-1"}""";
    private const string Friend = """{"providerUserId":"uid-friend"}""";
    private const string Lookup = """{"phone":"84900000000"}""";

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly CancellationTokenSource _stop = new();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly CommandStore _commands = new();
    private readonly IChannelMessageStateStore _states = Substitute.For<IChannelMessageStateStore>();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IChannelFriendRequestStore _friends = Substitute.For<IChannelFriendRequestStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloClientFactory _clients = Substitute.For<IZaloClientFactory>();
    private readonly List<CancellationToken> _writeTokens = [];
    private readonly IZaloRuntimeController _runtimes = Substitute.For<IZaloRuntimeController>();
    private readonly ConnectorCommandPump _processor;

    public ZaloShutdownTests()
    {
        _ = _clients.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _states.MarkRecalledByProviderIdAsync(default, default, default!, default!, default, default)
            .ReturnsForAnyArgs(call =>
            {
                call.ArgAt<CancellationToken>(5).ThrowIfCancellationRequested();
                _writeTokens.Add(call.ArgAt<CancellationToken>(5));
                return true;
            });
        _ = _friends.GetBlockStreakAsync(default, default, default, default).ReturnsForAnyArgs(new ChannelFriendBlockStreak(0, null));
        _ = _friends.SetOutcomeAsync(default, default, default, default, default, default, default).ReturnsForAnyArgs(true);
        _processor = this.Processor();
    }

    public void Dispose()
    {
        _stop.Dispose();
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task StopDuringARecallThatThenSucceeds_RecordsIt()
    {
        TaskCompletionSource answer = this.HoldRecall();
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.Recall, Recall);
        await this.ProcessAsync();

        await _stop.CancelAsync();
        answer.SetResult();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Succeeded, _commands.State(command.Id));
        _ = Assert.Single(_writeTokens);
    }

    [Fact]
    public async Task StopBetweenTheAnswerAndTheWrite_DoesNotLoseTheRecall()
    {
        _ = _api.UndoMessageAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(_ => _stop.CancelAsync());
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.Recall, Recall);

        await this.ProcessAsync();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Succeeded, _commands.State(command.Id));
        _ = Assert.Single(_writeTokens);
    }

    [Fact]
    public async Task StopDuringAFriendRequestThatThenSucceeds_RecordsSent()
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendFriendRequestAsync(default!, default!, default, default)
            .ReturnsForAnyArgs(call => answer.Task.WaitAsync(call.ArgAt<CancellationToken>(3)));
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.SendFriendRequest, Friend);
        await this.ProcessAsync();

        await _stop.CancelAsync();
        answer.SetResult();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Succeeded, _commands.State(command.Id));
        _ = await _friends.Received(1).SetOutcomeAsync(_organization, command.Id, ChannelFriendRequestStatus.Sent, null, null, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ConnectorCommandKind.Recall, Recall)]
    [InlineData(ConnectorCommandKind.SendFriendRequest, Friend)]
    [InlineData(ConnectorCommandKind.Seen, Recall)]
    public async Task ACallThatOutlastsTheDrain_IsMadeOnce_AndNotRepeatedAfterARestart(ConnectorCommandKind kind, string json)
    {
        CancellationToken calls = default;
        Task Hang(CancellationToken token)
        {
            calls = token;
            return Task.Delay(Timeout.InfiniteTimeSpan, token);
        }

        _ = _api.UndoMessageAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(call => Hang(call.ArgAt<CancellationToken>(5)));
        _ = _api.SendFriendRequestAsync(default!, default!, default, default)
            .ReturnsForAnyArgs(call => Hang(call.ArgAt<CancellationToken>(3)));
        _ = _api.SendSeenAsync(default!, default!, default, default!, default)
            .ReturnsForAnyArgs(call => Hang(call.ArgAt<CancellationToken>(4)));
        ConnectorCommandRecord command = this.Command(kind, json);
        await this.ProcessAsync();

        await _stop.CancelAsync();
        Task idle = _processor.WhenIdleAsync();
        Assert.False(calls.IsCancellationRequested);
        _time.Advance(TimeSpan.FromSeconds(15));
        await idle.WaitAsync(s_wait);

        // Neither failed nor given back: the outcome is unknown, and the command expires.
        Assert.Equal(ConnectorCommandState.Running, _commands.State(command.Id));
        await this.Processor().ProcessOrganizationAsync(_organization, CancellationToken.None);
        _ = Assert.Single(_api.ReceivedCalls());
        _ = await _friends.DidNotReceiveWithAnyArgs().SetOutcomeAsync(default, default, default, default, default, default, default);
    }

    [Fact]
    public async Task ClaimedCommandsThatNeverStarted_GoBackToPending()
    {
        _ = _api.UndoMessageAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(_ => _stop.CancelAsync());
        ConnectorCommandRecord first = this.Command(ConnectorCommandKind.Recall, Recall);
        ConnectorCommandRecord second = this.Command(ConnectorCommandKind.SendFriendRequest, Friend);
        ConnectorCommandRecord third = this.Command(ConnectorCommandKind.BeginLogin, "{}");

        await this.ProcessAsync();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Succeeded, _commands.State(first.Id));
        Assert.Equal(ConnectorCommandState.Pending, _commands.State(second.Id));
        Assert.Equal(ConnectorCommandState.Pending, _commands.State(third.Id));
        _ = Assert.Single(_api.ReceivedCalls());
        Assert.Empty(_client.ReceivedCalls());
    }

    [Fact]
    public async Task StopBeforeTheCall_GivesTheCommandBack()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.SendFriendRequest, Friend);
        _ = _friends.GetBlockStreakAsync(default, default, default, default).ReturnsForAnyArgs(async _ =>
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            return new ChannelFriendBlockStreak(0, null);
        });

        await this.ProcessAsync();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Pending, _commands.State(command.Id));
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task AfterTheStop_NothingIsClaimed()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.Recall, Recall);
        await _stop.CancelAsync();

        await this.ProcessAsync();

        Assert.Equal(ConnectorCommandState.Pending, _commands.State(command.Id));
    }

    [Fact]
    public async Task AQrSignInInProgress_DoesNotDelayTheStop()
    {
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(Guid.NewGuid(), "QR", "code", _time.GetUtcNow().AddMinutes(2)));
        _ = _client.PollQrStatusAsync(default, default).ReturnsForAnyArgs(async call =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, call.ArgAt<CancellationToken>(1)).ConfigureAwait(false);
            return new ZaloLoginState(Guid.NewGuid(), ZaloLoginStatus.Pending, null, null, null);
        });
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.BeginLogin, "{}");
        await this.ProcessAsync();

        await _stop.CancelAsync();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Cancelled, _commands.State(command.Id));
        Assert.DoesNotContain("QR", _commands.Result(command.Id), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHistoryLoadInProgress_EndsAtTheStop_AndIsNotRunAgain()
    {
        _ = _api.GetOlderGroupMessagesAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(async call =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, call.ArgAt<CancellationToken>(4)).ConfigureAwait(false);
            return [];
        });
        ConnectorCommandRecord command = this.Command(
            ConnectorCommandKind.LoadOlderHistory, """{"threadId":"g-1","kind":1,"beforeMsgId":"m-9","beforeTsMs":5}""");
        await this.ProcessAsync();

        await _stop.CancelAsync();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Failed, _commands.State(command.Id));
    }

    [Fact]
    public async Task TheSupervisorWaitsForARunningCommandBeforeItStops()
    {
        TaskCompletionSource answer = this.HoldRecall();
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.Recall, Recall);
        IChannelRegistryStore registered = Substitute.For<IChannelRegistryStore>();
        IOrganizationDirectory organizations = Substitute.For<IOrganizationDirectory>();
        _ = organizations.ListOrganizationIdsAsync(default).ReturnsForAnyArgs([_organization]);
        _ = registered.ListRegisteredChannelAccountsAsync(default, default).ReturnsForAnyArgs([]);
        TaskCompletionSource swept = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(default!, default!, default!, default).ReturnsForAnyArgs(async call =>
        {
            CancellationToken ct = call.ArgAt<CancellationToken>(3);
            await call.ArgAt<Func<CancellationToken, Task>>(2)(ct).ConfigureAwait(false);
            _ = swept.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        });
        IZaloUidLeases leases = Substitute.For<IZaloUidLeases>();
        using ZaloRuntimeRegistry registry = new(
            new ZaloRuntimeServices(_accounts, _protector, _clients, _api, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), _time, NullLogger.Instance),
            leases,
            10);
        ZaloOutboundDelivery sender = new(
            Substitute.For<IOutboundJobStore>(), Substitute.For<IReactionJobStore>(), _states, _accounts, Substitute.For<IMediaObjectStore>(), registry, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        using ZaloConnectorSupervisor supervisor = new(
            _accounts, registered, organizations, listener, registry, _processor, sender, leases, TimeSpan.FromMinutes(1), _time, NullLogger.Instance, null, null);
        Task run = supervisor.RunAsync(_stop.Token);
        await swept.Task.WaitAsync(s_wait);

        await _stop.CancelAsync();
        Assert.False(run.IsCompleted);
        answer.SetResult();
        await run.WaitAsync(s_wait);

        Assert.Equal(ConnectorCommandState.Succeeded, _commands.State(command.Id));
    }

    [Fact]
    public async Task Markers_StopDuringACall_ThenItSucceeds_CompletesThatRow_AndReleasesTheNext()
    {
        IConversationMarkerPushStore pushes = Substitute.For<IConversationMarkerPushStore>();
        ConversationMarkerPush pin = this.Marker(ConversationMarkerKind.Pin, -2);
        ConversationMarkerPush unread = this.Marker(ConversationMarkerKind.ManualUnread, -1);
        _ = pushes.ClaimDueMarkerPushesAsync(default, default, default, default).ReturnsForAnyArgs([pin, unread]);
        CancellationToken completed = new(true);
        _ = pushes.CompleteMarkerPushAsync(default, default, default, default, default).ReturnsForAnyArgs(call =>
        {
            completed = call.ArgAt<CancellationToken>(4);
            return Task.CompletedTask;
        });
        IZaloMarkerApi api = Substitute.For<IZaloMarkerApi>();
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = api.SetPinnedAsync(default!, default!, default, default, default).ReturnsForAnyArgs(call => answer.Task.WaitAsync(call.ArgAt<CancellationToken>(4)));

        Task pass = this.Flusher(pushes, api).ProcessAccountAsync(_organization, _account, _stop.Token);
        await _stop.CancelAsync();
        answer.SetResult();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pass.WaitAsync(s_wait));

        Assert.False(completed.IsCancellationRequested);
        await api.DidNotReceiveWithAnyArgs().SetUnreadMarkAsync(default!, default!, default, default, default);
        await pushes.Received(1).ReleaseMarkerPushAsync(_organization, unread.ConversationId, unread.Kind, unread.IntentVersion, _time.GetUtcNow(), Arg.Any<CancellationToken>());
        await pushes.DidNotReceive().ReleaseMarkerPushAsync(_organization, pin.ConversationId, pin.Kind, pin.IntentVersion, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Markers_StopAfterTheClaim_CallsNothing_AndReleasesEveryRow()
    {
        IConversationMarkerPushStore pushes = Substitute.For<IConversationMarkerPushStore>();
        _ = pushes.ClaimDueMarkerPushesAsync(default, default, default, default).ReturnsForAnyArgs(async _ =>
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            return [this.Marker(ConversationMarkerKind.Pin, -2), this.Marker(ConversationMarkerKind.ManualUnread, -1)];
        });
        IZaloMarkerApi api = Substitute.For<IZaloMarkerApi>();

        // The account read sees the stop, as the real store does.
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Is<CancellationToken>(t => t.IsCancellationRequested))
            .Returns(Task.FromCanceled<ChannelAccountRecord?>(new CancellationToken(true)));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => this.Flusher(pushes, api).ProcessAccountAsync(_organization, _account, _stop.Token));

        Assert.Empty(api.ReceivedCalls());
        await pushes.ReceivedWithAnyArgs(2).ReleaseMarkerPushAsync(default, default, default, default, default, default);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Markers_OfAPausedOrSessionlessAccount_KeepTheirLaterTime_WhenTheStopLands(bool paused, bool duringTheRelease)
    {
        IConversationMarkerPushStore pushes = Substitute.For<IConversationMarkerPushStore>();
        ZaloAccountThrottle throttle = new();
        DateTimeOffset later = _time.GetUtcNow().AddMinutes(1);
        if (paused)
        {
            later = _time.GetUtcNow() + throttle.RegisterBlock(_account, _time.GetUtcNow());
        }
        else
        {
            _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);
        }

        _ = pushes.ClaimDueMarkerPushesAsync(default, default, default, default)
            .ReturnsForAnyArgs([this.Marker(ConversationMarkerKind.Pin, -2), this.Marker(ConversationMarkerKind.ManualUnread, -1)]);
        List<DateTimeOffset> released = [];
        _ = pushes.ReleaseMarkerPushAsync(default, default, default, default, default, default).ReturnsForAnyArgs(async call =>
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            call.ArgAt<CancellationToken>(5).ThrowIfCancellationRequested();
            released.Add(call.ArgAt<DateTimeOffset>(4));
        });
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns<ChannelAccountRecord?>(call =>
        {
            if (!duringTheRelease)
            {
                _stop.Cancel();
                throw new OperationCanceledException(_stop.Token);
            }

            return TestData.Account(_organization, _account);
        });
        ZaloConversationMarkerFlusher flusher = new(
            pushes, _accounts, _sessions, Substitute.For<IZaloMarkerApi>(), throttle, _time, TimeSpan.FromSeconds(30), NullLogger.Instance);

        try
        {
            await flusher.ProcessAccountAsync(_organization, _account, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            // The account read saw the stop.
        }

        Assert.Equal([later, later], released);
    }

    [Fact]
    public async Task AStopWhileTheStoredSignInOpensItsSession_ReportsConnected()
    {
        this.ScanSucceeds();
        _ = _runtimes.StartAsync(default, default, default, default).ReturnsForAnyArgs(async call =>
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            call.ArgAt<CancellationToken>(3).ThrowIfCancellationRequested();
            return true;
        });
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.BeginLogin, "{}");

        await this.ProcessAsync();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);

        Assert.Contains("\"connected\"", _commands.Result(command.Id), StringComparison.Ordinal);
        Assert.Equal(ConnectorCommandState.Succeeded, _commands.State(command.Id));
    }

    [Theory]
    [InlineData(ConnectorCommandKind.Recall, Recall)]
    [InlineData(ConnectorCommandKind.SendFriendRequest, Friend)]
    [InlineData(ConnectorCommandKind.UndoFriendRequest, Friend)]
    [InlineData(ConnectorCommandKind.FindUserByPhone, Lookup)]
    public async Task ASucceededCallWhoseWriteFails_IsNotReportedFailed_NorMadeAgain(ConnectorCommandKind kind, string json)
    {
        _ = _states.MarkRecalledByProviderIdAsync(default, default, default!, default!, default, default)
            .ReturnsForAnyArgs(_ => Task.FromException<bool>(new InvalidOperationException("database")));
        _ = _friends.SetOutcomeAsync(default, default, default, default, default, default, default)
            .ReturnsForAnyArgs(_ => Task.FromException<bool>(new InvalidOperationException("database")));
        _ = _friends.CompleteUndoAsync(default, default, default, default)
            .ReturnsForAnyArgs(_ => Task.FromException<bool>(new InvalidOperationException("database")));
        _ = _api.FindUserByPhoneAsync(default!, default!, default).ReturnsForAnyArgs(new ZaloUserProfile("uid-friend", "Lan", null));
        ConnectorCommandRecord command = this.Command(kind, json);

        await this.ProcessAsync();
        await _processor.WhenIdleAsync().WaitAsync(s_wait);
        await this.ProcessAsync();

        Assert.Equal(ConnectorCommandState.Running, _commands.State(command.Id));
        _ = Assert.Single(_api.ReceivedCalls());
    }

    private void ScanSucceeds()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        Guid qr = Guid.NewGuid();
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(qr, "QR", "code", _time.GetUtcNow().AddMinutes(2)));
        _ = _client.PollQrStatusAsync(default, default).ReturnsForAnyArgs(new ZaloLoginState(qr, ZaloLoginStatus.Connected, "Shop", null, null));
        _ = _client.ConsumePendingMaterial(qr).Returns(TestData.Material());
        _ = _api.LoginWithSessionAsync(default!, default, default).ReturnsForAnyArgs(TestData.Session(TestData.Material()));
    }

    private ZaloConversationMarkerFlusher Flusher(IConversationMarkerPushStore pushes, IZaloMarkerApi api)
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        return new ZaloConversationMarkerFlusher(pushes, _accounts, _sessions, api, new ZaloAccountThrottle(), _time, TimeSpan.FromSeconds(30), NullLogger.Instance);
    }

    private ConversationMarkerPush Marker(ConversationMarkerKind kind, int minutes)
        => new()
        {
            OrganizationId = _organization,
            ConversationId = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            Kind = kind,
            OwnerProviderUid = "uid-1",
            ProviderThreadId = "t-1",
            ConversationKind = ChannelConversationKind.Direct,
            DesiredEnabled = true,
            IntentVersion = 1,
            Attempts = 0,
            CreatedAt = _time.GetUtcNow().AddMinutes(minutes),
        };

    private ConnectorCommandPump Processor()
    {
        ZaloHistoryCommandHandler history = new(
            _commands, _api, _sessions, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), true, TimeSpan.FromSeconds(30), _time, NullLogger.Instance);
        return TestCommands.Pump(
            _accounts, _commands, _states, _clients, _api, _protector, _runtimes, _time, NullLogger.Instance, history, _sessions, friends: _friends);
    }

    private Task ProcessAsync() => _processor.ProcessOrganizationAsync(_organization, _stop.Token);

    private TaskCompletionSource HoldRecall()
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.UndoMessageAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(call => answer.Task.WaitAsync(call.ArgAt<CancellationToken>(5)));
        return answer;
    }

    private ConnectorCommandRecord Command(ConnectorCommandKind kind, string json)
    {
        ConnectorCommandRecord command = TestData.Command(_organization, _account, kind, json, _time.GetUtcNow().AddSeconds(60), ConnectorCommandState.Pending);
        _commands.Add(command);
        if (kind == ConnectorCommandKind.SendFriendRequest)
        {
            this.Row(command.Id, ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Pending, null);
        }
        else if (kind == ConnectorCommandKind.FindUserByPhone)
        {
            this.Row(command.Id, ChannelFriendRequestKind.Lookup, ChannelFriendRequestStatus.Pending, null);
        }
        else if (kind == ConnectorCommandKind.UndoFriendRequest)
        {
            Guid sent = Guid.CreateVersion7();
            this.Row(sent, ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Sent, null);
            this.Row(command.Id, ChannelFriendRequestKind.Undo, ChannelFriendRequestStatus.Pending, sent);
        }

        return command;
    }

    private void Row(Guid id, ChannelFriendRequestKind kind, ChannelFriendRequestStatus status, Guid? related)
        => _ = _friends.GetAsync(_organization, id, Arg.Any<CancellationToken>()).Returns(new ChannelFriendRequestRecord
        {
            OrganizationId = _organization,
            Id = id,
            ChannelAccountId = _account,
            Kind = kind,
            Status = status,
            ProviderUserId = "uid-friend",
            RelatedRequestId = related,
            RequestedByMemberId = MemberId.NewVersion7(),
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

    // Claim, release and update as the PostgreSQL store does them; a cancelled token refuses the write.
    private sealed class CommandStore : IConnectorCommandStore
    {
        private readonly List<ConnectorCommandRecord> _rows = [];
        private readonly Lock _gate = new();

        public void Add(ConnectorCommandRecord row) => _rows.Add(row);

        public ConnectorCommandState State(Guid id) => this.Row(id).State;

        public string Result(Guid id) => this.Row(id).PayloadJson;

        public Task<ConnectorCommandRecord> CreateAuditedConnectorCommandAsync(ConnectorCommandRecord command, AuditLogEntry audit, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<ConnectorCommandRecord> CreateConnectorCommandAsync(ConnectorCommandRecord command, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<ConnectorCommandClaim> ClaimConnectorCommandsAsync(OrganizationId organizationId, ChannelKind kind, int limit, TimeSpan expireGrace, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                List<ConnectorCommandRecord> claimed = [.. _rows.Where(static r => r.State == ConnectorCommandState.Pending).Take(limit)];
                foreach (ConnectorCommandRecord row in claimed)
                {
                    this.Set(row.Id, ConnectorCommandState.Running, null);
                }

                return Task.FromResult(new ConnectorCommandClaim(claimed, 0));
            }
        }

        public Task ReleaseConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (this.Row(commandId).State == ConnectorCommandState.Running)
                {
                    this.Set(commandId, ConnectorCommandState.Pending, null);
                }
            }

            return Task.CompletedTask;
        }

        public Task UpdateConnectorCommandAsync(OrganizationId organizationId, Guid commandId, ConnectorCommandState state, string resultJson, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                this.Set(commandId, state, resultJson);
            }

            return Task.CompletedTask;
        }

        public Task<ConnectorCommandRecord?> GetConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default)
            => Task.FromResult<ConnectorCommandRecord?>(this.Row(commandId));

        private ConnectorCommandRecord Row(Guid id)
        {
            lock (_gate)
            {
                return _rows.Single(r => r.Id == id);
            }
        }

        private void Set(Guid id, ConnectorCommandState state, string? result)
        {
            int index = _rows.FindIndex(r => r.Id == id);
            _rows[index] = _rows[index] with { State = state, PayloadJson = result ?? _rows[index].PayloadJson };
        }
    }
}
