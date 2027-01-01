// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Backfill;
using Nx.Satellites.Runtime.Commands;

namespace Nx.Connector.Zalo.Tests.Runtime;

/// <summary>
/// Every Zalo call ends in time. The doubles never answer and ignore their token, and the clock is fake: without a limit of
/// its own a command would run for ever, so each wait here is bounded in real time and fails.
/// </summary>
public sealed class ZaloCallDeadlineTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_pastTheLimit = TimeSpan.FromSeconds(31);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloClientFactory _clients = Substitute.For<IZaloClientFactory>();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IInboundEventStore _inbound = Substitute.For<IInboundEventStore>();
    private readonly TaskCompletionSource _called = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Thread-safe: releasing a call lets the runtime go on, which may make another one while the others are still being released.
    private readonly ConcurrentQueue<Action> _release = new();

    public ZaloCallDeadlineTests()
    {
        _ = _clients.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
    }

    public void Dispose()
    {
        _protector.Dispose();
        _client.Dispose();
    }

    [Theory]
    [InlineData(ConnectorCommandKind.Seen)]
    [InlineData(ConnectorCommandKind.Recall)]
    public async Task SeenAndRecall_WithoutAnAnswer_StayNotKnown_AndTheNextCommandRuns(ConnectorCommandKind kind)
    {
        _ = _api.SendSeenAsync(default!, default!, default, default!, default).ReturnsForAnyArgs(_ => this.Never<bool>(), _ => Task.CompletedTask);
        _ = _api.UndoMessageAsync(default!, default!, default, default!, default!, default).ReturnsForAnyArgs(_ => this.Never<bool>(), _ => Task.CompletedTask);
        const string Request = "{\"threadId\":\"peer-1\",\"kind\":0,\"msgId\":\"m-1\",\"cliMsgId\":\"c-1\"}";
        ConnectorCommandRecord first = this.Command(kind, Request);
        ConnectorCommandRecord second = this.Command(kind, Request);
        ConnectorCommandPump processor = this.Processor(first, second);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await this.TimeOutAsync(processor.WhenIdleAsync()).ConfigureAwait(true);
        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await processor.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Empty(this.Writes(first.Id));
        Assert.Equal(ConnectorCommandState.Succeeded, Assert.Single(this.Writes(second.Id)).State);
        Assert.Equal(2, _api.ReceivedCalls().Count());
    }

    [Theory]
    [InlineData("start", ConnectorCommandState.Failed, "provider_unreachable")]
    [InlineData("poll", ConnectorCommandState.Failed, "provider_unreachable")]
    [InlineData("confirm", ConnectorCommandState.Failed, "provider_unreachable")]
    public async Task QrLogin_WithoutAnAnswer_Ends_AndTheNextCommandRuns(string hangs, ConnectorCommandState expected, string code)
    {
        ZaloQrSession qr = new(Guid.NewGuid(), "qr", "code", _time.GetUtcNow().AddSeconds(100));
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(_ => hangs == "start" ? this.Never<ZaloQrSession>() : Task.FromResult(qr));
        _ = _client.PollQrStatusAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => hangs == "poll"
                ? this.Never<ZaloLoginState>()
                : Task.FromResult(new ZaloLoginState(qr.SessionId, ZaloLoginStatus.Connected, null, null, null)));
        _ = _client.ConsumePendingMaterial(Arg.Any<Guid>()).Returns(TestData.Material());
        _ = _api.LoginWithSessionAsync(default!, default, default).ReturnsForAnyArgs(_ => this.Never<ZaloSession>());
        ConnectorCommandRecord login = this.Command(ConnectorCommandKind.BeginLogin, "{}");
        ConnectorCommandRecord next = this.Command(ConnectorCommandKind.CancelLogin, "{}");
        ConnectorCommandPump processor = this.Processor(login, next);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await _called.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(s_pastTheLimit);

        await processor.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await processor.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        (ConnectorCommandState state, string json) = this.Writes(login.Id)[^1];
        Assert.Equal(expected, state);
        Assert.Contains(code, json, StringComparison.Ordinal);
        _ = Assert.Single(this.Writes(next.Id));
    }

    [Theory]
    [InlineData(26 * 365)]
    [InlineData(-1)]
    public async Task QrPoll_WithAnExpiryFarFromThisClock_EndsAtTheCallLimit(int expiresInDays)
    {
        ZaloQrSession qr = new(Guid.NewGuid(), "qr", "code", _time.GetUtcNow().AddDays(expiresInDays));
        _ = _client.StartQrLoginAsync(Arg.Any<CancellationToken>()).Returns(qr);
        _ = _client.PollQrStatusAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => this.Never<ZaloLoginState>());
        ConnectorCommandRecord login = this.Command(ConnectorCommandKind.BeginLogin, "{}");
        ConnectorCommandPump processor = this.Processor(login, this.Command(ConnectorCommandKind.CancelLogin, "{}"));

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await _called.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(s_pastTheLimit);
        await processor.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        (ConnectorCommandState state, string json) = this.Writes(login.Id)[^1];
        Assert.Equal(ConnectorCommandState.Failed, state);
        Assert.Contains("provider_unreachable", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoryLoad_ThatIgnoresItsToken_Ends_AndTheNextLoadRuns()
    {
        _ = _api.GetOlderGroupMessagesAsync(default!, default!, default!, default, default)
            .ReturnsForAnyArgs(_ => this.Never<IReadOnlyList<ZaloHistoryMessage>>(), _ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]));
        const string Request = "{\"threadId\":\"g-1\",\"kind\":1,\"beforeMsgId\":\"m-9\",\"beforeTsMs\":1800000000000}";
        ConnectorCommandRecord first = this.Command(ConnectorCommandKind.LoadOlderHistory, Request);
        ConnectorCommandRecord second = this.Command(ConnectorCommandKind.LoadOlderHistory, Request);
        ConnectorCommandPump processor = this.Processor(first, second);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await this.TimeOutAsync(processor.WhenIdleAsync()).ConfigureAwait(true);
        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await processor.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Contains("provider_error", Assert.Single(this.Writes(first.Id)).Json, StringComparison.Ordinal);
        Assert.Equal(ConnectorCommandState.Succeeded, Assert.Single(this.Writes(second.Id)).State);
    }

    [Fact]
    public async Task GroupDirectory_WithoutAnAnswer_FreesItsEntry_AndRefreshesAfterTheBackoff()
    {
        _ = _api.GetAllGroupsAsync(default!, default)
            .ReturnsForAnyArgs(
                _ => this.Never<IReadOnlyList<ZaloGroupInfo>>(),
                _ => Task.FromResult<IReadOnlyList<ZaloGroupInfo>>([new ZaloGroupInfo("g-1", "Group", null, 3, "o")]));
        using ZaloGroupDirectory directory = new(_api, _time, NullLogger.Instance);
        ZaloSession session = TestData.Session(TestData.Material());

        Task<ZaloGroupMeta?> first = directory.GetAsync(_account, "g-1", session, CancellationToken.None);
        await this.TimeOutAsync(first).ConfigureAwait(true);
        Assert.Null(await first.ConfigureAwait(true));
        _time.Advance(ZaloGroupDirectory.FailureBackoff);
        ZaloGroupMeta? again = await directory.GetAsync(_account, "g-1", session, CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(3, again?.MemberCount);
    }

    [Fact]
    public async Task AvatarRefresher_WithoutAnAnswer_FreesItsSlot_AndTheContactIsCheckedAgain()
    {
        IContactAvatarStore avatars = Substitute.For<IContactAvatarStore>();
        _ = avatars.GetContactAvatarStateAsync(default, default, default!, default).ReturnsForAnyArgs(new ContactAvatarState(Guid.CreateVersion7(), null));
        _ = _api.GetUserProfileAsync(default!, default!, default)
            .ReturnsForAnyArgs(_ => this.Never<ZaloUserProfile>(), _ => Task.FromResult(new ZaloUserProfile("peer-1", "Peer", string.Empty)));
        using GuardedMediaDownloader downloader = new([".zadn.vn"], 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType);
        using ZaloMediaRehoster rehoster = new(new MediaRehoster(downloader, new FakeBlobStore(), Substitute.For<IMediaObjectStore>(), _time, NullLogger.Instance));
        ZaloAvatarRefresher refresher = new(avatars, _api, rehoster, _time, NullLogger.Instance);
        ZaloAvatarRefresher.AvatarJob job = ZaloAvatarRefresher.AvatarJob.ForContact(_organization, _account, "peer-1", TestData.Session(TestData.Material()));

        Task<string> first = refresher.ProcessAsync(job, CancellationToken.None);
        await this.TimeOutAsync(first).ConfigureAwait(true);
        Assert.Equal("failed (provider)", await first.ConfigureAwait(true));

        _time.Advance(TimeSpan.FromDays(8));
        Assert.True(refresher.Enqueue(_organization, _account, "peer-1", job.Session!));
        Assert.Equal("no_avatar", await refresher.ProcessAsync(job, CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true));
    }

    [Fact]
    public async Task SessionLogin_WithoutAnAnswer_DegradesTheAccount_AndEndsTheRuntime()
    {
        _ = _api.LoginWithSessionAsync(default!, default, default).ReturnsForAnyArgs(_ => this.Never<ZaloSession>());
        ZaloAccountRuntime runtime = this.Runtime();
        await using (runtime.ConfigureAwait(true))
        {
            try
            {
                runtime.Start();
                await this.TimeOutAsync(runtime.Completion).ConfigureAwait(true);
            }
            finally
            {
                this.ReleaseAll();
            }
        }

        _ = _accounts.Received(1).SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.Degraded, "connect_failed", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Listener_ThatIgnoresItsStop_DoesNotHoldTheStop()
    {
        _ = _api.LoginWithSessionAsync(default!, default, default).ReturnsForAnyArgs(TestData.Session(TestData.Material()));
        TaskCompletionSource listener = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _client.RunWithReconnectAsync(default!, default, default).ReturnsForAnyArgs(listener.Task);
        ZaloAccountRuntime runtime = this.Runtime();
        await using (runtime.ConfigureAwait(true))
        {
            try
            {
                runtime.Start();
                await TestData.WaitForAsync(() => this.Calls(nameof(IZaloClient.RunWithReconnectAsync)) == 1).ConfigureAwait(true);

                Task stop = runtime.StopAsync();

                // The stop is signalled on another thread, so the clock moves until the limit it starts has passed.
                await TestData.WaitForAsync(() =>
                {
                    _time.Advance(TimeSpan.FromSeconds(11));
                    return stop.IsCompleted;
                }).ConfigureAwait(true);
                await stop.ConfigureAwait(true);
            }
            finally
            {
                _ = listener.TrySetResult();
            }
        }
    }

    [Theory]
    [InlineData(true, "listener_unavailable")]
    [InlineData(false, "uid_in_use")]
    public async Task RefusedReconnect_NamesItsReason(bool stillStopping, string reason)
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account, ChannelAccountState.Degraded));
        IZaloRuntimeController runtimes = Substitute.For<IZaloRuntimeController>();
        _ = runtimes.IsAwaitingListenerEnd(_account).Returns(stillStopping);
        ZaloAccountCommandHandler handler = new(
            _accounts, runtimes, new ZaloAccountAuditor(null, _time, NullLogger.Instance), new ZaloCommandResultWriter(_commands, NullLogger.Instance));
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.ReconnectAccount, "{}");

        await handler.ReconnectAsync(command, CancellationToken.None).ConfigureAwait(true);

        Assert.Contains(reason, Assert.Single(this.Writes(command.Id)).Json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackfillCall_WithoutAnAnswer_EndsThePass_IsNotRepeated_AndTheNextPassRuns(bool groupCall)
    {
        _ = _api.LoginWithSessionAsync(default!, default, default).ReturnsForAnyArgs(TestData.Session(TestData.Material()));
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _client.RunWithReconnectAsync(default!, default, default).ReturnsForAnyArgs(release.Task);
        _ = _client.GetLastMessagesAsync(default!, default, default)
            .ReturnsForAnyArgs(_ => groupCall ? Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]) : this.Never<IReadOnlyList<ZaloHistoryMessage>>());
        _ = _client.GetGroupHistoryAsync(default!, default!, default, default)
            .ReturnsForAnyArgs(_ => this.Never<IReadOnlyList<ZaloHistoryMessage>>());
        ZaloAccountRuntime runtime = this.Runtime(backfill: !groupCall);
        await using (runtime.ConfigureAwait(true))
        {
            try
            {
                runtime.Start();
                await TestData.WaitForAsync(() => this.Calls(nameof(IZaloClient.RunWithReconnectAsync)) == 1).ConfigureAwait(true);
                if (groupCall)
                {
                    // Messages are handled in order: once the second one is stored, the group of the first is noted.
                    this.Receive(TestData.Message("in-group", ZaloThreadType.Group));
                    this.Receive(TestData.Message("after") with { ThreadId = "thread-2" });
                    await TestData.WaitForAsync(() => _inbound.ReceivedCalls().Count() == 2).ConfigureAwait(true);
                    this.Reconnect();
                }
                else
                {
                    // The login backfill starts with the first connection.
                    _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Connected, null));
                }

                string hung = groupCall ? nameof(IZaloClient.GetGroupHistoryAsync) : nameof(IZaloClient.GetLastMessagesAsync);
                await _called.Task.WaitAsync(s_wait).ConfigureAwait(true);
                _time.Advance(s_pastTheLimit);
                _time.Advance(ZaloBackfillPolicy.TransientRetryDelay);
                Assert.Equal(1, this.Calls(hung));

                // The pass slot is free again: the next reconnect edge starts another one.
                await TestData.WaitForAsync(() =>
                {
                    this.Reconnect();
                    return this.Calls(hung) == 2;
                }).ConfigureAwait(true);

                // The account stops while that call still has no answer, and the call is not made again.
                _ = release.TrySetResult();
                await runtime.StopAsync().WaitAsync(s_wait).ConfigureAwait(true);
                Assert.Equal(2, this.Calls(hung));
            }
            finally
            {
                // The listener first: a disposal waits for it on the fake clock, which nothing advances any more.
                _ = release.TrySetResult();
                this.ReleaseAll();
            }
        }
    }

    // A runtime that goes on after a release calls again while the release still runs, as the backfill pass above can.
    [Fact]
    public async Task ReleaseAll_WithACallMadeDuringTheRelease_Ends()
    {
        Task<bool> first = this.Never<bool>();
        Task<Task<bool>> next = first.ContinueWith(
            _ => this.Never<bool>(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        this.ReleaseAll();

        Assert.True(first.IsCanceled);
        _ = await next.WaitAsync(s_wait).ConfigureAwait(true);
    }

    private void Receive(ZaloMessageEvent message)
        => _client.MessageReceived += Raise.Event<EventHandler<ZaloMessageEvent>>(_client, message);

    private void Reconnect()
    {
        _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Disconnected, null));
        _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Connected, null));
    }

    private int Calls(string method) => _client.ReceivedCalls().Count(c => c.GetMethodInfo().Name == method);

    // A call that never answers and ignores its token; it reports that it was made.
    private Task<T> Never<T>()
    {
        TaskCompletionSource<T> pending = new();
        _release.Enqueue(() => pending.TrySetCanceled());
        _ = _called.TrySetResult();
        return pending.Task;
    }

    // Ends the pending doubles, so that a runtime without limits fails its test instead of hanging its disposal.
    private void ReleaseAll()
    {
        foreach (Action release in _release)
        {
            release();
        }
    }

    // Once the call was made its timer exists, so the clock can be moved past the limit.
    private async Task TimeOutAsync(Task pending)
    {
        await _called.Task.WaitAsync(s_wait).ConfigureAwait(false);
        _time.Advance(s_pastTheLimit);
        await pending.WaitAsync(s_wait).ConfigureAwait(false);
    }

    private ZaloAccountRuntime Runtime(bool backfill = false)
        => new(
            new ZaloRuntimeServices(_accounts, _protector, _clients, _api, new ZaloInboundMapper(_inbound, NullLogger.Instance, TestData.Recalls()), _time, NullLogger.Instance),
            _organization,
            _account,
            backfill);

    // Claims hand out one command each, in order.
    private ConnectorCommandPump Processor(ConnectorCommandRecord first, ConnectorCommandRecord second)
    {
        _ = _commands.ClaimConnectorCommandsAsync(default, default, default, default, default)
            .ReturnsForAnyArgs(new ConnectorCommandClaim([first], 0), new ConnectorCommandClaim([second], 0));
        ZaloHistoryCommandHandler history = new(
            _commands, _api, _sessions, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), true, TimeSpan.FromSeconds(30), _time, NullLogger.Instance);
        return TestCommands.Pump(
            _accounts, _commands, Substitute.For<IChannelMessageStateStore>(), _clients, _api, _protector, Substitute.For<IZaloRuntimeController>(), _time, NullLogger.Instance, history, _sessions);
    }

    private ConnectorCommandRecord Command(ConnectorCommandKind kind, string json)
        => TestData.Command(_organization, kind == ConnectorCommandKind.BeginLogin ? null : _account, kind, json, _time.GetUtcNow().AddMinutes(10));

    private List<(ConnectorCommandState State, string Json)> Writes(Guid commandId)
        => [.. _commands.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IConnectorCommandStore.UpdateConnectorCommandAsync) && (Guid)c.GetArguments()[1]! == commandId)
            .Select(static c => ((ConnectorCommandState)c.GetArguments()[2]!, (string)c.GetArguments()[3]!))];
}
