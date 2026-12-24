// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Exceptions;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform;
using Nx.Shell.Services.Connection;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Nx.Socket.Sessions;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Services;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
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

    private static NetworkException Mismatch() => new("SessionChallenge proof is invalid. Possible Man-in-the-Middle attack.");

    private static async Task RunAsync(Func<Fixture, Task> test)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                Fixture fixture = new();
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
        private readonly SessionLifecycle _lifecycle;
        private readonly SessionVaultEntry _entry;
        private readonly InMemorySessionTokenVault _vault = new();
        private readonly AppShellViewModel _shell;
        private readonly Window _window;
        private readonly WorkspaceView _view;
        private readonly SocketWorkspaceSession _session;
        private int _connects;

        public Fixture()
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
                    Server.Silent => Task.FromException<WireHelloOutcome>(new IOException("refused")),
                    _ => Task.FromException<WireHelloOutcome>(new IOException("refused")),
                };
            });
            _ = this.Socket.DeviceSessions.SubscribeSessionRevoked(Arg.Any<Action<SessionRevokeReason>>()).Returns(Substitute.For<IDisposable>());
            _ = this.Socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(new SessionAuthOutcome(OpStatus.Ok, IdentityAuthFailure.None, "rotated-token", organization, member, Guid.CreateVersion7(), "Tôi", ["member"], [], false));

            SessionVaultKey key = SessionVaultKey.Create(s_serverKey, "acme", member);
            SessionServer server = new(s_serverKey, "chat.example.test:443", "wss://chat.example.test/ws/");
            _entry = new SessionVaultEntry(key, server.HostKey, server.WebSocketUrl, organization, "Tôi", "me@example.test", "stored-token", 1);
            _lifecycle = new SessionLifecycle(new SocketSessionTransport(this.Socket), _vault, server, _time, () => 0.5);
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
            _ = ((ISessionRestoreGateway)gateway).RestoreLastSessionAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IWorkspaceSession?>(_session));
            _shell = ShowcaseShellFactory.Create(new UIDispatcher(), _time, startInWorkspace: false, connectionGateway: gateway, localization: this.Loc);
            _view = new WorkspaceView { DataContext = _shell };
            _window = HeadlessWindows.Track(new Window { Width = 1200, Height = 800, Content = _view });
        }

        public ISocketSession Socket { get; }

        public LocalizationService Loc { get; } = new() { Locale = AppLocale.Vietnamese };

        public Server Answers { get; set; }

        public List<WorkspaceConnectionState> States { get; } = [];

        public async Task ResumeAsync(WorkspaceConnectionState expected)
        {
            await _vault.WriteAsync(_entry).ConfigureAwait(true);
            _window.Show();
            _session.ConnectionStateChanged += state => Dispatcher.UIThread.Post(() => this.States.Add(state));

            // In the order of the gateway: the session resumes, then the shell shows it.
            _lifecycle.Resume(_entry);
            await _shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await this.UntilAsync(() => Volatile.Read(ref _connects) == 1 && _session.ConnectionState == expected).ConfigureAwait(true);
        }

        /// <summary>Lets the backoff end and waits for the attempt that follows.</summary>
        public async Task NextAttemptAsync(WorkspaceConnectionState? expected = null)
        {
            int next = Volatile.Read(ref _connects) + 1;
            await this.UntilAsync(() =>
            {
                if (Volatile.Read(ref _connects) >= next)
                {
                    return expected is null || _session.ConnectionState == expected;
                }

                _time.Advance(ReconnectBackoff.MaxDelay);
                return false;
            }).ConfigureAwait(true);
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

        public async ValueTask DisposeAsync()
        {
            _window.Close();
            await _shell.DisposeAsync().ConfigureAwait(true);
            await _session.DisposeAsync().ConfigureAwait(true);
        }

        private async Task UntilAsync(Func<bool> condition)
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
