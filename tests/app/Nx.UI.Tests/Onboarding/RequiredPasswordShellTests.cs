// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Components.Views.Onboarding;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Localization;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Onboarding;

/// <summary>A temporary password holds the whole app, before the privacy notice and the workspace.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; each shell is disposed by the test.")]
public sealed class RequiredPasswordShellTests
{
    private const string Scope = "0123456789abcdef";
    private const string Temporary = "temporary-password";
    private const string Chosen = "chosen-password";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly PrivacyNoticeGateViewModelTests.MemoryAckStore _acks = new();
    private readonly PrivacyNoticeGateViewModelTests.FakeClient _notice = new() { Status = new PrivacyNoticeStatus(1, 0) };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HoldsBeforeTheWorkspace_ThenThePrivacyNoticeFollowsTheChange(bool offlineRestore)
    {
        Held held = Held.Create(offlineRestore ? WorkspaceConnectionState.Reconnecting : WorkspaceConnectionState.Connected);

        // An acknowledgement on this device does not skip the password.
        if (offlineRestore)
        {
            await _acks.SaveAsync(Scope, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 0)).ConfigureAwait(true);
        }

        AppShellViewModel shell = this.CreateShell(held.Session);
        await using (shell.ConfigureAwait(true))
        {
            if (offlineRestore)
            {
                await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            }
            else
            {
                await SignInAsync(shell).ConfigureAwait(true);
            }

            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Null(shell.ActiveWorkspace);
            Assert.False(shell.PrivacyNotice.IsBlocking);
            _ = held.Session.DidNotReceive().LoadRoomsAsync(Arg.Any<CancellationToken>());
            _ = held.Session.DidNotReceive().LoadCachedRoomsAsync(Arg.Any<CancellationToken>());
            _ = held.Session.DidNotReceive().LoadContactsAsync(Arg.Any<CancellationToken>());

            Fill(shell, Chosen);
            await shell.RequiredPassword.Form.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(shell.RequiredPassword.IsBlocking);
            if (!offlineRestore)
            {
                Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
                Assert.Null(shell.ActiveWorkspace);
                shell.PrivacyNotice.IsAcceptChecked = true;
                await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            Assert.Equal(Scope, shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [Fact]
    public async Task ARestoreThatLearnsThePasswordWasChanged_ReleasesTheScreen()
    {
        Held held = Held.Create(WorkspaceConnectionState.Reconnecting);
        await _acks.SaveAsync(Scope, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 0)).ConfigureAwait(true);
        AppShellViewModel shell = this.CreateShell(held.Session);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.True(shell.RequiredPassword.IsBlocking);

            held.EndRequirement();

            Assert.False(shell.RequiredPassword.IsBlocking);
            Assert.Equal(Scope, shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [Fact]
    public async Task SignOutFromTheScreen_ReleasesTheSessionOnce()
    {
        Held held = Held.Create(WorkspaceConnectionState.Connected);
        AppShellViewModel shell = this.CreateShell(held.Session);
        await using (shell.ConfigureAwait(true))
        {
            await SignInAsync(shell).ConfigureAwait(true);

            shell.RequiredPassword.SignOutCommand.Execute(null);
            shell.RequiredPassword.SignOutCommand.Execute(null);
            await held.Disposed.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.False(shell.RequiredPassword.IsBlocking);
            Assert.Null(shell.ActiveWorkspace);
        }

        Assert.Equal(1, held.Disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASessionThatEnds_LeavesTheScreen_AndIsReleasedOnce(bool endedBeforeTheScreen)
    {
        // A session that was already signed out raises nothing more.
        Held held = Held.Create(endedBeforeTheScreen ? WorkspaceConnectionState.SignedOut : WorkspaceConnectionState.Connected);
        AppShellViewModel shell = this.CreateShell(held.Session);
        await using (shell.ConfigureAwait(true))
        {
            await SignInAsync(shell).ConfigureAwait(true);
            if (!endedBeforeTheScreen)
            {
                Assert.True(shell.RequiredPassword.IsBlocking);
                held.EndSession();
            }

            await held.Disposed.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.False(shell.RequiredPassword.IsBlocking);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Null(shell.ActiveWorkspace);
        }

        Assert.Equal(1, held.Disposals);
    }

    [Fact]
    public async Task ANoticeAcceptedForTheSameAccount_DoesNotPassTheScreen()
    {
        Held held = Held.Create(WorkspaceConnectionState.Connected);
        AppShellViewModel shell = this.CreateShell(held.Session);
        await using (shell.ConfigureAwait(true))
        {
            await SignInAsync(shell).ConfigureAwait(true);

            // The background re-check of an open workspace of this account shows its notice over the screen.
            _ = await shell.PrivacyNotice.RecheckAsync(Scope).ConfigureAwait(true);
            shell.PrivacyNotice.IsAcceptChecked = true;
            await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(PrivacyNoticeGateState.Hidden, shell.PrivacyNotice.State);
            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Null(shell.ActiveWorkspace);
        }
    }

    [Fact]
    public async Task TheTemporaryPasswordAsTheNewOne_IsNamedAndNotSent()
    {
        Held held = Held.Create(WorkspaceConnectionState.Connected);
        AppShellViewModel shell = this.CreateShell(held.Session);
        await using (shell.ConfigureAwait(true))
        {
            await SignInAsync(shell).ConfigureAwait(true);

            Fill(shell, Temporary);
            await shell.RequiredPassword.Form.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(shell.L.RequiredPasswordSameError, shell.RequiredPassword.Form.PasswordChangeFeedback);
            Assert.True(shell.RequiredPassword.IsBlocking);
            _ = ((IAccountWorkspaceSession)held.Session).DidNotReceiveWithAnyArgs().ChangeOwnPasswordAsync(string.Empty, string.Empty);
        }
    }

    [Fact]
    public async Task ARateLimitedChange_IsSaidOnTheScreen()
    {
        Held held = Held.Create(WorkspaceConnectionState.Connected);
        _ = ((IAccountWorkspaceSession)held.Session)
            .ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.RateLimited, 0)));
        AppShellViewModel shell = this.CreateShell(held.Session);
        await using (shell.ConfigureAwait(true))
        {
            await SignInAsync(shell).ConfigureAwait(true);

            Fill(shell, Chosen);
            await shell.RequiredPassword.Form.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(shell.L.SettingsPasswordChangeFailedError, shell.RequiredPassword.Form.PasswordChangeFeedback);
            Assert.True(shell.RequiredPassword.IsBlocking);
        }
    }

    [Fact]
    public async Task TheScreen_IsShownAndEscapeDoesNotCloseIt()
    {
        Held held = Held.Create(WorkspaceConnectionState.Connected);
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell(held.Session);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = 1000, Height = 800, Content = view });
                    window.Show();
                    await SignInAsync(shell).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    RequiredPasswordView screen = view.GetLogicalDescendants().OfType<RequiredPasswordView>().Single();
                    Assert.True(screen.IsVisible);
                    Visual focused = Assert.IsType<Visual>(window.FocusManager!.GetFocusedElement(), exactMatch: false);
                    Assert.True(screen.IsVisualAncestorOf(focused));

                    for (int i = 0; i < 10; i++)
                    {
                        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                        Dispatcher.UIThread.RunJobs();
                        focused = Assert.IsType<Visual>(window.FocusManager!.GetFocusedElement(), exactMatch: false);
                        Assert.True(screen.IsVisualAncestorOf(focused));
                    }

                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    Dispatcher.UIThread.RunJobs();

                    Assert.True(shell.RequiredPassword.IsBlocking);

                    Fill(shell, "Another-password-2");
                    TextBox last = screen.GetVisualDescendants().OfType<TextBox>().Last();
                    _ = last.Focus();
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(shell.RequiredPassword.IsBlocking);
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task SystemBack_IsLeftToTheSystem_AndChangesNothingBehindTheScreen()
    {
        Held held = Held.Create(WorkspaceConnectionState.Connected);
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell(held.Session);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 800, Content = view });
                    try
                    {
                        window.Show();
                        await SignInAsync(shell).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(shell.RequiredPassword.IsBlocking);

                        // The server screen under the gate has a step of its own to go back.
                        Assert.True(shell.IsShowingChooseServer && shell.ChooseServer.HasPinnedServer);
                        RoutedEventArgs back = new(TopLevel.BackRequestedEvent);
                        window.RaiseEvent(back);

                        Assert.False(back.Handled);
                        Assert.True(shell.ChooseServer.HasPinnedServer);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static void Fill(AppShellViewModel shell, string newPassword)
    {
        shell.RequiredPassword.Form.CurrentPasswordInput = Temporary;
        shell.RequiredPassword.Form.NewPasswordInput = newPassword;
        shell.RequiredPassword.Form.ConfirmNewPasswordInput = newPassword;
    }

    private static async Task SignInAsync(AppShellViewModel shell)
    {
        shell.ChooseServer.ServerUrlInput = "chat.example.test";
        await shell.ChooseServer.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        shell.ChooseServer.OrganizationSlugInput = "organization";
        shell.ChooseServer.EmailInput = "member@example.test";
        shell.ChooseServer.PasswordInput = Temporary;
        await shell.ChooseServer.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private AppShellViewModel CreateShell(IWorkspaceSession session)
    {
        PinnedServerEndpoint server = new()
        {
            HostKey = "chat.example.test:443",
            WebSocketUrl = "wss://chat.example.test/ws/",
            ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
        };
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        _ = gateway.ProbeServerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerConnectionOutcome(true, ServerProbeStatus.TrustedPinned, server, null)));
        _ = gateway.SignInWithPasswordAsync(server, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new PasswordSignInOutcome(true, IdentityAuthFailure.None, session)));
        ((ISessionRestoreGateway)gateway).HasOneStoredAccount(() => Task.FromResult<IWorkspaceSession?>(session));
        return new(
            new FakeSynchronousUIDispatcher(),
            gateway,
            new LocalizationService(),
            new FakeUserPreferencesStore(),
            new FakeStorageUsageService(_time),
            new FakeStartupRegistrationService(),
            new FakeNotificationSoundPlayer(),
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService(),
            _time,
            privacyAckStore: _acks,
            privacyNoticeClients: new PrivacyNoticeGateViewModelTests.Source(_notice));
    }

    /// <summary>A session that must change its password, counting how often it is released.</summary>
    private sealed class Held
    {
        private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<Action> _requirementEnded = [];
        private readonly List<Action> _sessionEnded = [];
        private bool _required = true;

        public required IWorkspaceSession Session { get; init; }

        public int Disposals { get; private set; }

        public Task Disposed => _disposed.Task;

        public static Held Create(WorkspaceConnectionState state)
        {
            IWorkspaceSession session = (IWorkspaceSession)Substitute.For(
                [typeof(IWorkspaceSession), typeof(ISessionConnectionWorkspaceSession), typeof(IAccountWorkspaceSession)],
                []);
            Held held = new() { Session = session };
            SessionStub.SignIn(session, scopeKey: Scope);
#pragma warning disable CA2012 // NSubstitute records the call; the returned task is completed.
            _ = session.DisposeAsync().Returns(call =>
            {
                held.Disposals++;
                _ = held._disposed.TrySetResult();
                return ValueTask.CompletedTask;
            });
#pragma warning restore CA2012

            ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
            _ = connection.ConnectionState.Returns(state);
            _ = connection.SignOutAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            connection.When(c => c.SessionEnded += Arg.Any<Action>()).Do(call => held._sessionEnded.Add(call.Arg<Action>()));
            connection.When(c => c.SessionEnded -= Arg.Any<Action>()).Do(call => _ = held._sessionEnded.Remove(call.Arg<Action>()));

            IAccountWorkspaceSession account = session;
            _ = account.IsPasswordChangeRequired.Returns(_ => held._required);
            account.When(a => a.PasswordChangeRequirementEnded += Arg.Any<Action>()).Do(call => held._requirementEnded.Add(call.Arg<Action>()));
            account.When(a => a.PasswordChangeRequirementEnded -= Arg.Any<Action>()).Do(call => _ = held._requirementEnded.Remove(call.Arg<Action>()));
            _ = account.ChangeOwnPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(_ =>
                {
                    held.EndRequirement();
                    return Task.FromResult((OpStatus.Ok, 0));
                });
            return held;
        }

        public void EndSession()
        {
            foreach (Action handler in _sessionEnded.ToArray())
            {
                handler();
            }
        }

        public void EndRequirement()
        {
            _required = false;
            foreach (Action handler in _requirementEnded.ToArray())
            {
                handler();
            }
        }
    }
}
