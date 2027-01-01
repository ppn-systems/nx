// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

public sealed class QrLoginFlowTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAHnOcQAAAAABJRU5ErkJggg==";

    private sealed class Harness
    {
        public Harness()
        {
            this.Client = Substitute.For<IChannelAccountSocketClient>();
            _ = this.Client.SubscribeQrLoginUpdated(Arg.Do<Action<QrLoginSnapshot>>(cb => this.Emit = cb))
                .Returns(Substitute.For<IDisposable>());
            _ = this.Client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, this.LoginId)));
            _ = this.Client.CancelQrLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
            _ = this.Client.ListEgressProxiesAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [], true)));
            this.Time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 8, 0, 0, TimeSpan.Zero));
            this.Flow = new QrLoginFlow(() => this.Client, this.Time, () => { this.Reloads++; return Task.CompletedTask; });
        }

        public IChannelAccountSocketClient Client { get; }

        public FakeTimeProvider Time { get; }

        public QrLoginFlow Flow { get; }

        public Guid LoginId { get; set; } = Guid.CreateVersion7();

        public Action<QrLoginSnapshot>? Emit { get; private set; }

        public int Reloads { get; private set; }

        public long ExpiresIn(int seconds) => this.Time.GetUtcNow().AddSeconds(seconds).ToUnixTimeMilliseconds();

        public QrLoginSnapshot Event(QrLoginStatus status, string qr = "", long expires = 0, Guid? loginId = null)
            => new(loginId ?? this.LoginId, status, qr, expires, status == QrLoginStatus.Connected ? "Zalo Shop" : string.Empty);

        public async Task StartAsync()
        {
            this.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
            this.Flow.Acknowledged = true;
            await this.Flow.StartAsync().ConfigureAwait(false);
        }

        public async Task DriveToAsync(QrLoginPhase phase)
        {
            switch (phase)
            {
                case QrLoginPhase.Closed:
                    await this.StartAsync().ConfigureAwait(false);
                    await this.Flow.CloseAsync().ConfigureAwait(false);
                    break;
                case QrLoginPhase.Warning:
                    this.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
                    break;
                case QrLoginPhase.Starting:
                    await this.StartAsync().ConfigureAwait(false);
                    break;
                case QrLoginPhase.Pending:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Pending, Png, this.ExpiresIn(120)));
                    break;
                case QrLoginPhase.Scanned:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Pending, Png, this.ExpiresIn(120)));
                    this.Emit(this.Event(QrLoginStatus.Scanned));
                    break;
                case QrLoginPhase.Connected:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Pending, Png, this.ExpiresIn(120)));
                    this.Emit(this.Event(QrLoginStatus.Connected));
                    break;
                case QrLoginPhase.Expired:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Expired));
                    break;
                case QrLoginPhase.Declined:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Declined));
                    break;
                case QrLoginPhase.Failed:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Failed));
                    break;
                case QrLoginPhase.Cancelled:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Cancelled));
                    break;
                case QrLoginPhase.NoResponse:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Time.Advance(TimeSpan.FromSeconds(20));
                    break;
                case QrLoginPhase.ConnectionLost:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Pending, Png, this.ExpiresIn(120)));
                    this.Flow.OnConnectionReplaced();
                    break;
                case QrLoginPhase.StartingLater:
                    await this.StartAsync().ConfigureAwait(false);
                    this.Emit!(this.Event(QrLoginStatus.Failed) with { Failure = QrLoginFailure.StartingLater });
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(phase));
            }
        }
    }

    [Fact]
    public async Task Start_WithoutAcknowledgement_SendsNothing()
    {
        Harness h = new();
        h.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);

        await h.Flow.StartAsync();

        Assert.Equal(QrLoginPhase.Warning, h.Flow.Phase);
        _ = await h.Client.DidNotReceive().StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_SubscribesBeforeSending()
    {
        Harness h = new();

        await h.StartAsync();

        Received.InOrder(() =>
        {
            _ = h.Client.SubscribeQrLoginUpdated(Arg.Any<Action<QrLoginSnapshot>>());
            _ = h.Client.StartQrLoginAsync(ChannelKind.ZaloPersonal, Guid.Empty, Arg.Any<CancellationToken>());
        });
        Assert.Equal(QrLoginPhase.Starting, h.Flow.Phase);
    }

    [Fact]
    public async Task PendingEvent_SetsDataUriAndCountdown()
    {
        Harness h = new();
        await h.StartAsync();

        h.Emit!(h.Event(QrLoginStatus.Pending, Png, h.ExpiresIn(120)));

        Assert.Equal(QrLoginPhase.Pending, h.Flow.Phase);
        Assert.Equal("data:image/png;base64," + Png, h.Flow.QrDataUri);
        Assert.Equal(120, h.Flow.SecondsLeft);
        h.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(115, h.Flow.SecondsLeft);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\" onerror=\"alert(1)")]
    [InlineData("abc def")]
    [InlineData("<svg/>")]
    public async Task PendingEvent_NonBase64Image_ShowsNoImage(string qr)
    {
        Harness h = new();
        await h.StartAsync();

        h.Emit!(h.Event(QrLoginStatus.Pending, qr, h.ExpiresIn(120)));

        Assert.Equal(QrLoginPhase.Pending, h.Flow.Phase);
        Assert.Null(h.Flow.QrDataUri);
    }

    [Fact]
    public async Task ScannedEvent_ClearsQr()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Pending);
        Assert.NotNull(h.Flow.QrDataUri);

        h.Emit!(h.Event(QrLoginStatus.Scanned));

        Assert.Equal(QrLoginPhase.Scanned, h.Flow.Phase);
        Assert.Null(h.Flow.QrDataUri);
    }

    [Fact]
    public async Task ConnectedEvent_ClearsQrAndReloadsList()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Pending);

        h.Emit!(h.Event(QrLoginStatus.Connected));

        Assert.Equal(QrLoginPhase.Connected, h.Flow.Phase);
        Assert.Null(h.Flow.QrDataUri);
        Assert.Equal("Zalo Shop", h.Flow.ConnectedName);
        Assert.Equal(1, h.Reloads);
    }

    [Fact]
    public async Task EventForAnotherLoginId_IsIgnored()
    {
        Harness h = new();
        await h.StartAsync();

        h.Emit!(h.Event(QrLoginStatus.Pending, Png, h.ExpiresIn(120), Guid.CreateVersion7()));
        h.Emit(h.Event(QrLoginStatus.Connected, loginId: Guid.CreateVersion7()));

        Assert.Equal(QrLoginPhase.Starting, h.Flow.Phase);
        Assert.Null(h.Flow.QrDataUri);
        Assert.Equal(0, h.Reloads);
    }

    [Fact]
    public async Task EventBeforeReply_IsAppliedAfterReply()
    {
        Harness h = new();
        TaskCompletionSource<StartQrLoginOutcome> reply = new();
        _ = h.Client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(reply.Task);
        h.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        h.Flow.Acknowledged = true;
        Task start = h.Flow.StartAsync();

        h.Emit!(h.Event(QrLoginStatus.Pending, Png, h.ExpiresIn(120)));
        h.Emit(h.Event(QrLoginStatus.Pending, Png, h.ExpiresIn(100), Guid.CreateVersion7()));
        Assert.Equal(QrLoginPhase.Starting, h.Flow.Phase);
        reply.SetResult(new StartQrLoginOutcome(OpStatus.Ok, h.LoginId));
        await start.ConfigureAwait(true);

        Assert.Equal(QrLoginPhase.Pending, h.Flow.Phase);
        Assert.NotNull(h.Flow.QrDataUri);
        Assert.Equal(120, h.Flow.SecondsLeft);
    }

    [Fact]
    public async Task Countdown_ReachingZero_ExpiresAndClearsQr()
    {
        Harness h = new();
        await h.StartAsync();
        h.Emit!(h.Event(QrLoginStatus.Pending, Png, h.ExpiresIn(3)));

        h.Time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal(QrLoginPhase.Expired, h.Flow.Phase);
        Assert.Null(h.Flow.QrDataUri);
        Assert.Equal(0, h.Flow.SecondsLeft);
    }

    [Fact]
    public async Task NoEventFor20Seconds_BecomesNoResponse()
    {
        Harness h = new();
        await h.StartAsync();

        h.Time.Advance(TimeSpan.FromSeconds(19));
        Assert.Equal(QrLoginPhase.Starting, h.Flow.Phase);
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(QrLoginPhase.NoResponse, h.Flow.Phase);
    }

    [Fact]
    public async Task Retry_CancelsUnfinishedLoginThenStartsNew()
    {
        Harness h = new();
        Guid first = h.LoginId;
        await h.DriveToAsync(QrLoginPhase.NoResponse);
        Guid second = Guid.CreateVersion7();
        h.LoginId = second;

        await h.Flow.RetryAsync();

        string[] calls = [.. h.Client.ReceivedCalls().Select(static c => c.GetMethodInfo().Name)];
        int cancelAt = Array.IndexOf(calls, nameof(IChannelAccountSocketClient.CancelQrLoginAsync));
        int lastStartAt = Array.LastIndexOf(calls, nameof(IChannelAccountSocketClient.StartQrLoginAsync));
        Assert.True(cancelAt >= 0 && cancelAt < lastStartAt);
        _ = await h.Client.Received(1).CancelQrLoginAsync(first, Arg.Any<CancellationToken>());
        Assert.Equal(QrLoginPhase.Starting, h.Flow.Phase);
        Assert.Equal(second, h.Flow.LoginId);
        Assert.True(h.Flow.Acknowledged);
    }

    [Fact]
    public async Task Retry_AfterServerTerminalStatus_DoesNotCancel()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Declined);

        await h.Flow.RetryAsync();

        _ = await h.Client.DidNotReceive().CancelQrLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Close_WhilePending_SendsCancelAndClearsQr()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Pending);

        await h.Flow.CloseAsync();
        await h.Flow.CloseAsync();

        _ = await h.Client.Received(1).CancelQrLoginAsync(h.LoginId, Arg.Any<CancellationToken>());
        Assert.Equal(QrLoginPhase.Closed, h.Flow.Phase);
        Assert.Null(h.Flow.QrDataUri);
        Assert.Equal(Guid.Empty, h.Flow.LoginId);
    }

    [Fact]
    public async Task NavigatingAway_CancelsOnceAndStopsTheTick()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Pending);
        int changes = 0;
        h.Flow.Changed += () => changes++;

        await h.Flow.CloseAsync();
        int afterClose = changes;
        h.Time.Advance(TimeSpan.FromSeconds(30));

        _ = await h.Client.Received(1).CancelQrLoginAsync(h.LoginId, Arg.Any<CancellationToken>());
        Assert.Equal(afterClose, changes);
        Assert.Equal(QrLoginPhase.Closed, h.Flow.Phase);
        Assert.Equal(0, h.Flow.SecondsLeft);
    }

    [Fact]
    public async Task ConnectionReplaced_WhilePending_BecomesConnectionLostWithoutQr()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Pending);

        h.Flow.OnConnectionReplaced();

        Assert.Equal(QrLoginPhase.ConnectionLost, h.Flow.Phase);
        Assert.Null(h.Flow.QrDataUri);
    }

    [Fact]
    public async Task Start_Forbidden_IsFailedWithForbiddenKey()
    {
        Harness h = new();
        _ = h.Client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new StartQrLoginOutcome(OpStatus.Forbidden, Guid.Empty)));

        await h.StartAsync();

        Assert.Equal(QrLoginPhase.Failed, h.Flow.Phase);
        Assert.Equal("Error_Forbidden", h.Flow.ErrorKey);
    }

    [Fact]
    public async Task AccountMismatchEvent_IsFailedWithMismatchKey()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Pending);

        h.Emit!(h.Event(QrLoginStatus.AccountMismatch));

        Assert.Equal(QrLoginPhase.Failed, h.Flow.Phase);
        Assert.Equal("Channels_Login_AccountMismatch", h.Flow.ErrorKey);
        Assert.Null(h.Flow.QrDataUri);
    }

    [Fact]
    public async Task Relogin_SendsTheAccountId()
    {
        Harness h = new();
        Guid account = Guid.CreateVersion7();
        h.Flow.Open(ChannelKind.ZaloPersonal, account, "Zalo Shop");
        h.Flow.Acknowledged = true;

        await h.Flow.StartAsync();

        _ = await h.Client.Received(1).StartQrLoginAsync(ChannelKind.ZaloPersonal, account, Arg.Any<CancellationToken>());
        Assert.Equal(account, h.Flow.TargetAccountId);
    }

    [Fact]
    public async Task Start_TransportFailure_IsFailedWithNetworkKey()
    {
        Harness h = new();
        _ = h.Client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<Task<StartQrLoginOutcome>>(_ => throw new TimeoutException());

        await h.StartAsync();

        Assert.Equal(QrLoginPhase.Failed, h.Flow.Phase);
        Assert.Equal(ScreenErrors.Network, h.Flow.ErrorKey);
    }

    [Fact]
    public async Task CloseAsync_WhileScanned_CancelsThenReloadsOnce()
    {
        Harness h = new();
        await h.DriveToAsync(QrLoginPhase.Scanned);

        await h.Flow.CloseAsync();

        _ = await h.Client.Received(1).CancelQrLoginAsync(h.LoginId, Arg.Any<CancellationToken>());
        Assert.Equal(1, h.Reloads);
        Assert.Equal(QrLoginPhase.Closed, h.Flow.Phase);
    }

    [Fact]
    public async Task CloseAsync_BeforeAnyLogin_DoesNotReload()
    {
        Harness h = new();
        h.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);

        await h.Flow.CloseAsync();

        _ = await h.Client.DidNotReceive().CancelQrLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.Equal(0, h.Reloads);
    }

    [Fact]
    public async Task StartReplyAfterClose_Ok_CancelsThenReloadsOnce()
    {
        Harness h = new();
        TaskCompletionSource<StartQrLoginOutcome> reply = new();
        _ = h.Client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(reply.Task);
        h.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        h.Flow.Acknowledged = true;
        Task start = h.Flow.StartAsync();

        await h.Flow.CloseAsync();
        Assert.Equal(0, h.Reloads);
        reply.SetResult(new StartQrLoginOutcome(OpStatus.Ok, h.LoginId));
        await start.ConfigureAwait(true);

        _ = await h.Client.Received(1).CancelQrLoginAsync(h.LoginId, Arg.Any<CancellationToken>());
        Assert.Equal(1, h.Reloads);
    }

    [Fact]
    public async Task Close_BeforeReply_CancelsTheLoginWhenTheReplyArrives()
    {
        Harness h = new();
        TaskCompletionSource<StartQrLoginOutcome> reply = new();
        _ = h.Client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(reply.Task);
        h.Flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        h.Flow.Acknowledged = true;
        Task start = h.Flow.StartAsync();

        await h.Flow.CloseAsync();
        reply.SetResult(new StartQrLoginOutcome(OpStatus.Ok, h.LoginId));
        await start.ConfigureAwait(true);

        _ = await h.Client.Received(1).CancelQrLoginAsync(h.LoginId, Arg.Any<CancellationToken>());
        Assert.Equal(QrLoginPhase.Closed, h.Flow.Phase);
    }

    [Theory]
    [InlineData(QrLoginPhase.Closed)]
    [InlineData(QrLoginPhase.Warning)]
    [InlineData(QrLoginPhase.Starting)]
    [InlineData(QrLoginPhase.Pending)]
    [InlineData(QrLoginPhase.Scanned)]
    [InlineData(QrLoginPhase.Connected)]
    [InlineData(QrLoginPhase.Expired)]
    [InlineData(QrLoginPhase.Declined)]
    [InlineData(QrLoginPhase.Failed)]
    [InlineData(QrLoginPhase.Cancelled)]
    [InlineData(QrLoginPhase.NoResponse)]
    [InlineData(QrLoginPhase.ConnectionLost)]
    public async Task EveryPhaseExceptPending_HasNoQr(QrLoginPhase phase)
    {
        Harness h = new();

        await h.DriveToAsync(phase);

        Assert.Equal(phase, h.Flow.Phase);
        if (phase == QrLoginPhase.Pending)
        {
            Assert.NotNull(h.Flow.QrDataUri);
        }
        else
        {
            Assert.Null(h.Flow.QrDataUri);
        }
    }
}
