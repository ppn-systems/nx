// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nalix.Abstractions.Exceptions;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Announcements;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform;
using Nx.Shell.Services.Connection;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Organizations;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Sessions;
using Nx.Socket.Tests;
using Nx.Socket.Trust;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Connection;

/// <summary>
/// A signed-in or restored account whose server no longer proves the pinned key, from the socket through the session of
/// <c>Nx.Shell</c> to the banner on screen.
/// </summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The workspace session owns the store and the lifecycle; the fixture disposes it.")]
public sealed class ServerKeyChangedHeadlessTests
{
    private const string Vietnamese = "Thông tin nhận diện của máy chủ 'chat.example.test' đã thay đổi so với lần kết nối trước. Để bảo vệ tài khoản của bạn, kết nối đã tạm dừng. Vui lòng liên hệ quản trị viên tổ chức.";
    private const string English = "The security identity of 'chat.example.test' has changed since your last connection. To protect your account, the connection was stopped. Please contact your organization administrator.";

    private static readonly string s_serverKey = new('a', 64);
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    private enum Server
    {
        Silent,
        Impostor,
        ProvedThenTimedOut,
        Right,
    }

    [Fact]
    public Task ARestoredAccount_SaysSoUntilTheRightServerAnswers()
        => RunAsync(async fixture =>
        {
            fixture.Answers = Server.Impostor;
            await fixture.ResumeAsync(WorkspaceConnectionState.ServerKeyChanged).ConfigureAwait(true);

            fixture.AssertBanner("ServerKeyChangedBanner");
            Assert.Equal("Không thể xác minh an toàn máy chủ", fixture.Text("ServerKeyChangedTitle"));
            Assert.Equal(Vietnamese, fixture.Text("ServerKeyChangedMessage"));

            fixture.Loc.Locale = AppLocale.English;
            fixture.Run();
            Assert.Equal("Server security verification failed", fixture.Text("ServerKeyChangedTitle"));
            Assert.Equal(English, fixture.Text("ServerKeyChangedMessage"));

            // A network failure proves nothing: the message stays.
            fixture.Answers = Server.Silent;
            await fixture.NextAttemptAsync().ConfigureAwait(true);
            await fixture.NextAttemptAsync().ConfigureAwait(true);
            fixture.AssertBanner("ServerKeyChangedBanner");
            Assert.Equal([WorkspaceConnectionState.Reconnecting, WorkspaceConnectionState.ServerKeyChanged], fixture.States);
            _ = await fixture.Socket.DeviceSessions.DidNotReceive()
                .AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            fixture.Answers = Server.Right;
            await fixture.NextAttemptAsync(WorkspaceConnectionState.Connected).ConfigureAwait(true);
            fixture.AssertBanner(null);
        });

    [Fact]
    public Task AServerThatDoesNotAnswer_SaysReconnecting()
        => RunAsync(async fixture =>
        {
            fixture.Answers = Server.Silent;
            await fixture.ResumeAsync(WorkspaceConnectionState.Reconnecting).ConfigureAwait(true);
            await fixture.NextAttemptAsync().ConfigureAwait(true);

            fixture.AssertBanner("ReconnectingBanner");
        });

    [Fact]
    public Task ARestoredAccount_SendsNothingButTheHandshake_ToAServerThatStallsIt()
    {
        StalledServer server = new();
        return RunAsync(
            async fixture =>
            {
                using (server)
                {
                    await fixture.StartRestoreAsync().ConfigureAwait(true);
                    await fixture.UntilAsync(() => server.Received >= 1).ConfigureAwait(true);

                    // Nobody touches anything; what the shell loads by itself has had time to go out.
                    await fixture.SettleAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(true);
                    Assert.Equal(1, server.Received);
                }
            },
            server);
    }

    [Fact]
    public Task ARestoredAccount_LoadsWhatItCouldNot_OnceConnected()
        => RunAsync(async fixture =>
        {
            fixture.Answers = Server.Silent;
            await fixture.ResumeAsync(WorkspaceConnectionState.Reconnecting).ConfigureAwait(true);

            fixture.Answers = Server.Right;
            await fixture.NextAttemptAsync(WorkspaceConnectionState.Connected).ConfigureAwait(true);
            WorkspaceViewModel workspace = fixture.Workspace;
            await fixture.UntilAsync(() =>
                workspace.ConversationList.Conversations.Any(room => room.Title == "Phòng A")
                && workspace.Contacts.Friends.FriendRows.Count > 0
                && workspace.Announcements.Items.Count == 1).ConfigureAwait(true);

            Assert.False(workspace.Announcements.HasLoadError);
            fixture.AssertBanner(null);
        });

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public Task OnAPhone_TheBannerPushesTheScreenDown_AndEveryButtonStillTakesItsClick(AppLocale locale)
        => RunAsync(async fixture =>
        {
            fixture.Loc.Locale = locale;
            fixture.ResizeToPhone();
            fixture.Answers = Server.Silent;
            await fixture.ResumeAsync(WorkspaceConnectionState.Reconnecting).ConfigureAwait(true);
            fixture.Answers = Server.Right;
            await fixture.NextAttemptAsync(WorkspaceConnectionState.Connected).ConfigureAwait(true);
            WorkspaceViewModel workspace = fixture.Workspace;
            fixture.UseCompactLayout();
            await fixture.UntilAsync(() => workspace.ConversationList.Conversations.Count > 0).ConfigureAwait(true);

            fixture.Answers = Server.Impostor;
            await fixture.NextAttemptAsync(WorkspaceConnectionState.ServerKeyChanged).ConfigureAwait(true);
            fixture.AssertBanner("ServerKeyChangedBanner");
            fixture.AssertAnnounced("ServerKeyChangedTitle", "ServerKeyChangedMessage");

            // The room list, then an open room.
            _ = fixture.AssertNothingCovered();
            workspace.ConversationList.SelectedConversation = workspace.ConversationList.Conversations[0];
            await fixture.UntilAsync(() => workspace.Navigation.IsMobileConversationOpen).ConfigureAwait(true);
            Assert.Contains("MobileBackButton", fixture.AssertNothingCovered());
        });

    [Fact]
    public Task AHelloThatTimesOutBehindTheRightKey_EndsTheKeyMessage()
        => RunAsync(async fixture =>
        {
            fixture.Answers = Server.Impostor;
            await fixture.ResumeAsync(WorkspaceConnectionState.ServerKeyChanged).ConfigureAwait(true);

            fixture.Answers = Server.ProvedThenTimedOut;
            await fixture.NextAttemptAsync(WorkspaceConnectionState.Reconnecting).ConfigureAwait(true);
            fixture.AssertBanner("ReconnectingBanner");
        });

    [Fact]
    public async Task AConnectTheCallerCancelled_IsNotReportedAsAnAnswer()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<WireHelloOutcome>(TimedOutAfterProof()));
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<TimeoutException>(() => new SocketSessionTransport(socket).ConnectAsync(cancelled.Token)).ConfigureAwait(true);
    }

    [Fact]
    public async Task APasswordSignIn_ReportsTheSameOutcomeAsTheProbe_AndSendsNoPassword()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<WireHelloOutcome>(Mismatch()));
        _ = socket.DeviceSessions.SubscribeSessionRevoked(Arg.Any<Action<SessionRevokeReason>>()).Returns(Substitute.For<IDisposable>());
        ServerConnectionGateway gateway = new(Substitute.For<IKnownHostStore>(), (_, _) => socket, new FakeTimeProvider());

        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(
            new PinnedServerEndpoint { HostKey = "chat.example.test:443", WebSocketUrl = "wss://chat.example.test/ws/", ServerPublicKeyHex = s_serverKey },
            "acme",
            "me@example.test",
            "pw").ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(ServerProbeStatus.HostKeyMismatch, outcome.Connection);
        _ = await socket.DeviceSessions.DidNotReceive().SignInWithPasswordAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static ServerIdentityException Mismatch() => new("SessionChallenge proof is invalid. Possible Man-in-the-Middle attack.");

    private static TimeoutException TimedOutAfterProof()
    {
        TimeoutException timedOut = new("No reply to the hello.");
        ServerKeyMismatch.MarkProved(timedOut);
        return timedOut;
    }

    private static async Task RunAsync(Func<Fixture, Task> test, StalledServer? stalled = null)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                Fixture fixture = new(stalled);
                await using (fixture.ConfigureAwait(true))
                {
                    await test(fixture).ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The workspace session disposes the lifecycle.")]
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.Zero));

        // The reconnect loop's own clock. A test moves it as often as a slow machine needs to get one attempt, and on the
        // shell's clock that would pass the 15 minutes after which an account without a connection is closed.
        private readonly FakeTimeProvider _backoffTime = new(new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.Zero));
        private readonly SessionLifecycle _lifecycle;
        private readonly SessionVaultEntry _entry;
        private readonly InMemorySessionTokenVault _vault = new();
        private readonly AppShellViewModel _shell;
        private readonly Window _window;
        private readonly WorkspaceView _view;
        private readonly SocketWorkspaceSession _session;
        private int _connects;

        /// <param name="stalled">Given, the socket is the real one, against this server; without it, a substitute.</param>
        public Fixture(StalledServer? stalled = null)
        {
            Guid organization = Guid.CreateVersion7();
            Guid member = Guid.CreateVersion7();
            this.Socket = Substitute.For<ISocketSession>();
            _ = this.Socket.IsNegotiated.Returns(_ => this.Answers == Server.Right);
            _ = this.Socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(call =>
            {
                _ = Interlocked.Increment(ref _connects);
                return this.Answers switch
                {
                    Server.Right => Task.FromResult(new WireHelloOutcome(WireHelloStatus.Ok, 0)),
                    Server.Impostor => Task.FromException<WireHelloOutcome>(Mismatch()),
                    Server.ProvedThenTimedOut => Task.FromException<WireHelloOutcome>(TimedOutAfterProof()),
                    Server.Silent => Task.FromException<WireHelloOutcome>(new IOException("refused")),
                    _ => Task.FromException<WireHelloOutcome>(new IOException("refused")),
                };
            });
            _ = this.Socket.DeviceSessions.SubscribeSessionRevoked(Arg.Any<Action<SessionRevokeReason>>()).Returns(Substitute.For<IDisposable>());
            _ = this.Socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(new SessionAuthOutcome(OpStatus.Ok, IdentityAuthFailure.None, "rotated-token", organization, member, Guid.CreateVersion7(), "Tôi", [], false));

            _ = this.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.OnceRight(new SyncRoomsOutcome(
                OpStatus.Ok,
                [new ChatRoomSummarySnapshot(Guid.CreateVersion7(), RoomKind.PublicChannel, "Phòng A", string.Empty, Guid.Empty, 0, 2, RoomMemberRole.Member, 0, 0, 0, 0)])));
            _ = this.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.OnceRight(new SyncContactsOutcome(
                OpStatus.Ok, true, [new FriendContactSnapshot(Guid.CreateVersion7(), "Bạn B", "b@example.test", Guid.Empty)], [], [], [])));
            _ = this.Socket.Announcements.ListMyAnnouncementsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.OnceRight<(OpStatus, IReadOnlyList<AnnouncementSnapshot>)>(
                (OpStatus.Ok, [new AnnouncementSnapshot(Guid.CreateVersion7(), "Thông báo C", "Nội dung", AnnouncementLevel.Normal, _time.GetUtcNow(), _time.GetUtcNow().AddDays(1), false)])));

            SessionVaultKey key = SessionVaultKey.Create(s_serverKey, "acme", member);
            SessionServer server = new(s_serverKey, "chat.example.test:443", stalled?.Uri.ToString() ?? "wss://chat.example.test/ws/");
            if (stalled is not null)
            {
                this.Socket = new SocketSession(new SocketSessionOptions { WebSocketUri = stalled.Uri, ServerPublicKeyHex = s_serverKey });
            }
            _entry = new SessionVaultEntry(key, server.HostKey, server.WebSocketUrl, organization, "Tôi", "me@example.test", "stored-token", 1);
            _lifecycle = new SessionLifecycle(new SocketSessionTransport(this.Socket), _vault, server, _backoffTime, () => 0.5);
            _session = new SocketWorkspaceSession(
                new ServerAccountDescriptor
                {
                    ScopeKey = "0123456789abcdef",
                    Server = new PinnedServerEndpoint { HostKey = server.HostKey, WebSocketUrl = server.WebSocketUrl, ServerPublicKeyHex = s_serverKey },
                    OrganizationId = organization,
                    OrganizationName = "acme",
                    OrganizationSlug = "acme",
                    MemberId = member,
                    DisplayName = "Tôi",
                    EffectivePermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                },
                this.Socket,
                this.Loc,
                _time,
                localStore: new InMemoryLocalWorkspaceStore("0123456789abcdef"),
                lifecycle: _lifecycle);
            IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
            ((ISessionRestoreGateway)gateway).HasOneStoredAccount(() => Task.FromResult<IWorkspaceSession?>(_session));
            _shell = FakeWorkspaceShell.Create(new UIDispatcher(), _time, startInWorkspace: false, connectionGateway: gateway, localization: this.Loc);
            _view = new WorkspaceView { DataContext = _shell };
            _window = HeadlessWindows.Track(new Window { Width = 1200, Height = 800, Content = _view });
        }

        public ISocketSession Socket { get; }

        public WorkspaceViewModel Workspace => _shell.ActiveWorkspace!;

        public LocalizationService Loc { get; } = new() { Locale = AppLocale.Vietnamese };

        public Server Answers { get; set; }

        public List<WorkspaceConnectionState> States { get; } = [];

        public async Task ResumeAsync(WorkspaceConnectionState expected)
        {
            await this.StartRestoreAsync().ConfigureAwait(true);
            await this.UntilAsync(() => Volatile.Read(ref _connects) == 1 && this.Shows(expected)).ConfigureAwait(true);
        }

        public async Task StartRestoreAsync()
        {
            await _vault.WriteAsync(_entry).ConfigureAwait(true);
            _window.Show();
            // Taken here, on the UI thread: the state can change on a pool thread.
            Dispatcher ui = Dispatcher.UIThread;
            _session.ConnectionStateChanged += state => ui.Post(() => this.States.Add(state));

            // In the order of the gateway: the session resumes, then the shell shows it.
            _lifecycle.Resume(_entry);
            await _shell.RestoreLastSessionAsync().ConfigureAwait(true);
        }

        public async Task SettleAsync(TimeSpan span)
        {
            long until = Environment.TickCount64 + (long)span.TotalMilliseconds;
            await this.UntilAsync(() => Environment.TickCount64 >= until).ConfigureAwait(true);
        }

        /// <summary>Lets the backoff end and waits for the attempt that follows.</summary>
        public async Task NextAttemptAsync(WorkspaceConnectionState? expected = null)
        {
            int next = Volatile.Read(ref _connects) + 1;
            await this.UntilAsync(() =>
            {
                if (Volatile.Read(ref _connects) >= next)
                {
                    return expected is null || this.Shows(expected.Value);
                }

                _backoffTime.Advance(ReconnectBackoff.MaxDelay);
                return false;
            }).ConfigureAwait(true);
        }

        public void ResizeToPhone()
        {
            _window.Width = 360;
            _window.Height = 740;
        }

        public void UseCompactLayout() => _shell.SetCompactLayout(true);

        public void AssertAnnounced(params string[] names)
            => Assert.All(names, name => Assert.Equal(
                AutomationLiveSetting.Assertive,
                AutomationProperties.GetLiveSetting(_view.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Name == name))));

        /// <summary>Asserts that no button on screen lies under the banner or loses its click, and returns their names.</summary>
        public IReadOnlyList<string> AssertNothingCovered()
        {
            // A hit test reads the last rendered frame, which may still be the one before the banner.
            this.Run();
            _window.CaptureRenderedFrame()?.Dispose();

            Border banner = _view.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "ServerKeyChangedBanner");
            double bottom = banner.TranslatePoint(new Point(0, banner.Bounds.Height), _window)!.Value.Y;
            Button[] buttons = [.. _view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled
                // A phone keeps the closed pane with no width.
                && b.GetSelfAndVisualAncestors().All(v => v.Bounds.Width > 0))];
            List<string> checkedNames = [];
            foreach (Button button in buttons)
            {
                Point center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), _window)!.Value;

                // Only what is on screen: the closed panes of a phone lie beside it.
                if (center.X < 0 || center.X > _window.Width || center.Y < 0 || center.Y > _window.Height)
                {
                    continue;
                }

                Assert.True(button.TranslatePoint(default, _window)!.Value.Y >= bottom, $"'{button.Name}' lies under the banner.");
                Visual? hit = _window.InputHitTest(center) as Visual;
                Assert.True(
                    hit is not null && (hit == button || hit.GetVisualAncestors().Contains(button)),
                    $"'{button.Name}' at {center} is covered by {hit}.");
                checkedNames.Add(button.Name ?? string.Empty);
            }

            Assert.NotEmpty(checkedNames);
            return checkedNames;
        }

        public string Text(string name) => _view.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Name == name).Text!;

        public void AssertBanner(string? shown)
        {
            this.Run();
            string[] banners = ["ReconnectingBanner", "ServerKeyChangedBanner"];
            Assert.Equal(
                banners.Where(name => name == shown),
                banners.Where(name => _view.GetVisualDescendants().OfType<Border>().Single(c => c.Name == name).IsEffectivelyVisible));
        }

        public void Run() => Dispatcher.UIThread.RunJobs();

        private Task<T> OnceRight<T>(T answer)
            => this.Answers == Server.Right ? Task.FromResult(answer) : Task.FromException<T>(new NetworkException("The connection is not negotiated."));

        public async ValueTask DisposeAsync()
        {
            _window.Close();
            await _shell.DisposeAsync().ConfigureAwait(true);
            await _session.DisposeAsync().ConfigureAwait(true);
        }

        // The session says so on a pool thread; the view model hears it a dispatcher turn later.
        private bool Shows(WorkspaceConnectionState state)
            => _session.ConnectionState == state
                && _shell.ActiveWorkspace is { } workspace
                && workspace.IsReconnecting == (state == WorkspaceConnectionState.Reconnecting)
                && workspace.IsServerKeyChanged == (state == WorkspaceConnectionState.ServerKeyChanged);

        public async Task UntilAsync(Func<bool> condition)
        {
            using CancellationTokenSource timeout = new(s_wait);
            while (!condition())
            {
                timeout.Token.ThrowIfCancellationRequested();
                await Task.Yield();
                this.Run();
            }

            this.Run();
        }
    }
}
